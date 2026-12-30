#!/usr/bin/env python3
"""Parse ADR lifecycle declarations and check disclosure against the merge base."""
import datetime
import re
import subprocess
import sys


def prose(source: str):
    """Yield outside fenced examples, retaining line numbers for the Status slice."""
    fence = None
    for index, line in enumerate(source.splitlines()):
        if fence:
            if re.fullmatch(r' {0,3}' + fence + r'[ \t]*', line):
                fence = None
        elif match := re.match(r'^ {0,3}(`{3,}|~{3,})', line):
            marker = match[1]
            fence = marker[0] + '{' + str(len(marker)) + ',}'
        else:
            yield index, line


def without_comments(source):
    """Preserve line positions even in a multiline or unterminated comment."""
    chunks = []
    start = 0
    while (opening := source.find('<!--', start)) != -1:
        chunks.append(source[start:opening])
        closing = source.find('-->', opening + 4)
        start = len(source) if closing == -1 else closing + 3
        chunks.append('\n' * source.count('\n', opening, start))
    chunks.append(source[start:])
    return ''.join(chunks)


def status_declaration(line):
    declaration = re.sub(r'\*\*|__', '', line.strip())
    return re.match(r'^(Proposed|Accepted|Superseded|Deprecated)(?=$|\s*(?:[—(]|$)|\s+(?:with|by)\b)', declaration)


def parse_status(source: str):
    statuses = []
    sections = []
    inside = False
    end = None
    visible = without_comments(source)
    for index, line in prose(visible):
        if re.fullmatch(r' {0,3}## Status\s*', line):
            inside = True
            sections.append(index)
            continue
        if inside and re.match(r'^ {0,3}#{1,2}\s+', line):
            inside = False
            end = index
            continue
        if inside and (match := status_declaration(line)):
            statuses.append((match[1], index))
    if len(sections) != 1 or len(statuses) != 1:
        raise ValueError('ADR needs exactly one lifecycle declaration in one Status section')
    state, index = statuses[0]
    lines = source.splitlines()
    return state, lines[sections[0]:index], lines[index], lines[index + 1:end]


def lifecycle(source: str) -> str:
    return parse_status(source)[0]


def visible_prose(source):
    text = '\n'.join(line for _, line in prose(source))
    return without_comments(text).splitlines()


def amendment_entries(source):
    """Keep legacy titles and numbering. Only a new, dated entry is disclosure."""
    entries = []
    pending = None
    for line in visible_prose(source):
        if re.match(r'^#{1,3} ', line):
            pending = None
            match = re.match(r'(?a)^#{2,3} Amendment ([1-9]\d*)\b', line)
            if re.match(r'(?a)^#{2,3} \d{4}-\d{2}-\d{2}\b', line):
                entries.append((0, line, False))
            elif match:
                entries.append((int(match[1]), line, False))
                pending = len(entries) - 1
        elif pending is not None and line.strip() and not line.startswith('#'):
            number, title, _ = entries[pending]
            entries[pending] = number, title, True
            pending = None
    return entries


def amendment_sections(source, entries):
    """Preserve examples in the body but only use visible headings as boundaries."""
    lines = source.splitlines()
    visible = list(prose(source))
    heading_text = without_comments('\n'.join(line for _, line in visible))
    headings = [(index, line) for (index, _), line in zip(visible, heading_text.split('\n'))
                if re.match(r'^#{1,3} ', line)]
    references = next((i for i, line in headings if line.strip() == '## References'), len(lines))
    titles = {title for _, title, _ in entries}
    sections = []
    for offset, (start, title) in enumerate(headings):
        if title not in titles:
            continue
        end = next((i for i, line in headings[offset + 1:] if line in titles or
                    line.startswith(('# ', '## '))), len(lines))
        sections.append((start > references, '\n'.join(lines[start + 1:end]).strip()))
    return sections


def local_disclosure(source, path):
    """An explicit reference to another ADR cannot identify a local correction."""
    prose_text = '\n'.join(visible_prose(source))
    def local_reference(match):
        if path and path.startswith(f'docs/decisions/{match[1]}-'):
            return match[2]
        return ''
    return re.sub(r'\bADR-((?a:\d{4}))\s+(Amendment \d+)\b', local_reference, prose_text, flags=re.I)


