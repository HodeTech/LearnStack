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


def parse_status(source: str):
    statuses = []
    sections = []
    inside = False
    end = None
    for index, line in prose(source):
        if re.match(r'^ {0,3}#{1,2}\s+', line):
            if inside:
                end = index
            inside = line.strip() == '## Status'
            if inside:
                sections.append(index)
            continue
        if not inside or line.lstrip().startswith('>'):
            continue
        declaration = re.sub(r'\*\*|__', '', line.strip())
        match = re.match(r'^(Proposed|Accepted|Superseded|Deprecated)(?=$|\s*(?:[—(]|$)|\s+(?:with|by)\b)', declaration)
        if match:
            statuses.append((match[1], index))
    if len(sections) != 1 or len(statuses) != 1:
        raise ValueError('ADR needs exactly one lifecycle declaration in one Status section')
    state, index = statuses[0]
    lines = source.splitlines()
    return state, lines[sections[0]:index], lines[index], lines[index + 1:end]


def lifecycle(source: str) -> str:
    return parse_status(source)[0]


def amendments(source):
    for _, line in prose(source):
        match = re.fullmatch(r'#{2,3} Amendment [1-9][0-9]* — .+ \(([0-9]{4}-[0-9]{2}-[0-9]{2})\)', line)
        if match:
            datetime.date.fromisoformat(match[1])
            yield line


def normalize_links(source):
    lines = source.splitlines()
    for index, line in prose(source):
        if '`' not in line:
            lines[index] = re.sub(r'(\[[^\]]+\])\([^()\s]+\)', r'\1(LINK)', line)
    return lines


def check_acceptance(source):
    required = {'## Decision Drivers', '## Considered Options', '## Decision',
                '## Context', '## Consequences'}
    section = None
    for _, line in prose(source):
        if line.startswith('## '):
            section = line
        elif line.strip() and not line.startswith('#'):
            required.discard(section)
    if required:
        raise ValueError('missing or empty sections at acceptance: ' + ', '.join(sorted(required)))


def check_record(previous, current):
    old = lifecycle(previous) if previous is not None else None
    if current is None:
        if old in ('Accepted', 'Deprecated', 'Superseded'):
            raise ValueError('keep the numbered decision at its original path')
        return
    state, before, declaration, after = parse_status(current)
    if old in ('Superseded', 'Deprecated') and state != old:
        raise ValueError('a retired decision cannot be reassigned')
    if old != 'Accepted':
        if state == 'Accepted':
            check_acceptance(current)
        return

    _, original_before, original_declaration, original_after = parse_status(previous)
    if (before, after) != (original_before, original_after):
        raise ValueError('preserve Status metadata and delivery history')
    if state == 'Accepted':
        if declaration != original_declaration:
            raise ValueError('preserve the Accepted declaration')
    elif state == 'Superseded':
        if not re.match(r'^Superseded by \[ADR-[0-9]{4}\]\(', declaration):
            raise ValueError('link the superseding decision')
    elif state != 'Deprecated':
        raise ValueError('invalid lifecycle transition')
    if normalize_links(previous) != normalize_links(current):
        if not set(amendments(current)).difference(amendments(previous)):
            raise ValueError('missing new dated amendment')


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
        if not re.fullmatch(r'docs/decisions/[0-9]{4}-[^/]+\.md', path):
            continue
        previous = git('show', f'{base}:{path}') if path in existing else None
        if previous is None and path in original:
            previous = git('show', f'{ancestor}:{path}')
        current = git('show', f'HEAD:{path}') if path in tip else None
        try:
            check_record(previous, current)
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
