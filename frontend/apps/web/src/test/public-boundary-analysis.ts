import { posix } from 'node:path';

import ts from 'typescript';

/**
 * ADR-0053's source fences. This is a bounded AST analysis, not a JavaScript
 * interpreter: it follows static module paths, declaration aliases and constant
 * strings, local factory returns and direct storage writes. Reflective mutation,
 * eval and third-party implementation bodies are outside its claim. Unknown
 * local module paths and unsupported production extensions fail census separately.
 */
export type SourceCensus = Readonly<Record<string, string>>;
export type Finding = { readonly file: string; readonly line: number; readonly reason: string };
export type SourceGraph = {
  readonly files: ReadonlyMap<string, ts.SourceFile>;
  readonly checker: ts.TypeChecker;
  readonly edges: ReadonlyMap<string, readonly string[]>;
  readonly unresolved: readonly Finding[];
  readonly resolveModule: (specifier: string, from: string) => string | undefined;
};

export const ACCOUNT_ADAPTER = 'apps/web/src/server/auth/account-client.ts';
export const NATIVE_INVITATION_HTTP = 'apps/web/src/server/auth/native-invitation-http.ts';
export const SDK_INVITATION_ENTRY = 'packages/sdk/src/invitation-entry-server.ts';
export const NATIVE_API_TRANSPORT = 'apps/web/src/server/auth/native-api-transport.ts';
export const BFF_BROWSER_ADAPTER = 'apps/web/src/client/bff-session.ts';
export const ADAPTER = 'apps/web/src/server/configured-public-client.ts';
export const INGRESS = 'apps/web/src/server/ingress.ts';
export const MIDDLEWARE = 'apps/web/src/middleware.ts';
export const PUBLIC_LAYOUT = 'apps/web/src/app/(public)/layout.tsx';
export const I18N_REQUEST = 'apps/web/src/i18n/request.ts';
export const REQUEST_MEMO = 'apps/web/src/server/request-memo.ts';
export const ADMISSION_RUNTIME = 'apps/web/src/server/public-admission-runtime.ts';
export const ADMISSION_FACADE = 'apps/web/src/server/public-admission.ts';
export const SDK_AUTHENTICATED = 'packages/sdk/src/authenticated-server.ts';
export const SDK_ADMINISTRATION = 'packages/sdk/src/administration-server.ts';
export const SDK_SERVER = 'packages/sdk/src/server.ts';

/** Only these test roots are outside the production inventory; names are not authority. */
export function omittedProductionDirectory(path: string): boolean {
  return path === 'apps/web/src/test';
}

type HttpSourceSyntax = {
  readonly file: ts.SourceFile;
  readonly findings: readonly Finding[];
};

function analyzeHttpSource(name: string, source: string): HttpSourceSyntax {
  const file = ts.createSourceFile(name, source, ts.ScriptTarget.Latest, true);
  const findings: Finding[] = [];
  walk(file, (node) => {
    if (
      (ts.isSourceFile(node) || ts.isBlock(node)) &&
      node.statements.some(
        (statement, index, statements) =>
          ts.isExpressionStatement(statement) &&
          ts.isStringLiteral(statement.expression) &&
          statement.expression.text === 'use server' &&
          statements
            .slice(0, index)
            .every(
              (prior) => ts.isExpressionStatement(prior) && ts.isStringLiteral(prior.expression),
            ),
      )
    )
      findings.push(finding(node, 'Fix: no Server Action is admitted by the closed BFF surface.'));
  });
  if (name === 'apps/web/src/app/api/healthz/route.ts')
    walk(file, (node) => {
      if (
        ts.isIdentifier(node) &&
        ['HEAD', 'POST', 'PUT', 'PATCH', 'DELETE', 'OPTIONS', 'CONNECT', 'TRACE'].includes(
          node.text,
        )
      )
        findings.push(finding(node, 'Fix: the infrastructure route exports only GET.'));
    });
  return { file, findings };
}

/** Reuse only exact-text syntax facts inside one explicitly owned evaluation sequence. */
export function createHttpSurfaceEvaluator(): (sources: SourceCensus) => Finding[] {
  let previous = new Map<string, HttpSourceSyntax & { readonly source: string }>();
  return (sources) => {
    const current = new Map<string, HttpSourceSyntax & { readonly source: string }>();
    const findings = evaluateHttpSurface(sources, (name, source) => {
      const cached = previous.get(name);
      const syntax =
        cached?.source === source ? cached : { source, ...analyzeHttpSource(name, source) };
      current.set(name, syntax);
      return syntax;
    });
    // Keep one current version per present path. Removed sources are not retained.
    previous = current;
    return findings;
  };
}

/** Pin the response entry points independently of middleware's runtime dispatcher. */
export function closedHttpSurfaceFindings(sources: SourceCensus): Finding[] {
  return evaluateHttpSurface(sources, analyzeHttpSource);
}

// This is the complete admitted webpack hook, including the existing resolver
// alias. Printing parsed syntax ignores layout and comments, not executable code.
const approvedWebpackSource = ts.createSourceFile(
  'approved-webpack.ts',
  `const config = { webpack(configuration, context) {
    if (context.dev) {
      configuration.plugins.push(createFrameworkDevelopmentPlugin({
        appRoot: process.cwd(),
        kind: context.nextRuntime === 'edge' ? 'edge' : context.isServer ? 'server' : 'client',
      }));
    }
    configuration.resolve.extensionAlias = {
      ...configuration.resolve.extensionAlias,
      '.js': ['.ts', '.tsx', '.js'],
    };
    return configuration;
  } };`,
  ts.ScriptTarget.Latest,
  true,
);
const approvedWebpack = (
  (approvedWebpackSource.statements[0] as ts.VariableStatement).declarationList.declarations[0]!
    .initializer as ts.ObjectLiteralExpression
).properties[0]!;
const syntaxPrinter = ts.createPrinter({ removeComments: true });

function evaluateHttpSurface(
  sources: SourceCensus,
  syntax: (name: string, source: string) => HttpSourceSyntax,
): Finding[] {
  const findings: Finding[] = [];
  const entries = new Set([
    'apps/web/src/app/api/healthz/route.ts',
    'apps/web/src/app/(studio)/studio/page.tsx',
    'apps/web/src/app/(studio)/studio/members/page.tsx',
    'apps/web/src/app/(studio)/studio/members/[membershipId]/page.tsx',
    'apps/web/src/app/(studio)/studio/roles/page.tsx',
    'apps/web/src/app/(studio)/studio/roles/[roleId]/page.tsx',
    'apps/web/src/app/(studio)/studio/invitations/page.tsx',
    'apps/web/src/app/(studio)/studio/invitations/[invitationId]/page.tsx',
    'apps/web/src/app/(studio)/studio/invitation-policy/page.tsx',
    'apps/web/src/app/(studio)/studio/federation/page.tsx',
    'apps/web/src/app/(studio)/studio/data-requests/page.tsx',
    'apps/web/src/app/(studio)/studio/data-requests/[requestId]/page.tsx',
    'apps/web/src/app/(studio)/studio/data-requests/erasure/page.tsx',
    'apps/web/src/app/(studio)/studio/custom-fields/page.tsx',
    'apps/web/src/app/(studio)/studio/custom-fields/[definitionId]/page.tsx',
    'apps/web/src/app/(portal)/portal/page.tsx',
    'apps/web/src/app/(portal)/portal/profile/page.tsx',
    'apps/web/src/app/(public)/[locale]/courses/page.tsx',
    'apps/web/src/app/(public)/[locale]/courses/[slug]/page.tsx',
    'apps/web/src/app/(public)/[locale]/courses/[slug]/lessons/[lessonSlug]/page.tsx',
    'apps/web/src/app/(public)/[locale]/status/not-found/page.tsx',
  ]);
  const files = new Map(
    Object.entries(sources).map(([name, source]) => [name, syntax(name, source)]),
  );
  for (const [name, { file, findings: syntaxFindings }] of files) {
    if (
      /^apps\/web\/(?:app\/|pages\/|src\/pages\/|middleware\.|(?:src\/)?instrumentation(?:-client)?\.)/.test(
        name,
      )
    )
      findings.push(
        finding(
          file,
          'Fix: keep framework routing in the approved src/app and src/middleware owners.',
        ),
      );
    if (
      name.startsWith('apps/web/src/app/') &&
      /\/(?:page|route|default|not-found|global-not-found|robots|sitemap|manifest|icon|apple-icon|opengraph-image|twitter-image)\.[^.]+$/.test(
        name,
      ) &&
      !entries.delete(name)
    )
      findings.push(finding(file, 'Fix: keep the approved HTTP entry-point census closed.'));
    findings.push(...syntaxFindings);
  }
  for (const file of entries)
    findings.push({ file, line: 1, reason: 'Fix: retain the approved HTTP entry point.' });
  const object = (file: ts.SourceFile | undefined, name: string, exported = false) => {
    for (const statement of file?.statements ?? [])
      if (
        ts.isVariableStatement(statement) &&
        (!exported ||
          statement.modifiers?.some((modifier) => modifier.kind === ts.SyntaxKind.ExportKeyword))
      )
        for (const declaration of statement.declarationList.declarations)
          if (ts.isIdentifier(declaration.name) && declaration.name.text === name) {
            const value = declaration.initializer && unwrapped(declaration.initializer);
            if (value && ts.isObjectLiteralExpression(value)) return value;
          }
    return undefined;
  };
  const properties = (value: ts.ObjectLiteralExpression | undefined) =>
    value?.properties.map((property) =>
      !ts.isSpreadAssignment(property) &&
      property.name &&
      (ts.isIdentifier(property.name) || ts.isStringLiteral(property.name))
        ? property.name.text
        : undefined,
    );
  const middleware = files.get(MIDDLEWARE)?.file;
  const config = object(middleware, 'config', true);
  const matcher = config?.properties.find(
    (property) => ts.isPropertyAssignment(property) && property.name.getText() === 'matcher',
  );
  const runtime = config?.properties.find(
    (property) => ts.isPropertyAssignment(property) && property.name.getText() === 'runtime',
  );
  if (
    JSON.stringify(properties(config)?.sort()) !== JSON.stringify(['matcher', 'runtime']) ||
    !matcher ||
    !ts.isPropertyAssignment(matcher) ||
    !ts.isArrayLiteralExpression(matcher.initializer) ||
    matcher.initializer.elements.length !== 1 ||
    !ts.isStringLiteral(matcher.initializer.elements[0]!) ||
    matcher.initializer.elements[0]!.text !== '/((?!_next/|api/healthz$|favicon\\.ico$).*)' ||
    !runtime ||
    !ts.isPropertyAssignment(runtime) ||
    !ts.isStringLiteral(runtime.initializer) ||
    runtime.initializer.text !== 'nodejs'
  )
    findings.push({
      file: MIDDLEWARE,
      line: 1,
      reason: 'Fix: retain the exact native middleware matcher and runtime.',
    });
  const next = 'apps/web/next.config.ts';
  const nextFile = files.get(next)?.file;
  const nextConfig = object(nextFile, 'nextConfig');
  const imports = nextFile?.statements.filter(ts.isImportDeclaration) ?? [];
  const typeImport = imports.find(
    (item) => ts.isStringLiteral(item.moduleSpecifier) && item.moduleSpecifier.text === 'next',
  );
  const pluginImport = imports.find(
    (item) =>
      ts.isStringLiteral(item.moduleSpecifier) && item.moduleSpecifier.text === 'next-intl/plugin',
  );
  const developmentImport = imports.find(
    (item) =>
      ts.isStringLiteral(item.moduleSpecifier) &&
      item.moduleSpecifier.text === '../../scripts/framework-development.mjs',
  );
  const types = typeImport?.importClause?.namedBindings;
  const developmentBindings = developmentImport?.importClause?.namedBindings;
  if (
    nextFile?.statements.length !== 5 ||
    imports.length !== 3 ||
    !typeImport?.importClause?.isTypeOnly ||
    typeImport.importClause.name ||
    !types ||
    !ts.isNamedImports(types) ||
    types.elements.length !== 1 ||
    types.elements[0]!.name.text !== 'NextConfig' ||
    types.elements[0]!.propertyName ||
    !pluginImport?.importClause ||
    pluginImport.importClause.isTypeOnly ||
    pluginImport.importClause.name?.text !== 'createNextIntlPlugin' ||
    pluginImport.importClause.namedBindings ||
    !developmentImport?.importClause ||
    developmentImport.attributes ||
    developmentImport.importClause.isTypeOnly ||
    developmentImport.importClause.name ||
    !developmentBindings ||
    !ts.isNamedImports(developmentBindings) ||
    developmentBindings.elements.length !== 1 ||
    developmentBindings.elements[0]!.isTypeOnly ||
    developmentBindings.elements[0]!.name.text !== 'createFrameworkDevelopmentPlugin' ||
    developmentBindings.elements[0]!.propertyName
  )
    findings.push({
      file: next,
      line: 1,
      reason: 'Fix: keep the fixed Next type/plugin imports and closed configuration statements.',
    });
  const allowed = [
    'reactStrictMode',
    'poweredByHeader',
    'logging',
    'images',
    'transpilePackages',
    'skipMiddlewareUrlNormalize',
    'skipTrailingSlashRedirect',
    'experimental',
    'webpack',
  ];
  if (JSON.stringify(properties(nextConfig)?.sort()) !== JSON.stringify(allowed.sort()))
    findings.push({
      file: next,
      line: 1,
      reason: 'Fix: keep Next configuration free of unapproved routing hooks or spreads.',
    });
  const webpack = nextConfig?.properties.find(
    (property) =>
      property.name && ts.isIdentifier(property.name) && property.name.text === 'webpack',
  );
  if (
    !webpack ||
    !ts.isMethodDeclaration(webpack) ||
    !nextFile ||
    syntaxPrinter.printNode(ts.EmitHint.Unspecified, webpack, nextFile) !==
      syntaxPrinter.printNode(ts.EmitHint.Unspecified, approvedWebpack, approvedWebpackSource)
  )
    findings.push({
      file: next,
      line: 1,
      reason: 'Fix: retain the approved development plugin and webpack extension alias.',
    });
  const exports = nextFile?.statements.filter(ts.isExportAssignment);
  const exported = exports?.length === 1 ? exports[0]!.expression : undefined;
  if (
    !exported ||
    !ts.isCallExpression(exported) ||
    exported.arguments.length !== 1 ||
    !ts.isIdentifier(exported.arguments[0]!) ||
    exported.arguments[0]!.text !== 'nextConfig' ||
    !ts.isCallExpression(exported.expression) ||
    !ts.isIdentifier(exported.expression.expression) ||
    exported.expression.expression.text !== 'createNextIntlPlugin' ||
    exported.expression.arguments.length !== 1 ||
    !ts.isStringLiteral(exported.expression.arguments[0]!) ||
    exported.expression.arguments[0]!.text !== './src/i18n/request.ts'
  )
    findings.push({
      file: next,
      line: 1,
      reason: 'Fix: export only the checked Next configuration through its fixed i18n plugin.',
    });
  for (const file of [middleware, nextFile])
    if (file)
      walk(file, (node) => {
        const owner = file === nextFile ? 'nextConfig' : 'config';
        const declaration = (file === nextFile ? nextConfig : config)?.parent;
        const declarationName =
          declaration && ts.isVariableDeclaration(declaration) ? declaration.name : undefined;
        const pluginArgument =
          file === nextFile && exported && ts.isCallExpression(exported)
            ? exported.arguments[0]
            : undefined;
        if (
          ts.isIdentifier(node) &&
          node.text === owner &&
          node !== declarationName &&
          node !== pluginArgument
        )
          findings.push(
            finding(node, 'Fix: keep the checked configuration private until its approved export.'),
          );
        const name = ts.isPropertyAccessExpression(node)
          ? node.name.text
          : ts.isElementAccessExpression(node) && ts.isStringLiteral(node.argumentExpression)
            ? node.argumentExpression.text
            : undefined;
        if (
          (file === nextFile && name === 'rewrites') ||
          (file === middleware &&
            name === 'matcher' &&
            ts.isBinaryExpression(node.parent) &&
            node.parent.left === node)
        )
          findings.push(
            finding(
              node,
              'Fix: do not replace the checked routing configuration after declaration.',
            ),
          );
      });
  return findings;
}

