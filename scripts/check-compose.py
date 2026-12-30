#!/usr/bin/env python3
"""Check fresh, retained and e2e Compose models without opening private configuration."""
import argparse
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import uuid

ROOT = Path(__file__).resolve().parents[1]
COMPOSE = ROOT / 'infra' / 'compose'
RELAY_PASSWORD = secrets.token_hex(16)
STORAGE_SECRET = secrets.token_hex(16)
MEDIA_SECRET = secrets.token_hex(24)


def model(overlay, gated):
    command = ['docker', 'compose', '--env-file', '.env.example', '-f', 'infra/compose/dev.yml']
    if overlay:
        command.extend(['-f', f'infra/compose/{overlay}.yml'])
    if gated:
        command.extend(['--profile', 'gated'])
    # Exercise actual substitutions with disposable values. The populated
    # Compose model is never logged, including on command and parse failure.
    environment = {key: os.environ[key] for key in ('HOME', 'PATH', 'DOCKER_CONFIG') if key in os.environ}
    environment.update(KEYCLOAK_DEMO_PASSWORD=secrets.token_hex(24),
                       KEYCLOAK_HUB_DEMO_PASSWORD=secrets.token_hex(24),
                       KEYCLOAK_API_CLIENT_SECRET=secrets.token_hex(24),
                       KEYCLOAK_ACCOUNT_REMOVAL_SECRET=secrets.token_hex(24),
                       SEAWEEDFS_ACCESS_KEY='testaccess', SEAWEEDFS_SECRET_KEY=STORAGE_SECRET,
                       LIVEKIT_API_KEY='testkey', LIVEKIT_API_SECRET=MEDIA_SECRET,
                       COTURN_USER='testuser', COTURN_PASSWORD=RELAY_PASSWORD)
    retained = overlay == 'retained-realms'
    if retained:
        environment['KEYCLOAK_HUB_DEMO_PASSWORD'] = environment['KEYCLOAK_DEMO_PASSWORD']
    result = subprocess.run([*command, 'config', '--format', 'json'], cwd=ROOT, env=environment,
                            capture_output=True, timeout=30, check=True)
    document = json.loads(result.stdout)
    keycloak = document['services']['keycloak']
    startup = ['start-dev'] if retained else ['start-dev', '--import-realm']
    if keycloak.get('command') != startup:
        raise SystemExit('Keycloak import must be disabled only for retained realms.')
    for name in ('KEYCLOAK_DEMO_PASSWORD', 'KEYCLOAK_HUB_DEMO_PASSWORD', 'KEYCLOAK_API_CLIENT_SECRET'):
        if keycloak['environment'].get(name) != environment[name]:
            raise SystemExit('Keycloak import credential substitution failed.')
    return document


def verify_relay(service, content):
    if service.get('read_only'):
        raise SystemExit('Compose needs a writable root for the inline Coturn config.')
    options = content.splitlines()
    # In coturn, an unspecified IPv6 lower bound also catches IPv4 peers.
    if ('denied-peer-ip=::1' not in options or any(
            re.match(r'^\s*denied-peer-ip\s*=\s*::\s*-', line) for line in options)):
        raise SystemExit('Coturn must deny IPv6 loopback without blocking IPv4.')
    if not {'min-port=49152', 'max-port=49200'} <= set(options):
        raise SystemExit('Coturn must allocate from the published relay range.')
    expected = {(port, 'udp') for port in range(49152, 49201)} | {(3478, 'udp'), (3478, 'tcp')}
    actual = {(port['target'], port['protocol']) for port in service['ports']
              if str(port['target']) == port['published']}
    if expected != actual or len(service['ports']) != len(expected):
        raise SystemExit('Unexpected Coturn relay or listener port mapping.')


def relay_smoke(document):
    """Transfer packets between two allocations on an isolated documentation subnet."""
    name = 'learnstack-turn-' + uuid.uuid4().hex
    service = document['services']['coturn']
    # Exercise Compose config delivery and the image entrypoint. Running the
    # binary with a hand-written config misses startup failures on read-only roots.
    isolated = {key: value for key, value in service.items() if key not in ('ports', 'networks', 'restart')}
    isolated['networks'] = {'relay': {'ipv4_address': '192.0.2.4'}}
    stack = json.dumps({
        'services': {'coturn': isolated},
        'configs': {'coturn-local': {'content': document['configs']['coturn-local']['content']}},
        'networks': {'relay': {'internal': True, 'ipam': {'config': [{'subnet': '192.0.2.0/28'}]}}},
    })
    command = ['docker', 'compose', '--env-file', os.devnull, '--project-name', name, '-f', '-']
    environment = {key: os.environ[key] for key in ('HOME', 'PATH', 'DOCKER_CONFIG') if key in os.environ}

    def compose(*args, timeout):
        return subprocess.run([*command, *args], input=stack, text=True, capture_output=True,
                              env=environment, timeout=timeout)

    try:
        started = compose('up', '-d', '--wait', '--wait-timeout', '40', timeout=100)
        if started.returncode:
            raise SystemExit('Compose could not start Coturn with the inline configuration.')
        result = compose('exec', '-T', 'coturn', 'timeout', '20', 'turnutils_uclient', '-X', '-y', '-c',
                         '-n', '3', '-u', 'testuser', '-w', RELAY_PASSWORD, '-p', '3478', '192.0.2.4', timeout=30)
        if result.returncode or 'tot_send_msgs=6, tot_recv_msgs=6' not in result.stdout + result.stderr:
            raise SystemExit(f'Coturn relay failed (exit {result.returncode}, expected six IPv4 packets).')
    finally:
        cleanup = compose('down', '--timeout', '2', '--volumes', timeout=30)
        if cleanup.returncode:
            raise SystemExit('Coturn relay stack cleanup failed.')
    print('Coturn relayed six IPv4 packets on the isolated network.')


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
    verify_relay(services['coturn'], configurations['coturn-local']['content'])
    identity = json.loads(configurations['seaweedfs-identities']['content'])['identities'][0]
    if (identity['credentials'] != [{'accessKey': 'testaccess', 'secretKey': STORAGE_SECRET}]
            or f'user=testuser:{RELAY_PASSWORD}' not in configurations['coturn-local']['content'].splitlines()
            or services['livekit']['environment']['LIVEKIT_KEYS'] != f'"testkey": "{MEDIA_SECRET}"'):
        raise SystemExit('A media or storage credential override is ineffective.')
    return set(services)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--relay', action='store_true', help='also run an isolated IPv4 relay test')
    options = parser.parse_args()
    guide = (COMPOSE / 'README.md').read_text(encoding='utf-8')
    counts = re.findall(r'`make dev` starts \*\*(\d+)\*\*\s+services; `make dev-gated` starts all \*\*(\d+)\*\*', guide)
    if len(counts) != 1:
        raise SystemExit('Expected one default and gated service count in the Compose guide.')
    for gated, count in enumerate(counts[0]):
        document = model(None, gated)
        development = verify(document, int(count))
        if not gated and options.relay:
            relay_smoke(document)
        for overlay in ('e2e', 'retained-realms'):
            if verify(model(overlay, gated), int(count)) != development:
                raise SystemExit(f'The {overlay} overlay must preserve the development services.')
    print('Compose loopback ports, documented counts and config credentials verified for both profiles and overlays.')


if __name__ == '__main__':
    main()
