'use client';

import { emergencyLabels } from '@/i18n/emergency';
import { selectUiLocale } from '@/i18n/locale';

import { useErrorLabels } from './error-labels';

type ErrorProps = { readonly error: Error & { digest?: string }; readonly reset: () => void };

function emergencyLocale() {
  // No browser locale, query or provider response becomes a tenant authority.
  return selectUiLocale(typeof document === 'undefined' ? 'en' : document.documentElement.lang);
}

function Recovery({
  retry,
  account = false,
}: {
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

export function PublicError({ reset }: ErrorProps) {
  return <Recovery retry={reset} />;
}

/** A protected retry needs a freshly admitted native document and a new snapshot. */
export function AccountError() {
  return <Recovery account retry={() => window.location.reload()} />;
}

export function GlobalError() {
  const locale = emergencyLocale();
  return (
    <html lang={locale} dir="ltr">
      <body>
        <title>{emergencyLabels[locale].title}</title>
        <meta name="robots" content="noindex,nofollow" />
        <main id="main-content" tabIndex={-1}>
          <AccountError />
        </main>
      </body>
    </html>
  );
}