/** Native ownership is not a cache exception in the bundled rendering graph. */
export function admissionBoundaryFindings(graph: SourceGraph): Finding[] {
  const findings: Finding[] = [];
  for (const [name, targets] of graph.edges) {
    if (targets.includes(ADMISSION_RUNTIME))
      findings.push({
        file: name,
        line: 1,
        reason: 'Fix: only the native launcher imports the admission owner at runtime.',
      });
  }
  const facade = graph.files.get(ADMISSION_FACADE);
  if (!facade)
    return [
      ...findings,
      {
        file: ADMISSION_FACADE,
        line: 1,
        reason: 'Fix: retain the passive server-only admission facade.',
      },
    ];
  if (!hasServerOnlyMarker(facade))
    findings.push(finding(facade, 'Fix: mark the admission facade server-only.'));
  walk(facade, (node) => {
    const installer = (expression: ts.Node) =>
      ['Object.defineProperty', 'Object.defineProperties', 'Object.assign'].some((name) =>
        globalBuiltin(localInitializer(expression, graph), name, graph.checker),
      );
    const receiver = ts.isCallExpression(node) ? memberReceiver(node.expression) : undefined;
    if (
      (ts.isImportDeclaration(node) &&
        runtimeImport(node) &&
        constantString(node.moduleSpecifier, graph.checker) !== 'server-only') ||
      (ts.isNewExpression(node) && !globalBuiltin(node.expression, 'Error', graph.checker)) ||
      (ts.isCallExpression(node) &&
        (node.expression.kind === ts.SyntaxKind.ImportKeyword ||
          (ts.isIdentifier(node.expression) && node.expression.text === 'require') ||
          installer(node.expression) ||
          (receiver !== undefined &&
            ['call', 'apply', 'bind'].includes(memberName(node.expression, graph.checker) ?? '') &&
            installer(receiver))))
    )
      findings.push(
        finding(
          node,
          'Fix: retrieve the native holder lazily; the facade cannot construct or install state.',
        ),
      );
  });
  return [...findings, ...cacheFindings(graph, [ADMISSION_FACADE])];
}
const PUBLIC_HOP_HEADERS = new Set([
  'x-learnstack-host',
  'x-learnstack-hop-secret',
  'x-learnstack-visitor-address',
]);
const HOP_HEADERS = new Set([
  ...PUBLIC_HOP_HEADERS,
  'x-learnstack-native-session-secret',
  'x-learnstack-native-tenant-id',
  'x-learnstack-native-organization-id',
]);
const RAW_AUTHORITY_HEADERS = new Set([
  'host',
  'forwarded',
  'x-forwarded-host',
  'x-forwarded-for',
  'x-real-ip',
  ...HOP_HEADERS,
]);

export function walk(node: ts.Node, visitor: (node: ts.Node) => void): void {
  // JSON is a graph leaf, not executable syntax. buildSourceGraph separately
  // validates every JSON source strictly, so malformed data cannot evade census.
  if (ts.isSourceFile(node) && node.flags & ts.NodeFlags.JsonFile) return;
  visitor(node);
  ts.forEachChild(node, (child) => walk(child, visitor));
}

function unwrapped(node: ts.Node): ts.Node {
  if (
    ts.isParenthesizedExpression(node) ||
    ts.isAsExpression(node) ||
    ts.isTypeAssertionExpression(node) ||
    ts.isNonNullExpression(node) ||
    ts.isSatisfiesExpression(node) ||
    ts.isAwaitExpression(node)
  )
    return unwrapped(node.expression);
  return node;
}

function declarations(node: ts.Node, checker: ts.TypeChecker): readonly ts.Declaration[] {
  if (!ts.isIdentifier(node)) return [];
  // A shorthand property's name has a property symbol; follow its captured value.
  let symbol =
    ts.isShorthandPropertyAssignment(node.parent) && node.parent.name === node
      ? checker.getShorthandAssignmentValueSymbol(node.parent)
      : checker.getSymbolAtLocation(node);
  if (symbol && symbol.flags & ts.SymbolFlags.Alias) symbol = checker.getAliasedSymbol(symbol);
  return symbol?.declarations ?? [];
}

export function constantString(
  node: ts.Node | undefined,
  checker: ts.TypeChecker,
  visited = new Set<ts.Node>(),
): string | undefined {
  if (!node || visited.has(node)) return undefined;
  visited.add(node);
  node = unwrapped(node);
  if (ts.isStringLiteralLike(node)) return node.text;
  if (ts.isBinaryExpression(node) && node.operatorToken.kind === ts.SyntaxKind.PlusToken) {
    const left = constantString(node.left, checker, new Set(visited));
    const right = constantString(node.right, checker, new Set(visited));
    return left === undefined || right === undefined ? undefined : left + right;
  }
  for (const declaration of declarations(node, checker))
    if (
      ts.isVariableDeclaration(declaration) &&
      ts.isVariableDeclarationList(declaration.parent) &&
      declaration.parent.flags & ts.NodeFlags.Const
    ) {
      const value = constantString(declaration.initializer, checker, new Set(visited));
      if (value !== undefined) return value;
    }
  return undefined;
}

function propertyName(node: ts.PropertyName, checker: ts.TypeChecker): string | undefined {
  if (ts.isIdentifier(node)) return node.text;
  return constantString(ts.isComputedPropertyName(node) ? node.expression : node, checker);
}

function memberName(node: ts.Node, checker: ts.TypeChecker): string | undefined {
  node = unwrapped(node);
  if (ts.isPropertyAccessExpression(node)) return node.name.text;
  if (ts.isElementAccessExpression(node)) return constantString(node.argumentExpression, checker);
  return undefined;
}

function memberReceiver(node: ts.Node): ts.Expression | undefined {
  node = unwrapped(node);
  return ts.isPropertyAccessExpression(node) || ts.isElementAccessExpression(node)
    ? node.expression
    : undefined;
}

function objectBinding(
  node: ts.BindingElement,
  checker: ts.TypeChecker,
): { readonly name: string; readonly receiver: ts.Expression } | undefined {
  if (node.dotDotDotToken || !ts.isObjectBindingPattern(node.parent)) return undefined;
  const declaration = node.parent.parent;
  const property = node.propertyName ?? (ts.isIdentifier(node.name) ? node.name : undefined);
  const name = property ? propertyName(property, checker) : undefined;
  return name && ts.isVariableDeclaration(declaration) && declaration.initializer
    ? { name, receiver: declaration.initializer }
    : undefined;
}

