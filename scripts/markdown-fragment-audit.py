#!/usr/bin/env python3
"""Check relative Markdown paths, fragments and local-only source references.

ADR-0069: the Markdown link audit checks that a target file exists and strips the
fragment first, so a moved or renamed heading broke every link into it silently.
This audit reads the whole tree, because a heading edited in one file breaks links
in files the change never touched.
"""
import re
import subprocess
import sys
from pathlib import Path
from urllib.parse import unquote

SOURCES = {'.md', '.py', '.cs', '.ts', '.tsx', '.mts', '.cts', '.js', '.jsx', '.mjs', '.cjs'}
FENCE = re.compile(r'^\s*(`{3,}|~{3,})')
HEADING = re.compile(r'^ {0,3}(#{1,6})\s+(.*?)(?:\s+#+)?\s*$')
CODE_SPAN = re.compile(r'(`+)(?:(?!\1).)+?\1')
LINK = re.compile(
    r'''\]\(\s*(?:<([^>]+)>|([^)\s<>]+))(?:\s+(?:"[^"]*"|'[^']*'|\([^)]*\)))?\s*\)'''
    r'|\bhref="([^"]+)"')
EXPLICIT = re.compile(r'<a\s+[^>]*\b(?:id|name)="([^"]+)"')
SCHEME = re.compile(r'^[A-Za-z][A-Za-z0-9+.-]*:')


# Match uses of a private path, leaving prose explaining the rule alone.
PRIVATE_USE = re.compile(
    r"""(?:\]\(\s*<?|\bhref=["']|\b(?:from|require|import)\s*\(?\s*["'])(?:[.\w/-]*/)?docs/analysis(?:/|["')])"""
    r"|\b(?:from|import|using)\s+docs\.analysis\b"
)
SETEXT = re.compile(r'^ {0,3}(?:=+|-+)\s*$')


def slug(text):
    """GitHub's heading anchor: link text kept, code ticks and punctuation dropped."""
    text = re.sub(r'\[([^\]]*)\]\([^)]*\)', r'\1', text)
    text = text.replace('`', '').strip().lower()
    return re.sub(r'[^\w\- ]', '', text).replace(' ', '-')


def content_lines(text, markdown=True):
    """Skip fenced examples and break the paragraph on either boundary."""
    fence = None
    for number, line in enumerate(text.splitlines(), 1):
        marker = FENCE.match(line) if markdown else None
        if fence:
            if marker and marker[1].startswith(fence) and not line[marker.end():].strip():
                fence = None
        elif marker:
            fence = marker[1]
            yield number, ''
        else:
            yield number, line


def anchors(text):
    """Every fragment a GitHub rendering of this Markdown answers, duplicates numbered."""
    seen, found = {}, set()
    paragraph = []
    for _, line in content_lines(text):
        heading = HEADING.match(line)
        underline = SETEXT.fullmatch(line)
        if heading or (underline and paragraph):
            base = slug(heading.group(2) if heading else ' '.join(paragraph))
            count = seen.get(base, 0)
            found.add(base if count == 0 else f'{base}-{count}')
            seen[base] = count + 1
        if heading or underline or not line.strip() or re.match(r'^(?: {4}|\t| {0,3}(?:[>|]|(?:[-*+]|\d+[.)])\s))', line):
            paragraph.clear()
        else:
            paragraph.append(line.strip())
        found.update(EXPLICIT.findall(line))
    return found


def links(path, text, whole_tree=False):
    """(line number, target) for each relevant link; fences and code spans are samples."""
    markdown = path.suffix == '.md'
    for number, line in content_lines(text, markdown):
        if markdown:
            line = CODE_SPAN.sub('', line)
        for match in LINK.finditer(line):
            target = match[1] or match[2] or match[3]
            if not SCHEME.match(target) and ('#' in target or (whole_tree and markdown)):
                yield number, target


def resolve(root, source, path):
    """The Markdown file a link names, source-relative first, then repository-relative."""
    path = unquote(path.split('?', 1)[0])
    if not path:
        return source
    if '\0' in path:
        return None
    for candidate in (source.parent / path, root / path):
        try:
            candidate = candidate.resolve()
        except (OSError, RuntimeError):
            continue
        if candidate.is_relative_to(root) and candidate.exists():
            return candidate
    return None


