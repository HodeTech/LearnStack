'use client';

import { useErrorLabels } from '@/components/public/error-labels';

export default function AccountLoading() {
  const labels = useErrorLabels();
  if (!labels?.loading) return null;
  return (
    <section
      className="auth-shell"
      lang={labels.locale}
      dir={labels.direction}
      role="status"
      aria-atomic="true"
    >
      <h1>{labels.loading}</h1>
      <div className="account-skeleton" aria-hidden="true" />
    </section>
  );
}