function globalObject(
  node: ts.Node,
  checker: ts.TypeChecker,
  visited = new Set<ts.Node>(),
  lookup = declarations,
): boolean {
  node = unwrapped(node);
  if (visited.has(node)) return false;
  visited.add(node);
  if (ts.isIdentifier(node)) {
    const bindings = lookup(node, checker);
    if (['globalThis', 'window', 'self', 'global'].includes(node.text) && bindings.length === 0)
      return true;
    return bindings.some(
      (declaration) =>
        ts.isVariableDeclaration(declaration) &&
        declaration.initializer !== undefined &&
        globalObject(declaration.initializer, checker, visited, lookup),
    );
  }
  return false;
}

function globalFetch(node: ts.Node, graph: SourceGraph, visited = new Set<ts.Node>()): boolean {
  const { checker } = graph;
  node = unwrapped(node);
  if (visited.has(node)) return false;
  visited.add(node);
  const receiver = memberReceiver(node);
  if (
    receiver &&
    ['bind', 'call', 'apply'].includes(memberName(node, checker) ?? '') &&
    globalFetch(receiver, graph, visited)
  )
    return true;
  if (ts.isCallExpression(node) && memberName(node.expression, checker) === 'bind')
    return globalFetch(node.expression, graph, visited);
  if (receiver && memberName(node, checker) === 'fetch' && globalObject(receiver, checker))
    return true;
  if (!ts.isIdentifier(node)) return false;
  const bindings = new Set([
    ...(checker.getSymbolAtLocation(node)?.declarations ?? []),
    ...declarations(node, checker),
  ]);
  if (node.text === 'fetch' && bindings.size === 0) return true;
  return [...bindings].some((declaration) => {
    if (ts.isExportAssignment(declaration))
      return globalFetch(declaration.expression, graph, visited);
    if (ts.isImportClause(declaration) && !declaration.isTypeOnly) {
      const statement = declaration.parent;
      const specifier = constantString(statement.moduleSpecifier, checker);
      const fileName = specifier
        ? graph.resolveModule(specifier, statement.getSourceFile().fileName)
        : undefined;
      return (
        (fileName ? graph.files.get(fileName)?.statements : [])?.some(
          (exported) =>
            ts.isExportAssignment(exported) &&
            !exported.isExportEquals &&
            globalFetch(exported.expression, graph, visited),
        ) ?? false
      );
    }
    if (ts.isVariableDeclaration(declaration) && declaration.initializer)
      return globalFetch(declaration.initializer, graph, visited);
    if (ts.isBindingElement(declaration) && ts.isObjectBindingPattern(declaration.parent)) {
      const container = declaration.parent.parent;
      return (
        ts.isVariableDeclaration(container) &&
        container.initializer !== undefined &&
        (declaration.propertyName
          ? propertyName(declaration.propertyName, checker)
          : ts.isIdentifier(declaration.name)
            ? declaration.name.text
            : undefined) === 'fetch' &&
        globalObject(container.initializer, checker)
      );
    }
    return false;
  });
}

function finding(node: ts.Node, reason: string): Finding {
  const file = node.getSourceFile();
  return {
    file: file.fileName,
    line: file.getLineAndCharacterOfPosition(node.getStart()).line + 1,
    reason,
  };
}

function runtimeImport(node: ts.ImportDeclaration): boolean {
  // Conservative source policy: tsc verbatim emission retains inline type-only
  // edges; pinned Next SWC erases them. Declaration-level type edges are excluded.
  return !node.importClause?.isTypeOnly;
}

function runtimeExport(node: ts.ExportDeclaration): boolean {
  return !node.isTypeOnly;
}

export type ResolutionConfig = {
  readonly baseUrl?: string;
  readonly pathsBasePath?: string;
  readonly paths?: Readonly<Record<string, readonly string[]>>;
};
export type WorkspaceEntry = {
  readonly name?: string;
  readonly main?: string;
  readonly exports?: unknown;
};

/** Validate the real inherited configuration against this deliberately bounded resolver. */
export function resolutionCensusFindings(
  configs: Readonly<Record<string, ResolutionConfig>>,
  packages: Readonly<Record<string, WorkspaceEntry>>,
): Finding[] {
  const findings: Finding[] = [];
  for (const [file, config] of Object.entries(configs)) {
    const web = file.startsWith('apps/web/');
    if (
      config.baseUrl !== undefined ||
      JSON.stringify(config.paths ?? {}) !== JSON.stringify(web ? { '@/*': ['./src/*'] } : {}) ||
      (config.paths !== undefined && config.pathsBasePath !== 'apps/web')
    )
      findings.push({
        file,
        line: 1,
        reason:
          'Unsupported inherited module aliases: update the bounded source resolver and its controls.',
      });
  }
  for (const [directory, entry] of Object.entries(packages)) {
    const file = `${directory}/package.json`;
    const exports = entry.exports;
    if (
      entry.name !== '@learnstack/' + directory.split('/').at(-1) ||
      typeof exports !== 'object' ||
      exports === null ||
      Array.isArray(exports) ||
      !Object.hasOwn(exports, '.') ||
      Object.entries(exports).some(([key, value]) => {
        const subpath = key === '.' ? 'index' : key.startsWith('./') ? key.slice(2) : undefined;
        return (
          !subpath ||
          subpath.includes('*') ||
          (value !== `./src/${subpath}.ts` &&
            value !== `./src/${subpath}.tsx` &&
            !(
              directory === 'packages/sdk' &&
              [
                'index',
                'server',
                'authenticated-server',
                'administration-server',
                'invitation-entry-server',
                'public-server',
              ].includes(subpath) &&
              value === `./dist/${subpath}.js`
            ))
        );
      }) ||
      (entry.main !== undefined && entry.main !== (exports as Record<string, unknown>)['.'])
    )
      findings.push({
        file,
        line: 1,
        reason:
          'Unsupported workspace exports: update the bounded source resolver and its controls.',
      });
  }
  return findings;
}

export function unsupportedSourceFindings(names: readonly string[]): Finding[] {
  return names
    .filter(
      (name) =>
        /\.(?:mts|cts|[cm]?js|jsx)$/.test(name) &&
        !/\.(?:test|spec|d)\.(?:[cm]?[jt]s|jsx)$/.test(name),
    )
    .map((file) => ({
      file,
      line: 1,
      reason:
        'Unsupported production module extension: include it in the source census and resolver before use.',
    }));
}

type GraphSourceSyntax = {
  readonly file: ts.SourceFile;
  readonly imports: readonly { readonly expression: ts.Node | undefined; readonly node: ts.Node }[];
};

function graphSourceSyntax(name: string, source: string): GraphSourceSyntax {
  const file = ts.createSourceFile(
    name,
    source,
    ts.ScriptTarget.ES2022,
    true,
    name.endsWith('.json')
      ? ts.ScriptKind.JSON
      : name.endsWith('.tsx')
        ? ts.ScriptKind.TSX
        : ts.ScriptKind.TS,
  );
  const imports: { expression: ts.Node | undefined; node: ts.Node }[] = [];
  const add = (expression: ts.Node | undefined, node: ts.Node) =>
    imports.push({ expression, node });
  walk(file, (node) => {
    if (ts.isImportDeclaration(node) && runtimeImport(node)) add(node.moduleSpecifier, node);
    else if (ts.isExportDeclaration(node) && node.moduleSpecifier && runtimeExport(node))
      add(node.moduleSpecifier, node);
    else if (
      ts.isImportEqualsDeclaration(node) &&
      !node.isTypeOnly &&
      ts.isExternalModuleReference(node.moduleReference)
    )
      add(node.moduleReference.expression, node);
    else if (
      ts.isCallExpression(node) &&
      (node.expression.kind === ts.SyntaxKind.ImportKeyword ||
        (ts.isIdentifier(node.expression) && node.expression.text === 'require'))
    )
      add(node.arguments[0], node);
  });
  return { file, imports };
}

/** Reuse syntax only within one owner; every census gets a fresh checker and graph. */
export function createSourceGraphEvaluator(): (sources: SourceCensus) => SourceGraph {
  let previous = new Map<string, GraphSourceSyntax & { readonly source: string }>();
  return (sources) => {
    const current = new Map<string, GraphSourceSyntax & { readonly source: string }>();
    const graph = evaluateSourceGraph(sources, (name, source) => {
      const cached = previous.get(name);
      const syntax =
        cached?.source === source ? cached : { source, ...graphSourceSyntax(name, source) };
      current.set(name, syntax);
      return syntax;
    });
    // Keep one current text/version per present path; removed paths cannot survive.
    previous = current;
    return graph;
  };
}

export function buildSourceGraph(sources: SourceCensus): SourceGraph {
  return evaluateSourceGraph(sources, graphSourceSyntax);
}

function evaluateSourceGraph(
  sources: SourceCensus,
  syntax: (name: string, source: string) => GraphSourceSyntax,
): SourceGraph {
  const unresolved: Finding[] = [];
  for (const [file, source] of Object.entries(sources)) {
    if (!file.endsWith('.json')) continue;
    try {
      JSON.parse(source);
    } catch {
      unresolved.push({
        file,
        line: 1,
        reason: 'Malformed JSON module: use strict inert JSON in the production census.',
      });
    }
  }
  const parsed = new Map(
    Object.entries(sources).map(([name, source]) => [name, syntax(name, source)]),
  );
  const files = new Map([...parsed].map(([name, value]) => [name, value.file]));
  const resolveModule = (specifier: string, from: string): string | undefined => {
    let base: string;
    if (specifier.startsWith('.'))
      base = posix.normalize(posix.join(posix.dirname(from), specifier));
    else if (specifier.startsWith('@/')) base = 'apps/web/src/' + specifier.slice(2);
    else if (specifier.startsWith('@learnstack/')) {
      const [pkg, ...path] = specifier.slice('@learnstack/'.length).split('/');
      base = `packages/${pkg}/src/${path.length === 0 ? 'index' : path.join('/')}`;
    } else return undefined;
    return [
      base,
      ...(base.endsWith('.js') ? [base.slice(0, -3) + '.ts'] : []),
      base + '.ts',
      base + '.tsx',
      base + '/index.ts',
      base + '/index.tsx',
    ].find((name) => files.has(name));
  };
  const options: ts.CompilerOptions = {
    noLib: true,
    resolveJsonModule: true,
    target: ts.ScriptTarget.ES2022,
    jsx: ts.JsxEmit.Preserve,
  };
  const host: ts.CompilerHost = {
    getSourceFile: (name) => files.get(name),
    getDefaultLibFileName: () => '',
    writeFile: () => {},
    getCurrentDirectory: () => '',
    getDirectories: () => [],
    fileExists: (name) => files.has(name),
    readFile: (name) => sources[name],
    getCanonicalFileName: (name) => name,
    useCaseSensitiveFileNames: () => true,
    getNewLine: () => '\n',
    resolveModuleNames: (names, from) =>
      names.map((name) => {
        const resolved = resolveModule(name, from);
        return resolved ? { resolvedFileName: resolved } : undefined;
      }),
  };
  const checker = ts.createProgram([...files.keys()], options, host).getTypeChecker();
  const edges = new Map<string, string[]>();
  for (const [name, value] of parsed) {
    const targets: string[] = [];
    const add = (expression: ts.Node | undefined, node: ts.Node) => {
      const specifier = constantString(expression, checker);
      if (specifier === undefined) {
        unresolved.push(
          finding(node, 'Non-static module path: use a literal or constant local module path.'),
        );
        return;
      }
      const resolved = resolveModule(specifier, name);
      if (resolved) targets.push(resolved);
      else if (specifier.endsWith('.css'))
        return; // Inert stylesheet, never a JS authority/caching module.
      else if (
        specifier.startsWith('.') ||
        specifier.startsWith('@/') ||
        specifier.startsWith('@learnstack/')
      )
        unresolved.push(
          finding(
            node,
            `Unresolved local module ${specifier}: include its production source in the census.`,
          ),
        );
    };
    // Occurrences are syntax-only; values and targets use this census's checker/resolver.
    for (const { expression, node } of value.imports) add(expression, node);
    edges.set(name, [...new Set(targets)].sort());
  }
  return { files, checker, edges, unresolved, resolveModule };
}

