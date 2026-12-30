#!/usr/bin/env python3
"""Scan tracked content with exact, reviewed development examples masked in a private copy."""
import argparse
import hashlib
from pathlib import Path
import subprocess
import tempfile

TEMPLATE = Path('.env.example')
TLS = Path('docs/decisions/0022-custom-domain-tls.md')
# Only the six local connection strings in this order. Review changes to
# these lines explicitly. Never suppress a new line by matching its prefix.
APPROVED_CONNECTIONS = '2ba1e248996668f401ef1176903ddd1e9714238d875c3941b40ddce0aa9c502e'


def projected(path, content):
    if path == TEMPLATE:
        lines = content.split(b'\n')
        indexes = [i for i, line in enumerate(lines) if line.startswith(
            (b'ConnectionStrings__', b'# ConnectionStrings__'))]
        sample = b'\n'.join(lines[i] for i in indexes)
        if len(indexes) != 6 or hashlib.sha256(sample).hexdigest() != APPROVED_CONNECTIONS:
            raise ValueError('Review the development connection string examples')
        for i in indexes:
            lines[i] = b'# local connection example'
        return b'\n'.join(lines)
    if path != TLS:
        raise ValueError('Unexpected example path')
    marker = b'-----BEGIN ' + b'PRIVATE KEY-----'
    example = b'      ' + marker + b'\n      ...\n      -----END PRIVATE KEY-----\n'
    prose = b'   containing `' + marker + b'` before emission.\n'
    for fragment in (example, prose):
        if content.count(fragment) != 1:
            raise ValueError('Review the historical TLS example')
        content = content.replace(fragment, fragment.replace(marker, b'illustrative marker'))
    return content


def reject_index_links():
    entries = subprocess.check_output(['git', 'ls-files', '--stage', '-z']).split(b'\0')
    if any(entry.startswith(b'120000 ') for entry in entries):
        raise ValueError('The scanner needs regular files in the staged tree')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--file', type=Path, choices=(TEMPLATE, TLS))
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix='learnstack-scan-') as directory:
        root = Path(directory).resolve()
        if args.file is None:
            reject_index_links()
            subprocess.run(['git', 'checkout-index', '--all', '--prefix=' + str(root) + '/'], check=True)
        for path in ([args.file] if args.file else [TEMPLATE, TLS]):
            target = root / path
            target.parent.mkdir(parents=True, exist_ok=True)
            if target.resolve() != target or target.is_symlink():
                raise ValueError('Unexpected example alias')
            # Read identical staged bytes locally and on a clean CI runner.
            data = subprocess.check_output(['git', 'show', ':' + str(path)])
            target.write_bytes(projected(path, data))
        command = ['leakwatch', 'scan', 'fs', str(root / args.file) if args.file else '.',
                   '--config', str(Path('.leakwatch.yaml').resolve()), '--min-severity', 'medium', '--no-verify']
        if not args.file:
            command.extend(['--format', 'sarif', '--output', str(Path('results.sarif').resolve())])
        return subprocess.run(command, cwd=root).returncode


if __name__ == '__main__':
    raise SystemExit(main())