def check_disclosure(previous, current, path=None):
    old = amendment_entries(previous)
    entries = amendment_entries(current)
    if [title for _, title, _ in old] != [title for _, title, _ in entries[:len(old)]]:
        raise ValueError('preserve amendment headings and append after the last entry')
    additions = entries[len(old):]
    if not additions:
        raise ValueError('missing new dated amendment')
    history = amendment_sections(normalize_links(previous), old)
    updated = amendment_sections(normalize_links(current), entries)
    if len(history) != len(old) or len(updated) != len(entries):
        raise ValueError('ambiguous amendment boundaries')
    after_references = bool(history and history[-1][0])
    if any(after != after_references for after, _ in updated[len(old):]):
        raise ValueError('place amendments before References unless continuing legacy history')
    disclosures = [local_disclosure(source, path) for _, source in updated[len(old):]]
    check_corrections(old, history, updated, disclosures)
    check_additions(old, additions)


def check_corrections(old, history, updated, disclosures):
    for (number, title, _), (_, body), (_, changed) in zip(old, history, updated):
        if changed == body:
            continue
        # ADR-0041 allows explicit corrections inside earlier amendments.
        # Reviewers still judge the evidence and the permitted mechanism.
        marker = rf'\bAmendment {number}\b' if number else re.escape(title.split(' ', 1)[1].strip())
        if not changed or not any(re.search(marker, text, re.I) for text in disclosures):
            raise ValueError('preserve previous amendment text or name the corrected entry in the disclosure')


def check_additions(old, additions):
    last = max((number for number, _, _ in old), default=0)
    for number, title, body in additions:
        date = re.fullmatch(r'(?a)#{2,3} Amendment \d+ — .+ \((\d{4}-\d{2}-\d{2})\)', title)
        if not date or not body or number <= last:
            raise ValueError('append a new numbered, dated amendment with disclosure text')
        datetime.date.fromisoformat(date[1])
        last = number


# A code example is literal, including an entire link inside a code span.
TICKS = re.compile(r'\x60+')
INLINE_LINK = re.compile(r'(\[[^\]\[]+\])\([^()\s]+\)')


def normalize_line(line):
    # Pair delimiters of equal length. Unpaired runs are literal punctuation.
    runs = list(TICKS.finditer(line))
    following, last = {}, {}
    for run in reversed(runs):
        if run[0] in last:
            following[run.start()] = last[run[0]]
        last[run[0]] = run.end()
    start, spans = 0, []
    for run in runs:
        if run.start() >= start and run.start() in following:
            start = following[run.start()]
            spans.append((run.start(), start))
    protected = iter(spans)
    span = next(protected, None)

    def substitute(match):
        nonlocal span
        while span and span[1] <= match.end(1):
            span = next(protected, None)
        if span and span[0] < match.end():
            return match[0]
        return match[1] + '(LINK)'

    return INLINE_LINK.sub(substitute, line)


def normalize_links(source):
    lines = source.splitlines()
    for index, line in prose(source):
        lines[index] = normalize_line(line)
    return '\n'.join(lines)


def historical_metadata(source):
    lines = source.splitlines()
    headings = [i for i, line in prose(source) if line.startswith('## ')]
    return [lines[start:end] for start, end in zip(headings, headings[1:] + [len(lines)])
            if lines[start].rstrip() in ('## Date', '## Deciders')]


def check_acceptance(source):
    _, before, declaration, after = parse_status(source)
    metadata = '\n'.join(before[1:] + after)
    metadata = without_comments(metadata)
    allowed = re.compile(r'^\*\*(?:Date|Accepted|Deciders|Supersedes|Bounded supersession):\*\*\s+\S')
    if declaration != 'Accepted' or any(line.strip() and not allowed.match(line) for line in metadata.splitlines()):
        raise ValueError('new Status sections contain only the lifecycle and metadata')
    for field in ('Date', 'Accepted', 'Deciders'):
        value = re.findall(r'^\*\*' + field + r':\*\*[ \t]+(\S.*)$', metadata, re.M)
        if len(value) != 1:
            raise ValueError(f'expected one {field} field at acceptance')
        if field != 'Deciders':
            datetime.date.fromisoformat(value[0].split()[0])
    required = {'## Decision Drivers', '## Considered Options', '## Decision',
                '## Context', '## Consequences'}
    section = None
    for line in visible_prose(source):
        if line.startswith('## '):
            section = line
        elif line.strip() and not line.startswith('#'):
            required.discard(section)
    if required:
        raise ValueError('missing or empty sections at acceptance: ' + ', '.join(sorted(required)))