export function reachable(graph: SourceGraph, roots: readonly string[]): string[] {
  const seen = new Set<string>();
  const visit = (name: string) => {
    if (seen.has(name) || !graph.files.has(name)) return;
    seen.add(name);
    for (const next of graph.edges.get(name) ?? []) visit(next);
  };
  roots.forEach(visit);
  return [...seen].sort();
}

/** Selected protected RSCs may read the prepared value, never start continuation work. */
export function preparedPageRenderFindings(
  graph: SourceGraph,
  roots: readonly string[],
): Finding[] {
  const findings: Finding[] = [];
  const seen = new Set<string>();
  const facade = 'apps/web/src/server/auth/page.ts';
  const shell = 'apps/web/src/components/auth/shell.tsx';
  const ingressImports: Readonly<Record<string, readonly string[]>> = {
    'node:crypto': ['createHmac', 'timingSafeEqual'],
    'node:fs': ['closeSync', 'constants', 'fstatSync', 'openSync', 'readFileSync', 'readSync'],
    'node:net': ['isIP'],
    'node:path': ['resolve'],
    './auth/http-paths.js': ['AUTH_INPUT_LIMIT', 'BFF_POST_PATHS', 'bffPostTarget'],
    './auth/page-query.js': ['validTarget'],
  };
  const namedImports = (statement: ts.ImportDeclaration): string[] | null => {
    const clause = statement.importClause;
    const bindings = clause?.namedBindings;
    if (clause?.name || !bindings || !ts.isNamedImports(bindings)) return null;
    return bindings.elements
      .filter((binding) => !binding.isTypeOnly)
      .map((binding) =>
        binding.propertyName
          ? binding.propertyName.text + ':' + binding.name.text
          : binding.name.text,
      )
      .sort();
  };
  const checkProvenanceLeaf = (file: ts.SourceFile) => {
    const imported = new Map<string, { specifier: string; member: string }>();
    for (const statement of file.statements) {
      if (
        !ts.isImportDeclaration(statement) ||
        !runtimeImport(statement) ||
        !ts.isStringLiteral(statement.moduleSpecifier)
      )
        continue;
      const specifier = statement.moduleSpecifier.text;
      const expected = ingressImports[specifier];
      if (
        !expected ||
        JSON.stringify(namedImports(statement)) !== JSON.stringify([...expected].sort())
      )
        findings.push(
          finding(
            statement,
            'Fix: keep the provenance leaf imports exact; it is not an IO exemption.',
          ),
        );
      const bindings = statement.importClause?.namedBindings;
      if (bindings && ts.isNamedImports(bindings))
        for (const binding of bindings.elements)
          imported.set(binding.name.text, {
            specifier,
            member: binding.propertyName?.text ?? binding.name.text,
          });
    }
    const allowed = new Set([
      'node:crypto#createHmac',
      'node:crypto#timingSafeEqual',
      'node:net#isIP',
      './auth/page-query.js#validTarget',
    ]);
    const inspected = new Set<ts.Node>();
    const inspect = (declaration: ts.Node): void => {
      if (inspected.has(declaration)) return;
      inspected.add(declaration);
      walk(declaration, (node) => {
        if (!ts.isIdentifier(node)) return;
        const binding = imported.get(node.text);
        if (binding && !allowed.has(binding.specifier + '#' + binding.member))
          findings.push(
            finding(
              node,
              'Fix: the passive provenance call cannot reach configuration or arbitrary IO.',
            ),
          );
        for (const next of declarations(node, graph.checker))
          if (
            next.getSourceFile() === file &&
            (ts.isFunctionDeclaration(next) || ts.isVariableDeclaration(next))
          )
            inspect(next);
      });
    };
    for (const statement of file.statements)
      if (
        (ts.isFunctionDeclaration(statement) && statement.name?.text === 'verifyProvenance') ||
        ts.isVariableStatement(statement) ||
        ts.isExpressionStatement(statement)
      )
        inspect(statement);
  };
  const visit = (name: string): void => {
    if (seen.has(name)) return;
    seen.add(name);
    const file = graph.files.get(name);
    if (!file || hasDirective(file, 'use client') || file.flags & ts.NodeFlags.JsonFile) return;
    if (name === INGRESS) checkProvenanceLeaf(file);
    const passiveCalls = new Set<string>();
    for (const statement of file.statements) {
      if (
        !ts.isImportDeclaration(statement) ||
        !runtimeImport(statement) ||
        !ts.isStringLiteral(statement.moduleSpecifier)
      )
        continue;
      const specifier = statement.moduleSpecifier.text;
      const bindings = statement.importClause?.namedBindings;
      if (
        graph.resolveModule(specifier, name) === INGRESS &&
        (name !== facade ||
          JSON.stringify(namedImports(statement)) !==
            JSON.stringify(['INGRESS_HEADER', 'verifyProvenance']))
      )
        findings.push(
          finding(
            statement,
            'Fix: protected rendering reaches ingress only through the exact passive provenance edge.',
          ),
        );
      if (bindings && ts.isNamedImports(bindings)) {
        for (const binding of bindings.elements) {
          const imported = binding.propertyName?.text ?? binding.name.text;
          if (
            (graph.resolveModule(specifier, name) === facade &&
              ['preparedPage', 'optionalPreparedPage'].includes(imported)) ||
            (name === facade && specifier === 'next/headers' && imported === 'headers')
          )
            passiveCalls.add(binding.name.text);
          if (['after', 'unstable_after'].includes(imported))
            findings.push(
              finding(binding, 'Fix: protected rendering cannot register background work.'),
            );
        }
      }
      if (
        name !== INGRESS &&
        /^(?:node:)?(?:fs|http|https|net|tls|child_process|worker_threads)(?:\/|$)/.test(specifier)
      )
        findings.push(finding(statement, 'Fix: native preparation owns protected IO.'));
    }
    if (name === facade) passiveCalls.add('optionalPreparedPage');
    walk(file, (node) => {
      if (
        ts.isExportDeclaration(node) &&
        node.moduleSpecifier &&
        runtimeExport(node) &&
        constantString(node.moduleSpecifier, graph.checker) !== undefined &&
        graph.resolveModule(constantString(node.moduleSpecifier, graph.checker)!, name) === INGRESS
      )
        findings.push(
          finding(node, 'Fix: do not re-export native ingress authority into protected rendering.'),
        );
      if (
        ts.isIdentifier(node) &&
        ['setTimeout', 'setInterval', 'setImmediate', 'queueMicrotask'].includes(node.text)
      )
        findings.push(
          finding(node, 'Fix: protected rendering cannot borrow a background scheduler.'),
        );
      if (
        ts.isAwaitExpression(node) &&
        (!ts.isCallExpression(node.expression) ||
          !ts.isIdentifier(node.expression.expression) ||
          !passiveCalls.has(node.expression.expression.text))
      )
        findings.push(
          finding(node, 'Fix: protected rendering awaits only its passive prepared page lookup.'),
        );
      if (
        (ts.isFunctionDeclaration(node) ||
          ts.isFunctionExpression(node) ||
          ts.isArrowFunction(node) ||
          ts.isMethodDeclaration(node)) &&
        node.modifiers?.some((modifier) => modifier.kind === ts.SyntaxKind.AsyncKeyword)
      ) {
        const method =
          'name' in node && node.name && ts.isIdentifier(node.name) ? node.name.text : '';
        if (
          !(name === facade && ['preparedPage', 'optionalPreparedPage'].includes(method)) &&
          !(
            name === shell &&
            ['AccountPage', 'AccountShell', 'accountPageMetadata'].includes(method)
          )
        )
          findings.push(
            finding(
              node,
              'Fix: keep selected protected views synchronous after their passive read.',
            ),
          );
      }
      if (
        ts.isNewExpression(node) &&
        ts.isIdentifier(node.expression) &&
        node.expression.text === 'Promise'
      )
        findings.push(
          finding(node, 'Fix: protected rendering cannot create unowned promise work.'),
        );
      if (ts.isCallExpression(node)) {
        const call = node.expression;
        if (
          ts.isIdentifier(call) &&
          call.text === 'require' &&
          constantString(node.arguments[0], graph.checker) !== undefined &&
          graph.resolveModule(constantString(node.arguments[0], graph.checker)!, name) === INGRESS
        )
          findings.push(
            finding(
              node,
              'Fix: protected rendering reaches ingress only through the exact passive provenance edge.',
            ),
          );
        const method = ts.isIdentifier(call)
          ? call.text
          : ts.isPropertyAccessExpression(call)
            ? call.name.text
            : ts.isElementAccessExpression(call) && ts.isStringLiteralLike(call.argumentExpression)
              ? call.argumentExpression.text
              : undefined;
        if (
          method &&
          [
            'then',
            'catch',
            'finally',
            'after',
            'unstable_after',
            'waitUntil',
            'setTimeout',
            'setInterval',
            'setImmediate',
            'queueMicrotask',
            'fetch',
          ].includes(method)
        )
          findings.push(
            finding(node, 'Fix: protected rendering cannot schedule API or continuation work.'),
          );
        if (call.kind === ts.SyntaxKind.ImportKeyword)
          findings.push(finding(node, 'Fix: keep the protected render dependency closure static.'));
      }
    });
    for (const next of graph.edges.get(name) ?? []) visit(next);
  };
  roots.forEach(visit);
  return findings;
}

export function hasDirective(file: ts.SourceFile, directive: string): boolean {
  if (file.flags & ts.NodeFlags.JsonFile) return false;
  for (const statement of file.statements) {
    if (!ts.isExpressionStatement(statement) || !ts.isStringLiteral(statement.expression)) break;
    if (statement.expression.text === directive) return true;
  }
  return false;
}

export function hasServerOnlyMarker(file: ts.SourceFile): boolean {
  return file.statements.some(
    (node) =>
      ts.isImportDeclaration(node) &&
      runtimeImport(node) &&
      ts.isStringLiteral(node.moduleSpecifier) &&
      node.moduleSpecifier.text === 'server-only',
  );
}

export function publicLayoutPolicyFindings(graph: SourceGraph): Finding[] {
  const file = graph.files.get(PUBLIC_LAYOUT);
  if (!file)
    return [
      {
        file: PUBLIC_LAYOUT,
        line: 1,
        reason: 'Fix: retain the public layout and its dynamic/no-store policy.',
      },
    ];
  const settings = new Map<string, ts.Expression>();
  for (const statement of file.statements) {
    if (
      !ts.isVariableStatement(statement) ||
      !statement.modifiers?.some((modifier) => modifier.kind === ts.SyntaxKind.ExportKeyword)
    )
      continue;
    for (const declaration of statement.declarationList.declarations)
      if (ts.isIdentifier(declaration.name) && declaration.initializer)
        settings.set(declaration.name.text, declaration.initializer);
  }
  const findings: Finding[] = [];
  for (const [name, expected] of [
    ['dynamic', 'force-dynamic'],
    ['fetchCache', 'force-no-store'],
  ] as const)
    if (constantString(settings.get(name), graph.checker) !== expected)
      findings.push(finding(file, `Fix: export ${name} = '${expected}' from the public layout.`));
  const revalidate = settings.get('revalidate');
  if (!revalidate || !ts.isNumericLiteral(revalidate) || Number(revalidate.text) !== 0)
    findings.push(finding(file, 'Fix: export revalidate = 0 from the public layout.'));
  return findings;
}