def private_references(relative, text):
    for number, line in enumerate(text.splitlines(), 1):
        if relative == 'docs/standards/13-documentation.md':
            for example in ('...', 'foo.md'):
                line = line.replace(f'`docs/analysis/{example}`', '')
        if PRIVATE_USE.search(line) or re.search(r'docs/analysis/[\w.]', line):
            yield f'{relative}:{number}: private reference'


def check_fragment(root, destination, fragment, location, cache, problems):
    if destination not in cache:
        cache[destination] = anchors(destination.read_text(encoding='utf-8', errors='replace'))
    if unquote(fragment) not in cache[destination]:
        problems.append(f'{location}: #{fragment} is not an anchor of {destination.relative_to(root)}')


def check_links(root, source, text, whole_tree, cache, problems):
    checked = 0
    for number, target in links(source, text, whole_tree):
        location = f'{source.relative_to(root)}:{number}'
        path, separator, fragment = target.partition('#')
        destination = resolve(root, source, path)
        if destination is None:
            if whole_tree and source.suffix == '.md':
                problems.append(f'{location}: missing link target {path}')
            continue
        if whole_tree and destination.is_relative_to(root / 'docs' / 'analysis'):
            problems.append(f'{location}: private reference')
            continue
        # Partial fixture trees and non-Markdown destinations have no heading census.
        if not separator or destination.suffix != '.md' or not destination.is_file():
            continue
        check_fragment(root, destination, fragment, location, cache, problems)
        checked += 1
    return checked


def audit(root, files, *, whole_tree=False):
    root = root.resolve()
    cache, problems, checked = {}, [], 0
    for relative in files:
        source = root / relative
        if source.suffix not in SOURCES or not source.is_file():
            continue
        if source.is_symlink() or not source.resolve().is_relative_to(root):
            problems.append(f'{relative}: expected a repository file')
            continue
        text = source.read_text(encoding='utf-8', errors='replace')
        if whole_tree:
            problems.extend(private_references(relative, text))
        checked += check_links(root, source, text, whole_tree, cache, problems)
    return list(dict.fromkeys(problems)), checked


def tracked(root):
    """Tracked and new unignored files; nested repositories such as worktrees are skipped."""
    listing = subprocess.run(['git', 'ls-files', '-z', '--cached', '--others', '--exclude-standard'],
                             cwd=root, capture_output=True, text=True, check=True).stdout
    return sorted({line for line in listing.split('\0') if line and not line.endswith('/')})


def changed_links(root, base):
    """Compare snapshots without requiring history beyond the event base."""
    command = (['diff', '--name-only', '--diff-filter=ACMRT', '-z', base, 'HEAD'] if base
               else ['ls-files', '-z'])
    listing = subprocess.check_output(['git', *command, '--', '*.md'], cwd=root)
    files = [root / name.decode() for name in listing.split(b'\0') if name]
    if not files:
        print('No changed Markdown files.')
        return 0
    print(f'Auditing {len(files)} file(s).')
    broken = 0
    for source in files:
        if source.is_symlink() or not source.is_file() or not source.resolve().is_relative_to(root):
            print(f'BROKEN: {source.relative_to(root)}: expected a repository file')
            broken += 1
            continue
        for number, target in links(source, source.read_text(encoding='utf-8'), True):
            if resolve(root, source, target.partition('#')[0]) is None:
                print(f'BROKEN: {source.relative_to(root)}:{number} → {target}')
                broken += 1
    return int(broken != 0)


def main():
    root = Path(__file__).resolve().parents[1]
    if len(sys.argv) == 3 and sys.argv[1] == '--changed-links':
        return changed_links(root, sys.argv[2])
    problems, checked = audit(root, tracked(root), whole_tree=True)
    for problem in problems:
        print(f'BROKEN REFERENCE: {problem}')
    if problems:
        print(f'::error::{len(problems)} invalid documentation reference(s).')
        return 1
    print(f'Markdown fragment audit: {checked} fragment links resolve.')
    return 0


if __name__ == '__main__':
    sys.exit(main())
