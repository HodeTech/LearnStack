// @vitest-environment node
import { execFileSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { IncomingMessage } from 'node:http';
import { createServer, request } from 'node:https';
import { Socket } from 'node:net';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { connect } from 'node:tls';

import { afterAll, describe, expect, it } from 'vitest';

import {
  admitIncomingRequest,
  canonicalAddress,
  INGRESS_HEADER,
  MAX_REQUEST_HEADERS,
  loadLocalEnvironment,
  mintProvenance,
  normalizeHost,
  parseLocalEnvironment,
  publicServerConfiguration,
  refuseIngress,
  validTarget,
  verifyProvenance,
  verifyNextProvenance,
} from './ingress';

const secret = randomBytes(32).toString('base64url');
/** The person's data-request actions, as POST targets of the native handler. */
const PERSON_DATA_REQUEST_POSTS = [
  ...['export', 'erasure', 'closure', 'cancel', 'revoke', 'download'].flatMap((action) => [
    '/api/account/data-requests/' + action,
    '/api/auth/entry/data-requests/' + action,
  ]),
  '/api/auth/entry/data-requests',
];
const context = {
  host: 'tenant.example:3000',
  peer: '127.0.0.1',
  method: 'GET',
  target: '/en/courses?next=https%3A%2F%2Fevil.example',
} as const;

describe('captured ingress provenance', () => {
  it.each([MAX_REQUEST_HEADERS, MAX_REQUEST_HEADERS + 1])(
    'admits only complete header sets (%i fields)',
    (count) => {
      const socket = new Socket();
      Object.defineProperty(socket, 'remoteAddress', { value: context.peer });
      const request = new IncomingMessage(socket);
      request.method = context.method;
      request.url = context.target;
      request.headers = { host: context.host };
      request.rawHeaders = ['Host', context.host];
      while (request.rawHeaders.length < count * 2) request.rawHeaders.push('X-Test', '1');
      expect(admitIncomingRequest(request, secret)).toBe(count === MAX_REQUEST_HEADERS);
      if (count > MAX_REQUEST_HEADERS) expect(request.headers[INGRESS_HEADER]).toBeUndefined();
    },
  );

  it.each(['tenant.example', 'tenant.example:443', 'tenant.example:3001', 'tenant.example.:3000'])(
    'refuses unbound BFF authority %s while preserving anonymous public normalization',
    (host) => {
      const make = (target: string, method = 'GET') => {
        const socket = new Socket();
        Object.defineProperty(socket, 'remoteAddress', { value: '127.0.0.1' });
        const request = new IncomingMessage(socket);
        request.rawHeaders = ['Host', host];
        request.headers = { host, 'content-length': '0' };
        request.method = method;
        request.url = target;
        return request;
      };
      for (const target of [
        '/api/auth/signin',
        '/api/auth/callback/keycloak?state=x',
        '/studio',
        '/portal',
        '/studio/members',
        '/studio/roles/019a154b-0000-7000-8000-000000000022',
        '/portal/profile',
        '/api/auth/entry',
        // The person's own data-request page is credentialed: it is served on the native authority only.
        '/account/activity',
        '/account/data',
        '/account/data?group=tenant&result=export',
      ]) {
        const request = make(target);
        expect(admitIncomingRequest(request, secret, true)).toBe(false);
        expect(request.headers[INGRESS_HEADER]).toBeUndefined();
      }
      for (const target of [
        '/api/auth/signout',
        '/api/auth/entry/continue',
        '/api/auth/entry/create',
        '/api/auth/entry/select',
        '/api/auth/switch',
        '/api/studio/membership-profile',
        '/api/studio/membership-roles',
        '/api/studio/membership-status',
        '/api/studio/role-grants',
        '/api/studio/role-manifest-adoption',
        '/api/account/profile',
        ...PERSON_DATA_REQUEST_POSTS,
      ])
        expect(admitIncomingRequest(make(target, 'POST'), secret, true)).toBe(false);
      const publicRead = make('/en/courses');
      expect(admitIncomingRequest(publicRead, secret, true)).toBe(true);
      expect(verifyProvenance(String(publicRead.headers[INGRESS_HEADER]), secret)?.host).toBe(
        normalizeHost(host),
      );
    },
  );
  it.each(['tenant.example:3000', 'Tenant.Example:3000', '[::1]:3000'])(
    'accepts the native BFF authority %s without trusting forwarded ports',
    (host) => {
      const socket = new Socket();
      Object.defineProperty(socket, 'remoteAddress', { value: '127.0.0.1' });
      const request = new IncomingMessage(socket);
      request.rawHeaders = ['Host', host, 'X-Forwarded-Port', '4444'];
      request.headers = { host, 'x-forwarded-port': '4444' };
      request.method = 'GET';
      request.url = '/api/auth/signin';
      expect(admitIncomingRequest(request, secret, true)).toBe(true);
      expect(request.headers['x-forwarded-port']).toBeUndefined();
      expect(verifyProvenance(String(request.headers[INGRESS_HEADER]), secret)?.host).toBe(
        normalizeHost(host),
      );
      // The person's data-request page and its fixed actions are admitted on that authority, with the same proof.
      for (const [method, target] of [
        ['GET', '/account/data'],
        ['GET', '/account/data?group=tenant&result=export'],
        ...PERSON_DATA_REQUEST_POSTS.map((path) => ['POST', path] as const),
      ] as const) {
        const document = new IncomingMessage(socket);
        document.rawHeaders = ['Host', host];
        document.headers = { host, 'content-length': '12' };
        document.method = method;
        document.url = target;
        expect(admitIncomingRequest(document, secret, true), method + ' ' + target).toBe(true);
        expect(
          verifyProvenance(String(document.headers[INGRESS_HEADER]), secret, { method, target }),
        ).toMatchObject({ host: normalizeHost(host), peer: '127.0.0.1', method, target });
      }
    },
  );
  it.each([
    ['127.0.0.1', '127.0.0.1'],
    ['::ffff:127.0.0.1', '127.0.0.1'],
    ['0:0:0:0:0:ffff:7f00:1', '127.0.0.1'],
    ['2001:0DB8::0001', '2001:db8::1'],
    ['::1', '::1'],
    ['127.000.0.1', null],
    ['127.1', null],
    ['2130706433', null],
    ['2001:db8::1%eth0', null],
    ['[::1]', null],
    ['1.2.3.4:80', null],
    ['', null],
    [' 127.0.0.1', null],
    ['127.0.0.1, 1.2.3.4', null],
  ])('canonicalizes only an IP literal: %s', (input, output) => {
    expect(canonicalAddress(input ?? '')).toBe(output);
  });

  it.each([
    ['Tenant.Example.:3000', 'tenant.example:3000'],
    ['localhost', 'localhost'],
    ['xn--bcher-kva.example', 'xn--bcher-kva.example'],
    ['[2001:db8::1]:3000', '[2001:db8::1]:3000'],
    ['@tenant.example', null],
    ['tenant.example/evil', null],
    ['tenant.example,evil', null],
    ['tenant.example:0', null],
    ['tenant.example:65536', null],
    [' tenant.example', null],
    ['tenant..example', null],
    ['tenant.example:03000', null],
    ['tenant.example?', null],
    ['-tenant.example', null],
    ['tenant.example\\evil', null],
  ])('validates Host syntax without resolving tenancy: %s', (input, output) => {
    expect(normalizeHost(input ?? '')).toBe(output);
  });

  it('bounds a fully qualified hostname independently from its port (ADR-0036)', () => {
    const name = ['a'.repeat(63), 'a'.repeat(63), 'a'.repeat(63), 'a'.repeat(61)].join('.');
    expect(name).toHaveLength(253);
    expect(normalizeHost(name)).toBe(name);
    expect(normalizeHost(name + '.')).toBe(name);
    expect(normalizeHost(name + 'a')).toBeNull();
    expect(normalizeHost(name + '.:65535')).toBe(name + ':65535');
    expect(normalizeHost(name + 'a.:65535')).toBeNull();
  });

  it.each([
    '/en/courses',
    '/en/courses?next=https%3A%2F%2Fevil.example&x=%2F',
    '/en/courses?literal=%252f',
    '/en/courses?locale=tr',
  ])('keeps a valid raw target intact: %s', (target) => expect(validTarget(target)).toBe(true));

  it.each([
    '//evil.example/en',
    '/en/../courses',
    '/en/%2e%2e/courses',
    '/en/%2fadmin',
    '/en/%5cadmin',
    '/en/%0dadmin',
    '/en/%',
    '/en\\courses',
    '/en/courses#x',
    '/en/./courses',
    '/'.repeat(8193),
    'https://tenant.example/en',
    '/en/ x',
  ])('refuses URL normalization/authority ambiguities: %s', (target) => {
    expect(validTarget(target)).toBe(false);
  });

  it('binds all four inputs and accepts a frozen valid control', () => {
    const envelope = mintProvenance(context, secret);
    expect(verifyProvenance(envelope, secret, context)).toEqual(context);
    expect(Object.isFrozen(verifyProvenance(envelope, secret))).toBe(true);
    expect(verifyProvenance(envelope, secret, { ...context, method: 'POST' })).toBeNull();
    expect(verifyProvenance(envelope, secret, { ...context, target: '/tr/courses' })).toBeNull();
    expect(verifyProvenance(envelope, 'x'.repeat(32), context)).toBeNull();
    const forged = envelope.replace(
      envelope.split('.')[1] ?? '',
      Buffer.from(JSON.stringify(Object.values({ ...context, peer: '1.2.3.4' }))).toString(
        'base64url',
      ),
    );
    expect(verifyProvenance(forged, secret, context)).toBeNull();
  });

  it('refuses missing, repeated, oversized and noncanonical envelopes', () => {
    const envelope = mintProvenance(context, secret);
    for (const value of [
      null,
      'plain-context',
      envelope + ', ' + envelope,
      envelope + '=',
      'v2' + envelope.slice(2),
      'x'.repeat(12289),
    ]) {
      expect(verifyProvenance(value, secret, context)).toBeNull();
    }
    expect(verifyProvenance(envelope, undefined)).toBeNull();
    expect(verifyProvenance(envelope, '')).toBeNull();
  });
});

describe('pinned Next target projection', () => {
  it.each([
    ['?', ''],
    ['?x=%20', '?x=+'],
    ['?x=~', '?x=%7E'],
    ['?x=%2f', '?x=%2F'],
    ['?x', '?x='],
    ['?x=%41', '?x=A'],
    ['?_rsc=abc', ''],
    ['?x=1&x=2', '?x=1&x=2'],
    ['?x=%20&_rsc=abc', '?x=+'],
    ['?x=tail.rsc', '?x=tail'],
    ['?x=tail.rsc?extra=1', '?x=tail%3Fextra%3D1'],
    ['?x=tail.rsc&y=1', '?x=tail.rsc&y=1'],
    ['?x=tail%2Ersc', '?x=tail.rsc'],
    ['?x=tail.rsc&_rsc=z', '?x=tail.rsc'],
    ['?x=tail.rsc.rsc', '?x=tail.rsc'],
    ['?x=tail.RSC', '?x=tail.RSC'],
    ['?_rsc=a&x=tail.rsc&_rsc=b', '?x=tail.rsc'],
  ])('accepts pinned Next processing and returns the signed raw context: %s', (raw, next) => {
    const captured = { ...context, target: '/en/courses' + raw };
    const envelope = mintProvenance(captured, secret);
    expect(
      verifyNextProvenance(envelope, secret, {
        method: 'GET',
        target: '/en/courses' + next,
      }),
    ).toEqual(captured);
    expect(
      verifyNextProvenance(envelope, secret, {
        method: 'POST',
        target: '/en/courses' + next,
      }),
    ).toBeNull();
    expect(
      verifyNextProvenance(envelope, secret, {
        method: 'GET',
        target: '/tr/courses' + next,
      }),
    ).toBeNull();
    expect(
      verifyNextProvenance(envelope, secret, {
        method: 'GET',
        target: '/en/courses?x=substituted',
      }),
    ).toBeNull();
  });

  it('rejects an interior repeated slash before Next can redirect it', () => {
    expect(validTarget('/en//courses?next=https://evil.example')).toBe(false);
    expect(validTarget('/en/courses?next=https://evil.example')).toBe(true);
  });
});

describe('private local configuration', () => {
  it('reads literal values without executing or expanding them', () => {
    expect(
      parseLocalEnvironment("A='$(touch /tmp/not-executed)'\nB=" + '$' + '{A}\nC="value"\n'),
    ).toEqual({ A: '$(touch /tmp/not-executed)', B: '$' + '{A}', C: 'value' });
    expect(() => parseLocalEnvironment('A=1\nA=2')).toThrow('Invalid local environment');
    expect(() => parseLocalEnvironment('export A=1')).toThrow();
    expect(() => parseLocalEnvironment("A='unclosed")).toThrow();
  });

  const directory = mkdtempSync(join(tmpdir(), 'learnstack-private-env-'));
  afterAll(() => rmSync(directory, { recursive: true, force: true }));
  it('loads one source and refuses mismatched process/projection credentials', () => {
    writeFileSync(join(directory, '.env'), 'LEARNSTACK_PUBLIC_HOP_SECRET=' + secret);
    expect(loadLocalEnvironment(directory, {}).LEARNSTACK_PUBLIC_HOP_SECRET).toBe(secret);
    expect(() =>
      loadLocalEnvironment(directory, { LEARNSTACK_PUBLIC_HOP_SECRET: 'other' }),
    ).toThrow('Conflicting public server configuration');
  });

  it('loads the API dispatcher credential from the selected file or explicit environment', () => {
    writeFileSync(join(directory, '.env'), 'ConnectionStrings__OutboxDispatcher=selected');
    expect(loadLocalEnvironment(directory, {}).ConnectionStrings__OutboxDispatcher).toBe(
      'selected',
    );
    expect(
      loadLocalEnvironment(directory, { ConnectionStrings__OutboxDispatcher: 'explicit' })
        .ConnectionStrings__OutboxDispatcher,
    ).toBe('explicit');
  });

  const identityPair = {
    Authentication__Tenant__Issuer: 'https://identity.example/realms/learnstack',
    Identity__AuthorityId: '019a1929-5450-7bbb-8df1-516e8e002501',
  };
  const identitySource = Object.entries(identityPair)
    .map(([key, value]) => key + '=' + value)
    .join('\n');

  it('resolves complete matching identity pairs only for the API launcher', () => {
    const options = { apiAuthentication: true };
    const projectionDirectory = join(directory, 'frontend/apps/web');
    mkdirSync(projectionDirectory, { recursive: true });
    const projectionPath = join(projectionDirectory, '.env.local');
    writeFileSync(join(directory, '.env'), identitySource, { mode: 0o600 });
    writeFileSync(projectionPath, identitySource, { mode: 0o600 });
    chmodSync(join(directory, '.env'), 0o600);
    chmodSync(projectionPath, 0o600);
    expect(loadLocalEnvironment(directory, identityPair, options)).toMatchObject(identityPair);
    for (const key of Object.keys(identityPair)) {
      expect(() =>
        loadLocalEnvironment(directory, { ...identityPair, [key]: 'conflict' }, options),
      ).toThrow('Conflicting API authentication configuration');
      expect(loadLocalEnvironment(directory, { [key]: 'unrelated' })[key]).toBeUndefined();
    }
    writeFileSync(join(directory, '.env'), '');
    expect(loadLocalEnvironment(directory, {}, options)).toMatchObject(identityPair);
    writeFileSync(projectionPath, '');
    expect(loadLocalEnvironment(directory, identityPair, options)).toMatchObject(identityPair);
    expect(loadLocalEnvironment(directory, {}, options)).toEqual({});
  });

  it.each(['root', 'projection', 'ambient'] as const)(
    'refuses a partial %s pair even when another source supplies its missing key',
    (partial) => {
      const projectionDirectory = join(directory, 'frontend/apps/web');
      mkdirSync(projectionDirectory, { recursive: true });
      const rootPath = join(directory, '.env');
      const projectionPath = join(projectionDirectory, '.env.local');
      writeFileSync(
        rootPath,
        partial === 'root'
          ? 'Identity__AuthorityId=' + identityPair.Identity__AuthorityId
          : identitySource,
        { mode: 0o600 },
      );
      writeFileSync(
        projectionPath,
        partial === 'projection'
          ? 'Authentication__Tenant__Issuer=' + identityPair.Authentication__Tenant__Issuer
          : '',
        { mode: 0o600 },
      );
      chmodSync(rootPath, 0o600);
      chmodSync(projectionPath, 0o600);
      const ambient =
        partial === 'ambient' ? { Identity__AuthorityId: identityPair.Identity__AuthorityId } : {};
      expect(() => loadLocalEnvironment(directory, ambient, { apiAuthentication: true })).toThrow(
        'Incomplete API authentication configuration',
      );
    },
  );

  const configuration = {
    LEARNSTACK_PUBLIC_API_ORIGIN: 'http://127.0.0.1:5080',
    LEARNSTACK_PUBLIC_HOP_SECRET: secret,
    LEARNSTACK_PUBLIC_TLS_CERT: '.data/tls/public.pem',
    LEARNSTACK_PUBLIC_TLS_KEY: '.data/tls/public-key.pem',
  };
  it('requires a complete private loopback renderer configuration', () => {
    expect(publicServerConfiguration(configuration, directory)).toMatchObject({
      apiOrigin: 'http://127.0.0.1:5080',
      secret,
      certificate: join(directory, '.data/tls/public.pem'),
    });
    expect(() => publicServerConfiguration({}, directory)).toThrow();
    for (const origin of [
      'https://evil.example',
      'http://localhost:5080',
      'http://127.0.0.1:5080/',
      'http://u:p@127.0.0.1:5080',
      'http://127.0.0.1:5080/escape',
      'http://127.0.0.1:5080?next=evil',
    ]) {
      expect(() =>
        publicServerConfiguration(
          { ...configuration, LEARNSTACK_PUBLIC_API_ORIGIN: origin },
          directory,
        ),
      ).toThrow();
    }
    expect(() =>
      publicServerConfiguration(
        { ...configuration, LEARNSTACK_PUBLIC_HOP_SECRET: 'short' },
        directory,
      ),
    ).toThrow();
  });
});

describe('real TLS socket boundary', () => {
  const authorityCarriers = [
    'Forwarded',
    'X-Forwarded',
    'X-Forwarded-For',
    'x-ReAl-Ip',
    'X-Client-IP',
    'X-Cluster-Client-IP',
    'True-Client-IP',
    'CF-Connecting-IP',
    'X-Vercel-Forwarded-For',
    'X-Original-URL',
    'X-Scheme',
    'X-Host',
  ];
  const traceparent = '00-1234567890abcdef1234567890abcdef-1234567890abcdef-01';
  const directory = mkdtempSync(join(tmpdir(), 'learnstack-ingress-tls-'));
  writeFileSync(
    join(directory, 'certificate.cnf'),
    '[req]\ndistinguished_name=dn\n' +
      'x509_extensions=ext\nprompt=no\n[dn]\nCN=localhost\n[ext]\n' +
      'subjectAltName=DNS:localhost\nbasicConstraints=critical,CA:TRUE\n',
  );
  execFileSync(
    'openssl',
    [
      'req',
      '-x509',
      '-newkey',
      'rsa:2048',
      '-nodes',
      '-days',
      '1',
      '-config',
      join(directory, 'certificate.cnf'),
      '-keyout',
      join(directory, 'key.pem'),
      '-out',
      join(directory, 'cert.pem'),
    ],
    { stdio: 'ignore' },
  );
  const certificate = readFileSync(join(directory, 'cert.pem'));
  const server = createServer(
    { key: readFileSync(join(directory, 'key.pem')), cert: certificate },
    (incoming, response) => {
      if (!admitIncomingRequest(incoming, secret)) return refuseIngress(response);
      const proof = verifyProvenance(String(incoming.headers[INGRESS_HEADER]), secret);
      expect(proof?.peer).toBe('127.0.0.1');
      expect(proof?.host).toBe('tenant.example:3000');
      const rawNames = incoming.rawHeaders
        .filter((_value, index) => index % 2 === 0)
        .map((name) => name.toLowerCase());
      for (const name of authorityCarriers) {
        expect(incoming.headers[name.toLowerCase()]).toBeUndefined();
        expect(rawNames).not.toContain(name.toLowerCase());
      }
      expect(rawNames.filter((name) => name === INGRESS_HEADER)).toHaveLength(1);
      expect(incoming.headers.traceparent).toBe(traceparent);
      expect(incoming.headers['x-forwarded-for']).toBeUndefined();
      expect(incoming.headers['x-tenant-id']).toBeUndefined();
      expect(incoming.headers['x-middleware-subrequest']).toBeUndefined();
      for (const name of [
        'x-matched-path',
        'x-now-route-matches',
        'x-next-resume-state-length',
        'next-url',
        'next-resume',
        'x-prerender-revalidate',
        'x-prerender-revalidate-if-generated',
      ])
        expect(incoming.headers[name]).toBeUndefined();
      expect(incoming.rawHeaders.join(' ')).not.toContain('attacker');
      response.writeHead(200, {
        'cache-control': 'no-store',
        'set-cookie': 'transport-control=ok; Secure; HttpOnly; SameSite=Lax',
      });
      response.end('safe');
    },
  );
  const listening = new Promise<number>((resolve) =>
    server.listen(0, '127.0.0.1', () => {
      const address = server.address();
      if (address && typeof address !== 'string') resolve(address.port);
    }),
  );
  afterAll(async () => {
    await new Promise<void>((resolve, reject) =>
      server.close((error) => (error ? reject(error) : resolve())),
    );
    rmSync(directory, { recursive: true, force: true });
  });

  it('ignores forged peer/authority and trusts only the test-owned certificate', async () => {
    const port = await listening;
    const result = await new Promise<{ status: number; body: string; headers: object }>(
      (resolve, reject) => {
        const outgoing = request(
          {
            hostname: '127.0.0.1',
            port,
            servername: 'localhost',
            ca: certificate,
            path: '/en/courses',
            headers: {
              Host: 'tenant.example:3000',
              ...Object.fromEntries(authorityCarriers.map((name) => [name, 'attacker'])),
              traceparent,
              'X-Tenant-Id': 'attacker',
              'X-Middleware-Subrequest': 'attacker',
              'X-Matched-Path': 'attacker',
              'X-Now-Route-Matches': 'attacker',
              'X-Next-Resume-State-Length': 'attacker',
              'NeXt-UrL': 'attacker',
              'Next-Resume': 'attacker',
              'X-Prerender-Revalidate': 'attacker',
              'X-Prerender-Revalidate-If-Generated': 'attacker',
              [INGRESS_HEADER]: 'attacker',
            },
          },
          (response) => {
            let body = '';
            response.on('data', (chunk: Buffer) => {
              body += chunk.toString();
            });
            response.on('end', () =>
              resolve({
                status: response.statusCode ?? 0,
                body,
                headers: response.headers,
              }),
            );
          },
        );
        outgoing.on('error', reject);
        outgoing.end();
      },
    );
    expect(result).toEqual({
      status: 200,
      body: 'safe',
      headers: expect.objectContaining({
        'cache-control': 'no-store',
        'set-cookie': [expect.stringContaining('Secure')],
      }),
    });
    expect(JSON.stringify(result)).not.toContain(secret);
    expect(JSON.stringify(result)).not.toContain(INGRESS_HEADER);
    // Certificate verification is on; the same endpoint without the test root fails.
    await expect(
      new Promise<void>((resolve, reject) => {
        const outgoing = request({ hostname: '127.0.0.1', port, servername: 'localhost' }, () =>
          resolve(),
        );
        outgoing.on('error', reject);
        outgoing.end();
      }),
    ).rejects.toThrow();
  });

  it.each(['POST', 'OPTIONS', 'TRACE', 'PUT', 'DELETE'])(
    'refuses %s before the admitted TLS handler',
    async (method) => {
      const port = await listening;
      const result = await new Promise<{ status: number; body: string; cache: string | undefined }>(
        (resolve, reject) => {
          const outgoing = request(
            {
              hostname: '127.0.0.1',
              port,
              servername: 'localhost',
              ca: certificate,
              method,
              path: '/api/healthz',
              headers: { Host: 'tenant.example:3000' },
            },
            (response) => {
              let body = '';
              response.on('data', (chunk: Buffer) => {
                body += chunk.toString();
              });
              response.on('end', () =>
                resolve({
                  status: response.statusCode ?? 0,
                  body,
                  cache: response.headers['cache-control'],
                }),
              );
            },
          );
          outgoing.on('error', reject);
          outgoing.end();
        },
      );
      expect(result).toEqual({ status: 404, body: 'Not found', cache: 'no-store' });
    },
  );

  it('keeps native HEAD refusals bodyless', async () => {
    const port = await listening;
    const result = await new Promise<{ status: number; bytes: number; cache: string | undefined }>(
      (resolve, reject) => {
        const outgoing = request(
          {
            hostname: '127.0.0.1',
            port,
            servername: 'localhost',
            ca: certificate,
            method: 'HEAD',
            path: '/en/courses',
            headers: { Host: 'bad@host' },
          },
          (response) => {
            let bytes = 0;
            response.on('data', (chunk: Buffer) => {
              bytes += chunk.length;
            });
            response.on('end', () =>
              resolve({
                status: response.statusCode ?? 0,
                bytes,
                cache: response.headers['cache-control'],
              }),
            );
          },
        );
        outgoing.on('error', reject);
        outgoing.end();
      },
    );
    expect(result).toEqual({ status: 404, bytes: 0, cache: 'no-store' });
  });

  it.each([
    'Host: tenant.example\r\nHost: other.example',
    'Host: bad@host',
    'X-Tenant-Id: attacker',
  ])('refuses missing/malformed/duplicate Host: %s', async (hostLines) => {
    const port = await listening;
    const response = await new Promise<string>((resolve, reject) => {
      const socket = connect(
        { host: '127.0.0.1', port, servername: 'localhost', ca: certificate },
        () =>
          socket.write(
            'GET /en/courses HTTP/1.1\r\n' + hostLines + '\r\nConnection: close\r\n\r\n',
          ),
      );
      let value = '';
      socket.on('data', (chunk: Buffer) => {
        value += chunk.toString();
      });
      socket.on('end', () => resolve(value));
      socket.on('error', reject);
    });
    expect(response).toMatch(/^HTTP\/1.1 (?:400|404)/);
    expect(response).not.toContain(secret);
    expect(response).not.toContain(INGRESS_HEADER);
  });
});