export function transportFindings(graph: SourceGraph): Finding[] {
  const findings: Finding[] = [];
  for (const [name, file] of graph.files) {
    const allowedHeader = (header: string) =>
      name === NATIVE_API_TRANSPORT ||
      ([ADAPTER, NATIVE_INVITATION_HTTP].includes(name) && PUBLIC_HOP_HEADERS.has(header));
    walk(file, (node) => {
      if (
        name !== ADAPTER &&
        ts.isCallExpression(node) &&
        globalFetch(node.expression, graph) &&
        !(name === BFF_BROWSER_ADAPTER && fixedBffExtension(node, file))
      )
        findings.push(
          finding(node, 'Fix: call the configured public SDK adapter instead of global fetch.'),
        );
      if (
        name !== ADAPTER &&
        ts.isCallExpression(node) &&
        node.arguments.some((value) => globalFetch(value, graph))
      )
        findings.push(
          finding(
            node,
            'Fix: inject transport; do not pass global fetch outside the configured adapter.',
          ),
        );
      if (
        name !== ADAPTER &&
        (ts.isVariableDeclaration(node) || ts.isParameter(node) || ts.isPropertyAssignment(node)) &&
        node.initializer &&
        globalFetch(node.initializer, graph)
      )
        findings.push(
          finding(
            node,
            'Fix: inject transport; do not store or default to global fetch outside the configured adapter.',
          ),
        );
      if (name !== ADAPTER && ts.isExportAssignment(node) && globalFetch(node.expression, graph))
        findings.push(
          finding(
            node,
            'Fix: inject transport; do not export global fetch outside the configured adapter.',
          ),
        );
      let key: string | undefined;
      if (ts.isPropertyAssignment(node) || ts.isShorthandPropertyAssignment(node))
        key = propertyName(node.name, graph.checker);
      if (ts.isBinaryExpression(node) && node.operatorToken.kind === ts.SyntaxKind.EqualsToken)
        key = memberName(node.left, graph.checker);
      if (
        ts.isCallExpression(node) &&
        ['set', 'append'].includes(memberName(node.expression, graph.checker) ?? '')
      )
        key = constantString(node.arguments[0], graph.checker);
      // Headers' iterable initializer is another ordinary setter spelling.
      if (ts.isNewExpression(node) && globalBuiltin(node.expression, 'Headers', graph.checker)) {
        const pairs = node.arguments?.[0];
        if (pairs && ts.isArrayLiteralExpression(pairs))
          for (const pair of pairs.elements)
            if (ts.isArrayLiteralExpression(pair)) {
              const header = constantString(pair.elements[0], graph.checker);
              if (
                header &&
                HOP_HEADERS.has(header.toLowerCase()) &&
                !allowedHeader(header.toLowerCase())
              )
                findings.push(
                  finding(pair, 'Fix: construct API-hop headers only in the configured adapter.'),
                );
            }
      }
      if (key && HOP_HEADERS.has(key.toLowerCase()) && !allowedHeader(key.toLowerCase()))
        findings.push(
          finding(node, 'Fix: construct API-hop headers only in the configured adapter.'),
        );
    });
  }
  return findings;
}

/** Browser persistence and script-readable cookies cannot become credential stores. */
export function browserStorageFindings(graph: SourceGraph): Finding[] {
  const findings: Finding[] = [];
  // Cache only context-free declarations within this fixed checker/analysis.
  // Recursive boolean answers still depend on each path's visited set.
  const bindings = new WeakMap<ts.Node, readonly ts.Declaration[]>();
  const lookup: typeof declarations = (node, checker) => {
    const cached = bindings.get(node);
    if (cached !== undefined) return cached;
    const current = declarations(node, checker);
    bindings.set(node, current);
    return current;
  };
  for (const file of graph.files.values())
    walk(file, (node) => {
      const expression = unwrapped(node);
      if (
        !ts.isIdentifier(expression) &&
        !ts.isPropertyAccessExpression(expression) &&
        !ts.isElementAccessExpression(expression)
      )
        return;
      if (
        ['localStorage', 'sessionStorage', 'indexedDB', 'cookieStore', 'document.cookie'].some(
          (name) => globalBuiltin(node, name, graph.checker, new Set(), lookup),
        )
      )
        findings.push(
          finding(node, 'Fix: keep browser credentials in opaque HttpOnly host cookies.'),
        );
    });
  return findings;
}

/** One fixed same-origin browser action, not an arbitrary fetch exception. */
function fixedBffExtension(node: ts.CallExpression, file: ts.SourceFile): boolean {
  if (node.arguments.length !== 2) return false;
  const [path, options] = node.arguments;
  if (
    !path ||
    !ts.isStringLiteral(path) ||
    path.text !== '/api/auth/extend' ||
    !options ||
    !ts.isObjectLiteralExpression(options)
  )
    return false;
  const fields = new Map<string, ts.Expression>();
  for (const field of options.properties) {
    if (
      !ts.isPropertyAssignment(field) ||
      !ts.isIdentifier(field.name) ||
      fields.has(field.name.text)
    )
      return false;
    fields.set(field.name.text, field.initializer);
  }
  if (
    [...fields.keys()].sort().join(',') !== 'body,cache,credentials,headers,method,redirect,signal'
  )
    return false;
  for (const [key, expected] of Object.entries({
    method: 'POST',
    credentials: 'same-origin',
    cache: 'no-store',
    redirect: 'error',
  })) {
    const field = fields.get(key);
    if (!field || !ts.isStringLiteral(field) || field.text !== expected) return false;
  }
  const headers = fields.get('headers');
  if (!headers || !ts.isObjectLiteralExpression(headers) || headers.properties.length !== 1)
    return false;
  const header = headers.properties[0];
  if (
    !header ||
    !ts.isPropertyAssignment(header) ||
    !ts.isStringLiteral(header.name) ||
    header.name.text !== 'content-type' ||
    !ts.isStringLiteral(header.initializer) ||
    header.initializer.text !== 'application/x-www-form-urlencoded;charset=UTF-8'
  )
    return false;
  const expression = (name: string) => fields.get(name)?.getText(file).replace(/[\s_]/g, '');
  return (
    expression('body') === 'newURLSearchParams({csrfToken}).toString()' &&
    expression('signal') === 'AbortSignal.timeout(10000)'
  );
}

function processObject(
  node: ts.Node,
  checker: ts.TypeChecker,
  visited = new Set<ts.Node>(),
): boolean {
  node = unwrapped(node);
  if (visited.has(node)) return false;
  visited.add(node);
  if (ts.isIdentifier(node) && node.text === 'process' && declarations(node, checker).length === 0)
    return true;
  return declarations(node, checker).some(
    (declaration) =>
      ts.isVariableDeclaration(declaration) &&
      declaration.initializer !== undefined &&
      processObject(declaration.initializer, checker, visited),
  );
}

function environmentCollection(
  node: ts.Node,
  checker: ts.TypeChecker,
  visited = new Set<ts.Node>(),
): boolean {
  node = unwrapped(node);
  if (visited.has(node)) return false;
  visited.add(node);
  const receiver = memberReceiver(node);
  if (memberName(node, checker) === 'env' && receiver && processObject(receiver, checker))
    return true;
  return declarations(node, checker).some((declaration) => {
    if (ts.isBindingElement(declaration)) {
      const binding = objectBinding(declaration, checker);
      return binding?.name === 'env' && processObject(binding.receiver, checker);
    }
    return (
      ts.isVariableDeclaration(declaration) &&
      declaration.initializer !== undefined &&
      environmentCollection(declaration.initializer, checker, visited)
    );
  });
}

export function privateServerFiles(graph: SourceGraph): string[] {
  return [...graph.files]
    .filter(([name, file]) => {
      if (
        name.includes('/src/server/') ||
        (name.startsWith('apps/web/src/i18n/messages/') && name.endsWith('.json')) ||
        name === SDK_SERVER ||
        name === SDK_AUTHENTICATED ||
        name === SDK_ADMINISTRATION ||
        name === SDK_INVITATION_ENTRY ||
        hasServerOnlyMarker(file)
      )
        return true;
      let privateEnvironment = false;
      walk(file, (node) => {
        const receiver = memberReceiver(node);
        if (
          receiver &&
          environmentCollection(receiver, graph.checker) &&
          (memberName(node, graph.checker) ?? '').startsWith('LEARNSTACK_PUBLIC_')
        )
          privateEnvironment = true;
        if (ts.isBindingElement(node)) {
          const binding = objectBinding(node, graph.checker);
          if (
            binding?.name.startsWith('LEARNSTACK_PUBLIC_') &&
            environmentCollection(binding.receiver, graph.checker)
          )
            privateEnvironment = true;
        }
      });
      return privateEnvironment;
    })
    .map(([name]) => name)
    .sort();
}

export function clientBoundaryFindings(graph: SourceGraph): Finding[] {
  const privateFiles = new Set(privateServerFiles(graph));
  return [...graph.files].flatMap(([name, file]) =>
    hasDirective(file, 'use client')
      ? reachable(graph, [name])
          .filter((target) => privateFiles.has(target))
          .map((target) => ({
            file: name,
            line: 1,
            reason: `Fix: pass public data through server props; client imports reach private module ${target}.`,
          }))
      : [],
  );
}

type ModuleValueOrigin =
  | { readonly kind: 'external'; readonly specifier: string; readonly name: string }
  | { readonly kind: 'namespace'; readonly specifier: string; readonly from: string };

type ValueResolution = {
  readonly nodes: Set<ts.Node>;
  readonly exports: Set<string>;
};

function namespaceMemberOrigins(
  origins: readonly ModuleValueOrigin[],
  member: string,
  graph: SourceGraph,
  resolution: ValueResolution,
): ModuleValueOrigin[] {
  return origins.flatMap((origin) =>
    origin.kind === 'namespace'
      ? moduleValueOrigins(origin.specifier, origin.from, member, graph, resolution)
      : [],
  );
}

function declarationValueOrigins(
  declaration: ts.Node,
  graph: SourceGraph,
  resolution: ValueResolution,
): ModuleValueOrigin[] {
  if (ts.isNamespaceImport(declaration) || ts.isNamespaceExport(declaration)) {
    const statement = ts.isNamespaceImport(declaration)
      ? declaration.parent.parent
      : declaration.parent;
    if (
      (!ts.isImportDeclaration(statement) && !ts.isExportDeclaration(statement)) ||
      (ts.isImportDeclaration(statement) && statement.importClause?.isTypeOnly) ||
      (ts.isExportDeclaration(statement) && statement.isTypeOnly)
    )
      return [];
    const specifier = constantString(statement.moduleSpecifier, graph.checker);
    return specifier === undefined
      ? []
      : [{ kind: 'namespace', specifier, from: statement.getSourceFile().fileName }];
  }
  if (
    ts.isImportSpecifier(declaration) ||
    ts.isExportSpecifier(declaration) ||
    ts.isImportClause(declaration)
  )
    return bindingValueOrigins(declaration, graph, resolution);
  if (ts.isExportAssignment(declaration))
    return valueOrigins(declaration.expression, graph, resolution);
  if (ts.isVariableDeclaration(declaration) && declaration.initializer)
    return valueOrigins(declaration.initializer, graph, resolution);
  if (ts.isBindingElement(declaration)) {
    const binding = objectBinding(declaration, graph.checker);
    return binding
      ? namespaceMemberOrigins(
          valueOrigins(binding.receiver, graph, resolution),
          binding.name,
          graph,
          resolution,
        )
      : [];
  }
  return [];
}

