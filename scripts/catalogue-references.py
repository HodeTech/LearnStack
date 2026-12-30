#!/usr/bin/env python3
"""Check Standard 21 references in both directions, without building the backend.

This is a spelling and source-location check. CorpusConsistencyTests still verifies
compiled architecture methods, and CI owns test discovery and execution.
"""
from collections import defaultdict
from importlib import import_module
from pathlib import Path
import re
import sys

prose = import_module('adr-status').prose
ROOT = Path(__file__).resolve().parents[1]
CATALOGUE = Path('docs/standards/21-architecture-tests-catalogue.md')
# Match the heading and first Status field understood by CorpusConsistencyTests.
ENTRY = re.compile(r'^#{3,4} (`[\w-]+`(?: / `[\w-]+`)*)([^\n]*(?:\n(?!#{2,4} )[^\n]*)*)', re.M)
IDENTIFIER = re.compile(r'`([\w-]+)`')
STATUS = re.compile(r'^- \*\*Status:\*\* \*\*([^*\n]+)\*\*[^\n]*(?:\n(?!- \*\*|#{1,6} )[^\n]*)*', re.M)
OWNER = re.compile(r'`(\w+Tests)(?:\.(\w+))?`')
FILE = re.compile(r'`((?:frontend/[\w./-]+\.test\.[cm]?[jt]sx?|scripts/test-[\w-]+\.py))`')
RULE = re.compile(r'`([A-Z][a-zA-Z0-9]*(?:_[a-zA-Z0-9]+)+|LearnStackException-[a-zA-Z0-9]+)`')
TABLE_ROW = re.compile(r'^\| `([\w-]+)` \|', re.M)
# ADR-0036 names host and JWT terms with mathematical subscripts.
NOTATION = {'T_h', 'O_h', 'T_j', 'O_j'}
# LearnStack uses top-level test classes, including partials with different filenames.
CLASS = re.compile(r'^(?:public |internal )(?:sealed |partial |abstract |static )*class (\w+Tests)\b', re.M)
METHOD = re.compile(
    r'^    \[(?:Fact|Theory)\b[^\n]*\n'
    r'(?:(?:    \[|        |    //)[^\n]*\n)*'  # Attributes, continuations and comments.
    r'    public (?:static )?(?:async )?(?:void|Task|ValueTask) (\w+)\s*\(', re.M)


def test_methods(tests):
    """Index xUnit declarations per class, including partials in other source files."""
    methods = defaultdict(set)
    for path in tests.glob('LearnStack.Tests.*/**/*.cs'):
        if {'obj', 'bin'} & set(path.parts):
            continue
        source = path.read_text(encoding='utf-8')
        for owner in CLASS.finditer(source):
            end = source.find('\n}', owner.end())
            block = source[owner.end():end]
            if declarations := METHOD.findall(block):
                methods[owner[1]].update(declarations)
    return methods


def declaration_errors(name, owners, methods):
    """Validate every named class and every explicitly qualified method."""
    for owner, method in owners:
        declared = methods.get(owner, set())
        if not declared:
            yield f'{name}: unknown xUnit test class {owner}'
        if method and method != 'cs' and method not in declared:
            yield f'{name}: unknown xUnit test method {owner}.{method}'


def owner_errors(root, name, status, methods):
    """Require an actual name match, an explicit composite witness or a test file."""
    owners = OWNER.findall(status)
    yield from declaration_errors(name, owners, methods)
    found = any((method if method and method != 'cs' else name) in methods.get(owner, set())
                for owner, method in owners)
    files = FILE.findall(status)
    for path in files:
        if '..' in Path(path).parts or not (root / path).is_file():
            yield f'{name}: missing test file {path}'
    if not found and (owners or not files):
        yield f'{name}: name its test class, explicit ClassTests.Method or script test path in Status'


def references(root, catalogue, methods):
    """An ADR may retain a superseded spelling. Current standards use the canonical one."""
    before, _, after = catalogue.partition('## Canonical names and superseded spellings')
    mapping, _, rest = after.partition('## How to add an entry')
    aliases = set(TABLE_ROW.findall(mapping))
    names = {name for entry in ENTRY.finditer(catalogue) for name in IDENTIFIER.findall(entry[1])}
    current = before + rest
    names.update(TABLE_ROW.findall(current))
    # The introductory companion list names concrete owners. A historical
    # mapping is neither a declaration nor a current catalogue reference.
    yield from declaration_errors(CATALOGUE, OWNER.findall(STATUS.sub('', before)), methods)
    companions = set(RULE.findall(current)) & set().union(*methods.values())
    companions.update(method for owner, method in OWNER.findall(current)
                      if method in methods.get(owner, set()))
    companions.difference_update(aliases)
    for area in ('decisions', 'standards', 'architecture'):
        allowed = names | companions | NOTATION
        if area == 'decisions':
            allowed.update(aliases)
        for path in sorted((root / 'docs' / area).glob('*.md')):
            if path == root / CATALOGUE:
                continue
            yield from reference_errors(root, path, allowed)


def reference_errors(root, path, allowed):
    for index, line in prose(path.read_text(encoding='utf-8')):
        for name in RULE.findall(line):
            if not name.isupper() and name not in allowed:
                yield f'{path.relative_to(root)}:{index + 1}: unknown catalogue rule {name}'


def audit(root):
    source = (root / CATALOGUE).read_text(encoding='utf-8')
    catalogue = '\n'.join(line for _, line in prose(source))
    methods = test_methods(root / 'backend/tests')
    if not methods:
        yield 'No backend test declarations discovered'
    checked = 0
    for entry in ENTRY.finditer(catalogue):
        status = STATUS.search(entry[2])
        if status and status[1] in ('Implemented', 'Partial'):
            checked += 1
            for name in IDENTIFIER.findall(entry[1]):
                yield from owner_errors(root, name, status[0], methods)
    if not checked:
        yield 'No Implemented or Partial catalogue entries discovered'
    yield from references(root, catalogue, methods)


if __name__ == '__main__':
    errors = list(audit(ROOT))
    if errors:
        print('\n'.join(errors), file=sys.stderr)
        sys.exit(1)
    print('Catalogue references and test owners agree.')
