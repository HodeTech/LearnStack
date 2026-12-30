#!/usr/bin/env python3
"""Check the effective development and e2e models without opening private configuration."""
import argparse
import json
import uuid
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
    environment.update(KEYCLOAK_DEMO_PASSWORD='fixture-only-demo',
                       KEYCLOAK_HUB_DEMO_PASSWORD='fixture-only-hub',
                       KEYCLOAK_API_CLIENT_SECRET='fixture-only-service',
                       KEYCLOAK_ACCOUNT_REMOVAL_SECRET='fixture-only-removal',
                       SEAWEEDFS_ACCESS_KEY='testaccess', SEAWEEDFS_SECRET_KEY='teststorage',
                       LIVEKIT_API_KEY='testkey', LIVEKIT_API_SECRET='testmedia',
                       COTURN_USER='testuser', COTURN_PASSWORD='testrelay')
    result = subprocess.run([*command, 'config', '--format', 'json'], cwd=ROOT, env=environment,
                            capture_output=True, timeout=30, check=True)
    return json.loads(result.stdout)


def verify_relay(service, content):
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
    # The model carries synthetic credentials. No host mounts or published ports.
    capabilities = [f'--cap-{op}={cap}' for op in ('drop', 'add') for cap in service.get('cap_' + op, [])]
    server = """
        set -eu
        cat >/tmp/turn.conf
        turnserver -c /tmp/turn.conf --listening-ip 192.0.2.4 --relay-ip 192.0.2.4 >/tmp/log 2>&1 &
        pid=$!
        trap 'kill "$pid" 2>/dev/null || true' EXIT
        for attempt in 1 2 3 4 5; do
            if timeout 2 turnutils_stunclient -p 3478 192.0.2.4 >/dev/null 2>&1; then break; fi
            kill -0 "$pid"
        done
        timeout 20 turnutils_uclient -X -y -c -n 3 -u testuser -w testrelay -p 3478 192.0.2.4
    """
    subprocess.run(['docker', 'network', 'create', '--internal', '--subnet', '192.0.2.0/28', name],
                   check=True, stdout=subprocess.DEVNULL, timeout=30)
    try:
        result = subprocess.run(['docker', 'run', '--rm', '--name', name, '--network', name,
                                 '--ip', '192.0.2.4', *capabilities, '--read-only',
                                 '--tmpfs', '/tmp', '-i', '--entrypoint', 'sh', service['image'], '-ec', server],
                                input=document['configs']['coturn-local']['content'], text=True,
                                capture_output=True, timeout=100)
        if result.returncode or 'tot_send_msgs=6, tot_recv_msgs=6' not in result.stdout + result.stderr:
            raise SystemExit(f'Coturn relay failed (exit {result.returncode}, expected six IPv4 packets).')
    finally:
        subprocess.run(['docker', 'rm', '-f', name], capture_output=True, timeout=20)
        subprocess.run(['docker', 'network', 'rm', name], check=True, stdout=subprocess.DEVNULL, timeout=20)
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
    if (identity['credentials'] != [{'accessKey': 'testaccess', 'secretKey': 'teststorage'}]
            or 'user=testuser:testrelay' not in configurations['coturn-local']['content'].splitlines()
            or services['livekit']['environment']['LIVEKIT_KEYS'] != '"testkey": "testmedia"'):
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
        document = model(False, gated)
        development = verify(document, int(count))
        if not gated and options.relay:
            relay_smoke(document)
        if verify(model(True, gated), int(count)) != development:
            raise SystemExit('The e2e overlay must preserve the development services.')
    print('Compose loopback ports, documented counts and file-backed credentials verified for both profiles and overlays.')


if __name__ == '__main__':
    main()