function valueOrigins(
  node: ts.Node,
  graph: SourceGraph,
  resolution: ValueResolution,
): ModuleValueOrigin[] {
  node = unwrapped(node);
  if (resolution.nodes.has(node)) return [];
  resolution.nodes.add(node);
  try {
    if (ts.isIdentifier(node)) {
      // Preserve the original import: external bodies and erased type bindings are opaque.
      const bindings = graph.checker.getSymbolAtLocation(node)?.declarations ?? [];
      return bindings.flatMap((declaration) =>
        declarationValueOrigins(declaration, graph, resolution),
      );
    }
    const receiver = memberReceiver(node);
    const member = memberName(node, graph.checker);
    return receiver && member !== undefined
      ? namespaceMemberOrigins(valueOrigins(receiver, graph, resolution), member, graph, resolution)
      : [];
  } finally {
    resolution.nodes.delete(node);
  }
}

function bindingValueOrigins(
  binding: ts.ImportSpecifier | ts.ExportSpecifier | ts.ImportClause,
  graph: SourceGraph,
  resolution: ValueResolution,
): ModuleValueOrigin[] {
  if (binding.isTypeOnly) return [];
  const statement = ts.isImportClause(binding)
    ? binding.parent
    : ts.isImportSpecifier(binding)
      ? binding.parent.parent.parent
      : binding.parent.parent;
  if (!ts.isImportDeclaration(statement) && !ts.isExportDeclaration(statement)) return [];
  if (
    (ts.isExportDeclaration(statement) && statement.isTypeOnly) ||
    (ts.isImportDeclaration(statement) && statement.importClause?.isTypeOnly)
  )
    return [];
  if (!statement.moduleSpecifier && ts.isExportSpecifier(binding)) {
    const target = graph.checker.getExportSpecifierLocalTargetSymbol(binding);
    return (target?.declarations ?? []).flatMap((declaration) =>
      declarationValueOrigins(declaration, graph, resolution),
    );
  }
  const specifier = constantString(statement.moduleSpecifier, graph.checker);
  const name = ts.isImportClause(binding) ? 'default' : (binding.propertyName ?? binding.name).text;
  return specifier === undefined
    ? []
    : moduleValueOrigins(specifier, statement.getSourceFile().fileName, name, graph, resolution);
}

function explicitValueExports(file: ts.SourceFile, name: string): ts.Node[] {
  const exports: ts.Node[] = [];
  for (const statement of file.statements) {
    if (ts.isExportAssignment(statement)) {
      if (name === 'default' && !statement.isExportEquals) exports.push(statement);
      continue;
    }
    if (ts.isExportDeclaration(statement)) {
      if (!runtimeExport(statement) || !statement.exportClause) continue;
      if (ts.isNamedExports(statement.exportClause))
        exports.push(
          ...statement.exportClause.elements.filter(
            (item) => item.name.text === name && !item.isTypeOnly,
          ),
        );
      else if (statement.exportClause.name.text === name) exports.push(statement.exportClause);
      continue;
    }
    const modifiers = ts.canHaveModifiers(statement) ? ts.getModifiers(statement) : undefined;
    if (
      !modifiers?.some((modifier) => modifier.kind === ts.SyntaxKind.ExportKeyword) ||
      modifiers.some((modifier) => modifier.kind === ts.SyntaxKind.DeclareKeyword)
    )
      continue;
    if (ts.isVariableStatement(statement)) {
      for (const declaration of statement.declarationList.declarations) {
        if (ts.isIdentifier(declaration.name)) {
          if (declaration.name.text === name) exports.push(declaration);
        } else
          walk(declaration.name, (node) => {
            if (ts.isBindingElement(node) && ts.isIdentifier(node.name) && node.name.text === name)
              exports.push(node);
          });
      }
    } else if (
      ts.isFunctionDeclaration(statement) ||
      ts.isClassDeclaration(statement) ||
      ts.isEnumDeclaration(statement) ||
      ts.isModuleDeclaration(statement)
    ) {
      const exportedName = modifiers.some(
        (modifier) => modifier.kind === ts.SyntaxKind.DefaultKeyword,
      )
        ? 'default'
        : statement.name?.text;
      if (exportedName === name) exports.push(statement);
    }
  }
  return exports;
}

/** Static ESM values only: aliases, namespaces and exports; never function bodies or object tables. */
function moduleValueOrigins(
  specifier: string,
  from: string,
  name: string,
  graph: SourceGraph,
  resolution: ValueResolution,
): ModuleValueOrigin[] {
  const fileName = graph.resolveModule(specifier, from);
  const file = fileName ? graph.files.get(fileName) : undefined;
  if (!file) return [{ kind: 'external', specifier, name }];
  const query = file.fileName + '\0' + name;
  if (resolution.exports.has(query)) return [];
  resolution.exports.add(query);
  try {
    const explicit = explicitValueExports(file, name);
    // A pure explicit export still overrides every same-named star export.
    if (explicit.length > 0)
      return explicit.flatMap((declaration) =>
        declarationValueOrigins(declaration, graph, resolution),
      );
    // ESM export stars never forward a default export.
    if (name === 'default') return [];
    return file.statements.flatMap((statement) => {
      if (!ts.isExportDeclaration(statement) || !runtimeExport(statement) || statement.exportClause)
        return [];
      const next = constantString(statement.moduleSpecifier, graph.checker);
      return next === undefined
        ? []
        : moduleValueOrigins(next, file.fileName, name, graph, resolution);
    });
  } finally {
    resolution.exports.delete(query);
  }
}

function importedFunction(
  node: ts.Node,
  graph: SourceGraph,
  modules: readonly string[],
  names: readonly string[],
): boolean {
  return valueOrigins(node, graph, { nodes: new Set(), exports: new Set() }).some(
    (origin) =>
      origin.kind === 'external' &&
      modules.includes(origin.specifier) &&
      names.includes(origin.name),
  );
}

function moduleScope(node: ts.Node): boolean {
  for (let parent: ts.Node | undefined = node.parent; parent; parent = parent.parent)
    if (ts.isFunctionLike(parent) || ts.isClassLike(parent)) return false;
  return true;
}

function globalCollection(
  node: ts.Node,
  checker: ts.TypeChecker,
  visited = new Set<ts.Node>(),
): boolean {
  return ['Map', 'WeakMap', 'Set', 'WeakSet'].some((name) =>
    globalBuiltin(node, name, checker, new Set(visited)),
  );
}

/** Ignore formatting/comments while retaining every executable and type-bearing node. */
function syntaxShape(node: ts.Node): unknown {
  const children: unknown[] = [];
  ts.forEachChild(node, (child) => {
    children.push(syntaxShape(child));
  });
  const value = ts.isIdentifier(node) || ts.isLiteralExpression(node) ? node.text : undefined;
  const declarationKind = ts.isVariableDeclarationList(node)
    ? node.flags & (ts.NodeFlags.Const | ts.NodeFlags.Let)
    : undefined;
  const unaryOperator =
    ts.isPrefixUnaryExpression(node) || ts.isPostfixUnaryExpression(node)
      ? node.operator
      : undefined;
  return [node.kind, value, declarationKind, unaryOperator, children];
}

// This narrowly audited primitive is intentionally syntax-constrained. The map
// lives across renders, so ordinary function-local allocation alone cannot prove
// its lifetime. Derivation from Next's exact request object, private weak keys,
// publication before load, and rejection retention must all remain intact.
// A change to this mechanism owes new controls, not a filename exemption.
const requestMemoContract = syntaxShape(
  ts.createSourceFile(
    REQUEST_MEMO,
    `import 'server-only';
   import { headers } from 'next/headers';
   export function requestMemo<T>(
     load: (incoming: Awaited<ReturnType<typeof headers>>) => Promise<T>,
   ): () => Promise<T> {
     const requests = new WeakMap<Awaited<ReturnType<typeof headers>>, Promise<T>>();
     return async () => {
       const incoming = await headers();
       let pending = requests.get(incoming);
       if (!pending) {
         pending = Promise.resolve().then(() => load(incoming));
         requests.set(incoming, pending);
       }
       return pending;
     };
   }`,
    ts.ScriptTarget.ES2022,
    true,
  ),
);

function auditedRequestMemo(file: ts.SourceFile): boolean {
  return (
    file.fileName === REQUEST_MEMO &&
    JSON.stringify(syntaxShape(file)) === JSON.stringify(requestMemoContract)
  );
}

function inside(node: ts.Node, ancestor: ts.Node): boolean {
  for (let current: ts.Node | undefined = node; current; current = current.parent)
    if (current === ancestor) return true;
  return false;
}

function mutableBinding(declaration: ts.VariableDeclaration | ts.BindingElement): boolean {
  while (ts.isBindingElement(declaration)) {
    const owner = declaration.parent.parent;
    if (!ts.isVariableDeclaration(owner) && !ts.isBindingElement(owner)) return false;
    declaration = owner;
  }
  return (
    ts.isVariableDeclarationList(declaration.parent) &&
    !(declaration.parent.flags & ts.NodeFlags.Const)
  );
}

function staticMember(node: ts.Node): boolean {
  return (
    (ts.canHaveModifiers(node) &&
      ts.getModifiers(node)?.some((modifier) => modifier.kind === ts.SyntaxKind.StaticKeyword)) ??
    false
  );
}

/** Select only the captured binding's value, never its unrelated container siblings. */
function bindingInitializer(
  binding: ts.BindingElement,
  graph: SourceGraph,
  visited = new Set<ts.Node>(),
): ts.Node | undefined {
  if (binding.dotDotDotToken || visited.has(binding)) return undefined;
  visited.add(binding);
  const owner = binding.parent.parent;
  const source = ts.isVariableDeclaration(owner)
    ? owner.initializer
    : ts.isBindingElement(owner)
      ? bindingInitializer(owner, graph, new Set(visited))
      : undefined;
  if (!source) return binding.initializer;
  const key = ts.isArrayBindingPattern(binding.parent)
    ? String(binding.parent.elements.indexOf(binding))
    : binding.propertyName
      ? propertyName(binding.propertyName, graph.checker)
      : ts.isIdentifier(binding.name)
        ? binding.name.text
        : undefined;
  return key === undefined
    ? binding.initializer
    : (selectedInitializer(source, key, graph, visited) ?? binding.initializer);
}

function selectedInitializer(
  node: ts.Node,
  key: string,
  graph: SourceGraph,
  visited: Set<ts.Node>,
): ts.Node | undefined {
  node = localInitializer(node, graph, visited);
  if (ts.isObjectLiteralExpression(node)) {
    const property = [...node.properties]
      .reverse()
      .find(
        (member) =>
          !ts.isSpreadAssignment(member) && propertyName(member.name, graph.checker) === key,
      );
    if (property && ts.isPropertyAssignment(property)) return property.initializer;
    if (property && ts.isShorthandPropertyAssignment(property)) return property.name;
    if (property && ts.isMethodDeclaration(property)) return property;
  }
  if (ts.isArrayLiteralExpression(node) && /^(?:0|[1-9][0-9]*)$/.test(key)) {
    const index = Number(key);
    if (!node.elements.slice(0, index + 1).some(ts.isSpreadElement)) return node.elements[index];
  }
  return undefined;
}