def check_record(previous, current, path=None, records=()):
    old = lifecycle(previous) if previous is not None else None
    if current is None:
        if old in ('Accepted', 'Deprecated', 'Superseded'):
            raise ValueError('keep the numbered decision at its original path')
        return
    state, _, declaration, _ = parse_status(current)
    if old in (None, 'Proposed'):
        if state == 'Proposed':
            return
        if state != 'Accepted':
            raise ValueError('only an accepted decision can be retired')
        check_acceptance(current)
        return

    previous_text, current_text = normalize_links(previous), normalize_links(current)
    _, original_before, original_declaration, original_after = parse_status(previous_text)
    _, before, normalized_declaration, after = parse_status(current_text)
    if historical_metadata(previous_text) != historical_metadata(current_text):
        raise ValueError('preserve standalone metadata')
    if (before, after) != (original_before, original_after):
        raise ValueError('preserve Status metadata and delivery history')
    check_transition(old, state, normalized_declaration != original_declaration,
                     declaration, previous, path, records)
    if previous_text != current_text:
        check_disclosure(previous, current, path)


def check_transition(old, state, changed, declaration, previous, path, records):
    if old == state:
        if (changed
                or (old == 'Superseded' and declaration != parse_status(previous)[2])):
            raise ValueError('preserve the lifecycle declaration')
    elif old != 'Accepted':
        raise ValueError('a retired decision cannot be reassigned')
    elif state == 'Superseded':
        match = re.fullmatch(r'Superseded by \[ADR-((?a:\d{4}))\]\((\1-[a-z0-9-]+\.md)\)', declaration)
        if not match:
            raise ValueError('link the superseding decision')
        successor = 'docs/decisions/' + match[2]
        if (not path or successor not in records or path.startswith(f'docs/decisions/{match[1]}-')
                or lifecycle(git('show', f'HEAD:{successor}')) != 'Accepted'):
            raise ValueError('successor must be another accepted decision')
    elif state != 'Deprecated':
        raise ValueError('invalid lifecycle transition')


def git(*arguments):
    return subprocess.check_output(['git', *arguments]).decode('utf-8')


def check_diff(base):
    ancestor = git('merge-base', '--', base, 'HEAD').strip()
    changed = git('diff', '--name-only', '--no-renames', '-z', ancestor, 'HEAD',
                  '--', 'docs/decisions/*.md')
    failures = 0
    # Squash merges can leave a newly numbered record in both tips even
    # when it is missing from their common ancestor. Its acceptance on
    # the target branch already protects that file (ADR-0041).
    def files(revision):
        return set(git('ls-tree', '-rz', '--name-only', revision, '--', 'docs/decisions').split('\0'))

    existing, original, tip = map(files, (base, ancestor, 'HEAD'))
    for path in changed.split('\0'):
        if not re.fullmatch(r'docs/decisions/(?a:\d{4})-[^/]+\.md', path):
            continue
        previous = git('show', f'{base}:{path}') if path in existing else None
        if previous is None and path in original:
            previous = git('show', f'{ancestor}:{path}')
        current = git('show', f'HEAD:{path}') if path in tip else None
        try:
            check_record(previous, current, path, tip)
        except ValueError as error:
            print(f'UNDISCLOSED: {path} — {error}')
            failures += 1
    if failures:
        raise ValueError('follow Documentation Standards § Correcting and Amending ADRs')
    print('Accepted ADR disclosure: clean.')


if __name__ == '__main__':
    try:
        if len(sys.argv) == 3 and sys.argv[1] == '--check':
            check_diff(sys.argv[2])
        elif len(sys.argv) == 1:
            print(lifecycle(sys.stdin.read()))
        else:
            raise ValueError('expected stdin or --check <base>')
    except (ValueError, subprocess.CalledProcessError) as error:
        print(str(error), file=sys.stderr)
        sys.exit(1)
