import 'server-only';

import type { ReactNode } from 'react';

import { ErrorLabelsProvider } from '@/components/public/error-labels';
import { createAdministrationTranslator } from '@/i18n/administration-catalogues';
import { createAuthTranslator } from '@/i18n/auth-catalogues';

/** The root has already checked resource admission and snapshot liveness. */
export function AccountFeedback({
  locale,
  defaultLocale,
  children,
}: {
  readonly locale: string;
  readonly defaultLocale?: string;
  readonly children: ReactNode;
}) {
  if (!defaultLocale) return children;
  const { admin, direction } = createAdministrationTranslator(locale);
  const { copy } = createAuthTranslator(locale);
  return (
    <ErrorLabelsProvider
      labels={{
        locale,
        direction,
        loading: admin('loading.title'),
        title: admin('failure.title'),
        description: admin('failure.unavailable'),
        retry: admin('failure.retry'),
        recovery: copy('shell.catalog'),
        recoveryPath: '/' + defaultLocale + '/courses',
      }}
    >
      {children}
    </ErrorLabelsProvider>
  );
}