/** Resolve declaration aliases and literal object/array selections only. */
function localInitializer(
  node: ts.Node,
  graph: SourceGraph,
  visited = new Set<ts.Node>(),
): ts.Node {
  node = unwrapped(node);
  if (visited.has(node)) return node;
  visited.add(node);
  const receiver = memberReceiver(node);
  const key = memberName(node, graph.checker);
  if (receiver && key !== undefined) {
    const selected = selectedInitializer(receiver, key, graph, new Set(visited));
    if (selected) return localInitializer(selected, graph, visited);
  }
  for (const declaration of declarations(node, graph.checker)) {
    const initializer = ts.isVariableDeclaration(declaration)
      ? declaration.initializer
      : ts.isBindingElement(declaration)
        ? bindingInitializer(declaration, graph, new Set(visited))
        : undefined;
    if (initializer) return localInitializer(initializer, graph, visited);
  }
  return node;
}

/** Local calls and returned closures only; no general control-flow or heap interpretation. */
function localFunctions(
  node: ts.Node,
  graph: SourceGraph,
  visited = new Set<ts.Node>(),
): ts.FunctionLikeDeclaration[] {
  node = localInitializer(node, graph);
  if (visited.has(node)) return [];
  visited.add(node);
  if (
    ts.isArrowFunction(node) ||
    ts.isFunctionExpression(node) ||
    ts.isFunctionDeclaration(node) ||
    ts.isMethodDeclaration(node)
  )
    return [node];
  const bindings = ts.isPropertyAccessExpression(node)
    ? (graph.checker.getSymbolAtLocation(node.name)?.declarations ?? [])
    : declarations(node, graph.checker);
  return bindings.flatMap((declaration) =>
    ts.isFunctionDeclaration(declaration) || ts.isMethodDeclaration(declaration)
      ? [declaration]
      : (ts.isVariableDeclaration(declaration) || ts.isPropertyAssignment(declaration)) &&
          declaration.initializer
        ? localFunctions(declaration.initializer, graph, visited)
        : [],
  );
}

function retainedState(
  node: ts.Node | undefined,
  graph: SourceGraph,
  visited = new Set<ts.Node>(),
): boolean {
  if (!node) return false;
  node = unwrapped(node);
  if (visited.has(node)) return false;
  visited.add(node);
  const next = (value: ts.Node | undefined) => retainedState(value, graph, new Set(visited));
  if (ts.isNewExpression(node))
    return (
      globalCollection(node.expression, graph.checker) ||
      globalBuiltin(node.expression, 'Promise', graph.checker)
    );
  if (ts.isIdentifier(node))
    return declarations(node, graph.checker).some(
      (declaration) =>
        (ts.isVariableDeclaration(declaration) && next(declaration.initializer)) ||
        (ts.isBindingElement(declaration) && next(bindingInitializer(declaration, graph))) ||
        (ts.isFunctionDeclaration(declaration) && next(declaration)),
    );
  if (ts.isObjectLiteralExpression(node))
    return node.properties.some((property) =>
      ts.isPropertyAssignment(property)
        ? next(property.initializer)
        : ts.isShorthandPropertyAssignment(property)
          ? next(property.name)
          : ts.isSpreadAssignment(property)
            ? next(property.expression)
            : ts.isMethodDeclaration(property) && next(property),
    );
  if (ts.isArrayLiteralExpression(node)) return node.elements.some(next);
  if (ts.isConditionalExpression(node)) return next(node.whenTrue) || next(node.whenFalse);
  if (ts.isBinaryExpression(node)) return next(node.left) || next(node.right);
  if (
    (ts.isArrowFunction(node) ||
      ts.isFunctionExpression(node) ||
      ts.isFunctionDeclaration(node) ||
      ts.isMethodDeclaration(node)) &&
    node.body
  ) {
    const closure = node;
    const body = node.body;
    let retained = false;
    walk(body, (reference) => {
      if (!ts.isIdentifier(reference)) return;
      for (const declaration of declarations(reference, graph.checker)) {
        if (
          (!ts.isVariableDeclaration(declaration) && !ts.isBindingElement(declaration)) ||
          inside(declaration, closure)
        )
          continue;
        const value = ts.isBindingElement(declaration)
          ? bindingInitializer(declaration, graph)
          : declaration.initializer;
        const initializer = value && localInitializer(value, graph);
        if (
          mutableBinding(declaration) ||
          (initializer &&
            (ts.isObjectLiteralExpression(initializer) ||
              ts.isArrayLiteralExpression(initializer))) ||
          next(initializer)
        )
          retained = true;
      }
    });
    return retained;
  }
  if (!ts.isCallExpression(node)) return false;
  if (importedFunction(node.expression, graph, ['react'], ['cache'])) return false;
  const factories = localFunctions(node.expression, graph);
  if (factories.some((factory) => auditedRequestMemo(factory.getSourceFile()))) return false;
  if (
    ['getSite', 'getCourses', 'getCourse', 'getLesson'].includes(
      memberName(node.expression, graph.checker) ?? '',
    ) ||
    globalBuiltin(node.expression, 'Promise.resolve', graph.checker) ||
    globalBuiltin(node.expression, 'Promise.all', graph.checker)
  )
    return true;
  return factories.some((factory) => {
    if (!factory.body) return false;
    if (!ts.isBlock(factory.body)) return next(factory.body);
    let retained = false;
    const returns = (child: ts.Node) => {
      if (ts.isFunctionLike(child) || ts.isClassLike(child)) return;
      if (ts.isReturnStatement(child) && next(child.expression)) retained = true;
      ts.forEachChild(child, returns);
    };
    returns(factory.body);
    return retained;
  });
}

/** Direct writes through aliases to module, static or global storage outlive requests. */
function sharedStorage(node: ts.Node, graph: SourceGraph, visited = new Set<ts.Node>()): boolean {
  node = unwrapped(node);
  if (visited.has(node)) return false;
  visited.add(node);
  if (globalObject(node, graph.checker)) return true;
  const receiver = memberReceiver(node);
  if (receiver) {
    if (sharedStorage(receiver, graph, new Set(visited))) return true;
    if (receiver.kind === ts.SyntaxKind.ThisKeyword) {
      for (let parent: ts.Node | undefined = node.parent; parent; parent = parent.parent) {
        if (staticMember(parent) || ts.isClassStaticBlockDeclaration(parent)) return true;
        if (ts.isClassLike(parent)) break;
      }
    }
  }
  return declarations(node, graph.checker).some((declaration) => {
    if (ts.isClassDeclaration(declaration) && moduleScope(declaration)) return true;
    if (ts.isPropertyDeclaration(declaration) && staticMember(declaration)) return true;
    if (ts.isBindingElement(declaration)) {
      // Named object/array bindings preserve the selected object's identity.
      // Rest bindings allocate a new container and are not direct aliases.
      let binding = declaration;
      while (!binding.dotDotDotToken) {
        const owner = binding.parent.parent;
        if (ts.isVariableDeclaration(owner))
          return (
            owner.initializer !== undefined &&
            sharedStorage(owner.initializer, graph, new Set(visited))
          );
        if (!ts.isBindingElement(owner)) break;
        binding = owner;
      }
      return false;
    }
    if (!ts.isVariableDeclaration(declaration)) return false;
    return (
      moduleScope(declaration) ||
      (declaration.initializer !== undefined &&
        sharedStorage(declaration.initializer, graph, new Set(visited)))
    );
  });
}

/** P6 G40 requires document anchors, so router-backed navigation is excluded by import. */
export function navigationFindings(graph: SourceGraph, subjects: readonly string[]): Finding[] {
  const findings: Finding[] = [];
  for (const name of subjects) {
    const file = graph.files.get(name);
    if (!file) continue;
    walk(file, (node) => {
      let specifier: string | undefined;
      if (ts.isImportDeclaration(node) && runtimeImport(node))
        specifier = constantString(node.moduleSpecifier, graph.checker);
      else if (ts.isExportDeclaration(node) && runtimeExport(node))
        specifier = constantString(node.moduleSpecifier, graph.checker);
      else if (
        ts.isImportEqualsDeclaration(node) &&
        !node.isTypeOnly &&
        ts.isExternalModuleReference(node.moduleReference)
      )
        specifier = constantString(node.moduleReference.expression, graph.checker);
      else if (
        ts.isCallExpression(node) &&
        (node.expression.kind === ts.SyntaxKind.ImportKeyword ||
          (ts.isIdentifier(node.expression) && node.expression.text === 'require'))
      )
        specifier = constantString(node.arguments[0], graph.checker);
      const routerOrigin = valueOrigins(node, graph, {
        nodes: new Set(),
        exports: new Set(),
      }).some(
        (origin) =>
          origin.kind === 'external' &&
          (['next/link', 'next/router'].includes(origin.specifier) ||
            (origin.specifier === 'next/navigation' && origin.name === 'useRouter')),
      );
      // Namespace/dynamic next/navigation edges could obtain useRouter without a
      // named binding. Permit only the named server control-flow imports below.
      const unsafeNavigationEdge =
        specifier === 'next/navigation' &&
        !(
          ts.isImportDeclaration(node) &&
          node.importClause?.namedBindings &&
          ts.isNamedImports(node.importClause.namedBindings) &&
          !node.importClause.name &&
          node.importClause.namedBindings.elements.every(
            (binding) =>
              binding.isTypeOnly ||
              ['notFound', 'redirect', 'permanentRedirect'].includes(
                (binding.propertyName ?? binding.name).text,
              ),
          )
        ) &&
        !(
          ts.isExportDeclaration(node) &&
          node.exportClause &&
          ts.isNamedExports(node.exportClause) &&
          node.exportClause.elements.every(
            (binding) =>
              binding.isTypeOnly ||
              ['notFound', 'redirect', 'permanentRedirect'].includes(
                (binding.propertyName ?? binding.name).text,
              ),
          )
        );
      if (
        (specifier !== undefined && ['next/link', 'next/router'].includes(specifier)) ||
        unsafeNavigationEdge ||
        routerOrigin
      )
        findings.push(
          finding(
            node,
            'Fix: use ordinary document anchors; public navigation must not prefetch or retain Router Cache.',
          ),
        );
    });
  }
  return findings;
}

