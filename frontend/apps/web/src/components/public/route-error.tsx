'use client';

import { useEffect, useState } from 'react';

import { emergencyLabels } from '@/i18n/emergency';
import { selectUiLocale } from '@/i18n/locale';

import { useErrorLabels } from './error-labels';

type ErrorProps = { readonly error: Error & { digest?: string }; readonly reset: () => void };

function emergencyLocale() {
  // No browser locale, query or provider response becomes a tenant authority.
  return selectUiLocale(typeof document === 'undefined' ? 'en' : document.documentElement.lang);
}

// Next assigns a decimal digest to server rendering failures. A browser-only
// failure has no server request of its own. Emit a matching, detail-free
// reference in the browser log rather than displaying the exception.
function SupportReference({
  error,
  locale,
}: {
  readonly error: ErrorProps['error'];
  readonly locale: string;
}) {
  const [reference, setReference] = useState<string>();
  useEffect(() => {
    try {
      const digest: unknown = Object.getOwnPropertyDescriptor(error, 'digest')?.value;
      const id =
        typeof digest === 'string' && /^\d{1,10}$/.test(digest)
          ? 'web-' + digest
          : 'browser-' + crypto.randomUUID();
      console.warn('LearnStack page recovery', id);
      setReference(id);
    } catch {
      // A disabled diagnostics API must never take down the fallback.
      setReference(undefined);
    }
  }, [error]);
  return reference ? (
    <p role="status">
      {emergencyLabels[selectUiLocale(locale)].reference} <bdi dir="ltr">{reference}</bdi>
    </p>
  ) : null;
}

function Recovery({
  error,
  retry,
  account = false,
}: {
  readonly error?: ErrorProps['error'];
  readonly retry: () => void;
  readonly account?: boolean;
}) {
  const labels = useErrorLabels();
  const locale = labels?.locale ?? emergencyLocale();
  const copy = labels ?? emergencyLabels[selectUiLocale(locale)];
  return (
    <section
      className={account && labels ? 'auth-shell' : 'public-state'}
      lang={locale}
      dir={labels?.direction ?? 'ltr'}
    >
      <div role="alert">
        <h1>{copy.title}</h1>
      </div>
      {labels && <p>{labels.description}</p>}
      {error && <SupportReference error={error} locale={locale} />}
      <p>
        <button type="button" onClick={retry}>
          {copy.retry}
        </button>
      </p>
      {labels && (
        <p>
          <a href={labels.recoveryPath}>{labels.recovery}</a>
        </p>
      )}
    </section>
  );
}

export function PublicError({ error, reset }: ErrorProps) {
  return <Recovery error={error} retry={reset} />;
}

/** A protected retry needs a freshly admitted native document and a new snapshot. */
export function AccountError({ error }: Partial<ErrorProps>) {
  return <Recovery account error={error} retry={() => window.location.reload()} />;
}

export function GlobalError({ error }: Partial<ErrorProps>) {
  const locale = emergencyLocale();
  return (
    <html lang={locale} dir="ltr">
      <body>
        <title>{emergencyLabels[locale].title}</title>
        <meta name="robots" content="noindex,nofollow" />
        <main id="main-content" tabIndex={-1}>
          <AccountError error={error} />
        </main>
      </body>
    </html>
  );
}
