#!/usr/bin/env python3
"""Check the effective development and e2e models without opening private configuration."""
import json
import os
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[1]
COMPOSE = ROOT / 'infra' / 'compose'


def model(overlay, gated):
    command = ['docker', 'compose', '--env-file', '.env.example', '-f', 'infra/compose/dev.yml']
    if overlay:
        command.extend(['-f', 'infra/compose/e2e.yml'])
    if gated:
        command.extend(['--profile', 'gated'])
    # Exercise actual substitutions using non-secret sentinels. The populated
    # Compose model is never logged, including on command and parse failure.
    environment = {key: os.environ[key] for key in ('HOME', 'PATH', 'DOCKER_CONFIG') if key in os.environ}
    environment.update(KEYCLOAK_ACCOUNT_REMOVAL_SECRET='fixture-only-removal',
                       SEAWEEDFS_ACCESS_KEY='testaccess', SEAWEEDFS_SECRET_KEY='teststorage',
                       LIVEKIT_API_KEY='testkey', LIVEKIT_API_SECRET='testmedia',
                       COTURN_USER='testuser', COTURN_PASSWORD='testrelay')
    result = subprocess.run([*command, 'config', '--format', 'json'], cwd=ROOT, env=environment,
                            capture_output=True, timeout=30, check=True)
    return json.loads(result.stdout)


def verify(document, expected):
    services = document['services']
    if len(services) != expected:
        raise SystemExit('Compose service count disagrees with the development guide.')
    for name, service in services.items():
        if service.get('network_mode') == 'host' or any(
                port.get('host_ip') != '127.0.0.1' for port in service.get('ports', [])):
            raise SystemExit(f'{name} must publish only on 127.0.0.1.')
    for service, config, target in [('seaweedfs', 'seaweedfs-identities', '/etc/s3-identities.json'),
                                    ('coturn', 'coturn-local', '/etc/turnserver.conf')]:
        if not any(mount['source'] == config and mount['target'] == target
                   for mount in services[service].get('configs', [])):
            raise SystemExit(f'{service} is missing its development configuration.')
    configurations = document['configs']
    identity = json.loads(configurations['seaweedfs-identities']['content'])['identities'][0]
    if (identity['credentials'] != [{'accessKey': 'testaccess', 'secretKey': 'teststorage'}]
            or 'user=testuser:testrelay' not in configurations['coturn-local']['content'].splitlines()
            or services['livekit']['environment']['LIVEKIT_KEYS'] != '"testkey": "testmedia"'):
        raise SystemExit('A media or storage credential override is ineffective.')
    return set(services)


def main():
    guide = (COMPOSE / 'README.md').read_text(encoding='utf-8')
    counts = re.findall(r'`make dev` starts \*\*(\d+)\*\*\s+services; `make dev-gated` starts all \*\*(\d+)\*\*', guide)
    if len(counts) != 1:
        raise SystemExit('Expected one default and gated service count in the Compose guide.')
    for gated, count in enumerate(counts[0]):
        development = verify(model(False, gated), int(count))
        if verify(model(True, gated), int(count)) != development:
            raise SystemExit('The e2e overlay must preserve the development services.')
    print('Compose loopback ports, documented counts and file-backed credentials verified for both profiles and overlays.')


if __name__ == '__main__':
    main()