export function cacheFindings(graph: SourceGraph, subjects: readonly string[]): Finding[] {
  const findings: Finding[] = [];
  for (const name of subjects) {
    const file = graph.files.get(name);
    if (!file) continue;
    if (name === REQUEST_MEMO && !auditedRequestMemo(file))
      findings.push(
        finding(
          file,
          'Fix: preserve the audited exact-header, private WeakMap request memo mechanism.',
        ),
      );
    walk(file, (node) => {
      if (
        (ts.isVariableDeclaration(node) &&
          moduleScope(node) &&
          (mutableBinding(node) || retainedState(node.initializer, graph))) ||
        (ts.isPropertyDeclaration(node) &&
          staticMember(node) &&
          retainedState(node.initializer, graph))
      )
        findings.push(
          finding(
            node,
            'Fix: keep mutable public state and retained factory results inside the request.',
          ),
        );
      if (
        (ts.isBinaryExpression(node) &&
          node.operatorToken.kind >= ts.SyntaxKind.FirstAssignment &&
          node.operatorToken.kind <= ts.SyntaxKind.LastAssignment &&
          sharedStorage(node.left, graph)) ||
        ((ts.isPostfixUnaryExpression(node) || ts.isPrefixUnaryExpression(node)) &&
          [ts.SyntaxKind.PlusPlusToken, ts.SyntaxKind.MinusMinusToken].includes(node.operator) &&
          sharedStorage(node.operand, graph)) ||
        (ts.isDeleteExpression(node) && sharedStorage(node.expression, graph)) ||
        (ts.isCallExpression(node) &&
          ['set', 'add', 'delete', 'clear', 'push', 'pop', 'shift', 'unshift', 'splice'].includes(
            memberName(node.expression, graph.checker) ?? '',
          ) &&
          memberReceiver(node.expression) !== undefined &&
          sharedStorage(memberReceiver(node.expression)!, graph))
      )
        findings.push(
          finding(
            node,
            'Fix: do not write public request state to module, class-static or global storage.',
          ),
        );
      if (
        (ts.isVariableDeclaration(node) &&
          ts.isIdentifier(node.name) &&
          node.name.text === 'generateStaticParams') ||
        (ts.isFunctionDeclaration(node) && node.name?.text === 'generateStaticParams') ||
        (ts.isExportSpecifier(node) &&
          !node.isTypeOnly &&
          ts.isNamedExports(node.parent) &&
          ts.isExportDeclaration(node.parent.parent) &&
          !node.parent.parent.isTypeOnly &&
          node.name.text === 'generateStaticParams')
      )
        findings.push(
          finding(node, 'Fix: remove generateStaticParams from the dynamic public graph.'),
        );
      const assignment =
        ts.isBinaryExpression(node) && node.operatorToken.kind === ts.SyntaxKind.EqualsToken;
      if (ts.isPropertyAssignment(node) || ts.isVariableDeclaration(node) || assignment) {
        const key = ts.isPropertyAssignment(node)
          ? propertyName(node.name, graph.checker)
          : ts.isBinaryExpression(node)
            ? memberName(node.left, graph.checker)
            : ts.isIdentifier(node.name)
              ? node.name.text
              : undefined;
        const initializer = ts.isBinaryExpression(node) ? node.right : node.initializer;
        const value = constantString(initializer, graph.checker);
        if (
          (key === 'cache' && value === 'force-cache') ||
          (key === 'dynamic' && value === 'force-static') ||
          (key === 'fetchCache' &&
            ['force-cache', 'only-cache', 'default-cache'].includes(value ?? ''))
        )
          findings.push(
            finding(node, 'Fix: use force-dynamic and no-store throughout the public graph.'),
          );
        if (
          key === 'revalidate' &&
          initializer &&
          !(ts.isNumericLiteral(initializer) && Number(initializer.text) === 0)
        )
          findings.push(
            finding(
              node,
              'Fix: public revalidate must be literal zero; shared revalidation is forbidden.',
            ),
          );
      }
      if (
        ts.isCallExpression(node) &&
        importedFunction(node.expression, graph, ['next/cache'], ['unstable_cache'])
      )
        findings.push(
          finding(
            node,
            'Fix: remove unstable_cache; public data reuse must stay inside the incoming request.',
          ),
        );
      if (
        ts.isNewExpression(node) &&
        globalCollection(node.expression, graph.checker) &&
        moduleScope(node)
      )
        findings.push(
          finding(
            node,
            'Fix: allocate public data collections inside the request, never at module scope.',
          ),
        );
      if (
        ts.isVariableDeclaration(node) &&
        moduleScope(node) &&
        /(?:bootstrap|site|data|route|response).*(?:cache|cached|promise)|(?:cache|cached|promise).*(?:bootstrap|site|data|route|response)/i.test(
          node.name.getText(file),
        ) &&
        !(
          node.initializer &&
          ts.isCallExpression(node.initializer) &&
          importedFunction(node.initializer.expression, graph, ['react'], ['cache'])
        )
      )
        findings.push(finding(node, 'Fix: remove the shared public bootstrap/data/route cache.'));
      if (
        ts.isCallExpression(node) &&
        moduleScope(node) &&
        ['getSite', 'getCourses', 'getCourse', 'getLesson'].includes(
          memberName(node.expression, graph.checker) ?? '',
        )
      )
        findings.push(
          finding(
            node,
            'Fix: start public SDK reads inside the incoming request, never retain a module-scope response promise.',
          ),
        );
    });
  }
  return findings;
}

function requestUrl(node: ts.Node, checker: ts.TypeChecker, visited = new Set<ts.Node>()): boolean {
  node = unwrapped(node);
  if (visited.has(node)) return false;
  visited.add(node);
  if (memberName(node, checker) === 'nextUrl') return true;
  if (
    ts.isNewExpression(node) &&
    ts.isIdentifier(node.expression) &&
    node.expression.text === 'URL'
  ) {
    const input = node.arguments?.[0];
    if (input && memberName(input, checker) === 'url') return true;
    return input !== undefined && requestUrl(input, checker, visited);
  }
  return declarations(node, checker).some((declaration) => {
    if (ts.isBindingElement(declaration))
      return objectBinding(declaration, checker)?.name === 'nextUrl';
    return (
      ts.isVariableDeclaration(declaration) &&
      declaration.initializer !== undefined &&
      requestUrl(declaration.initializer, checker, visited)
    );
  });
}

function globalBuiltin(
  node: ts.Node,
  name: string,
  checker: ts.TypeChecker,
  visited = new Set<ts.Node>(),
  lookup = declarations,
): boolean {
  node = unwrapped(node);
  if (visited.has(node)) return false;
  visited.add(node);
  const receiver = memberReceiver(node);
  const dot = name.lastIndexOf('.');
  if (receiver && memberName(node, checker) === name.slice(dot + 1)) {
    if (
      dot < 0
        ? globalObject(receiver, checker, new Set(), lookup)
        : globalBuiltin(receiver, name.slice(0, dot), checker, new Set(visited), lookup)
    )
      return true;
  }
  if (ts.isIdentifier(node) && node.text === name && lookup(node, checker).length === 0)
    return true;
  return lookup(node, checker).some((declaration) => {
    if (ts.isVariableDeclaration(declaration) && declaration.initializer)
      return globalBuiltin(declaration.initializer, name, checker, new Set(visited), lookup);
    if (ts.isBindingElement(declaration)) {
      const binding = objectBinding(declaration, checker);
      return (
        binding?.name === name.slice(dot + 1) &&
        (dot < 0
          ? globalObject(binding.receiver, checker, new Set(), lookup)
          : globalBuiltin(binding.receiver, name.slice(0, dot), checker, new Set(visited), lookup))
      );
    }
    return false;
  });
}

type HeaderOrigin = 'headers' | 'iterator' | 'record' | undefined;

function headerOrigin(
  node: ts.Node | undefined,
  graph: SourceGraph,
  visited = new Set<ts.Node>(),
): HeaderOrigin {
  if (!node) return undefined;
  node = unwrapped(node);
  if (visited.has(node)) return undefined;
  visited.add(node);
  const { checker } = graph;
  if (memberName(node, checker) === 'headers') return 'headers';
  if (
    ts.isCallExpression(node) &&
    (importedFunction(node.expression, graph, ['next/headers'], ['headers']) ||
      (ts.isIdentifier(node.expression) && node.expression.text === 'headers'))
  )
    return 'headers';
  if (ts.isIdentifier(node) && node.text === 'headers' && declarations(node, checker).length === 0)
    return 'headers';
  if (
    ts.isCallExpression(node) &&
    memberName(node.expression, checker) === 'entries' &&
    headerOrigin(memberReceiver(node.expression), graph, new Set(visited)) === 'headers'
  )
    return 'iterator';
  if (
    ts.isNewExpression(node) &&
    globalBuiltin(node.expression, 'Headers', checker) &&
    headerOrigin(node.arguments?.[0], graph, new Set(visited))
  )
    return 'headers';
  if (ts.isCallExpression(node) && globalBuiltin(node.expression, 'Object.fromEntries', checker)) {
    const origin = headerOrigin(node.arguments[0], graph, new Set(visited));
    if (origin === 'headers' || origin === 'iterator') return 'record';
  }
  // A Headers instance has no enumerable string host property. Only converted
  // records propagate through object spread; plain {...request.headers} stays inert.
  if (
    ts.isObjectLiteralExpression(node) &&
    node.properties.some(
      (property) =>
        ts.isSpreadAssignment(property) &&
        headerOrigin(property.expression, graph, new Set(visited)) === 'record',
    )
  )
    return 'record';
  for (const declaration of declarations(node, checker)) {
    if (ts.isBindingElement(declaration) && ts.isObjectBindingPattern(declaration.parent)) {
      const container = declaration.parent.parent;
      if (
        declaration.dotDotDotToken &&
        ts.isVariableDeclaration(container) &&
        headerOrigin(container.initializer, graph, new Set(visited)) === 'record'
      )
        return 'record';
      const property =
        declaration.propertyName ??
        (ts.isIdentifier(declaration.name) ? declaration.name : undefined);
      if (property !== undefined && propertyName(property, checker) === 'headers') return 'headers';
    }
    if (ts.isVariableDeclaration(declaration) && declaration.initializer) {
      const origin = headerOrigin(declaration.initializer, graph, new Set(visited));
      if (origin) return origin;
    }
  }
  return undefined;
}

function headerCollection(node: ts.Node | undefined, graph: SourceGraph): boolean {
  const origin = headerOrigin(node, graph);
  return origin === 'headers' || origin === 'record';
}

export function rawAuthorityFindings(graph: SourceGraph, subjects: readonly string[]): Finding[] {
  const findings: Finding[] = [];
  for (const name of subjects) {
    if (name === INGRESS) continue; // Native socket/Host capture is the accepted source of provenance.
    const file = graph.files.get(name);
    if (!file) continue;
    walk(file, (node) => {
      const member = memberName(node, graph.checker);
      const receiver = memberReceiver(node);
      if (
        member === 'remoteAddress' ||
        member === 'rawHeaders' ||
        member === 'ip' ||
        (['hostname', 'host'].includes(member ?? '') &&
          requestUrl(memberReceiver(node) ?? node, graph.checker)) ||
        (member &&
          RAW_AUTHORITY_HEADERS.has(member.toLowerCase()) &&
          receiver &&
          headerCollection(receiver, graph))
      )
        findings.push(
          finding(node, 'Fix: derive visitor host/peer only from verified ingress provenance.'),
        );
      if (ts.isBindingElement(node)) {
        const binding = objectBinding(node, graph.checker);
        if (
          binding &&
          ((RAW_AUTHORITY_HEADERS.has(binding.name.toLowerCase()) &&
            headerCollection(binding.receiver, graph)) ||
            (['hostname', 'host'].includes(binding.name) &&
              requestUrl(binding.receiver, graph.checker)))
        )
          findings.push(
            finding(
              node,
              'Fix: do not bind unsigned host/peer authority; use verified ingress provenance.',
            ),
          );
      }
      if (
        ts.isCallExpression(node) &&
        ['get', 'getAll'].includes(memberName(node.expression, graph.checker) ?? '') &&
        headerCollection(memberReceiver(node.expression), graph)
      ) {
        const header = constantString(node.arguments[0], graph.checker)?.toLowerCase();
        if (header && RAW_AUTHORITY_HEADERS.has(header))
          findings.push(
            finding(node, 'Fix: derive visitor host/peer only from verified ingress provenance.'),
          );
      }
      if (ts.isElementAccessExpression(node) && headerCollection(node.expression, graph)) {
        const header = constantString(node.argumentExpression, graph.checker)?.toLowerCase();
        if (header && RAW_AUTHORITY_HEADERS.has(header))
          findings.push(
            finding(node, 'Fix: do not read unsigned authority headers in public page helpers.'),
          );
      }
    });
  }
  return findings;
}
