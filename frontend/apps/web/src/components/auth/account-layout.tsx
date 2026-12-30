import type { ReactNode } from 'react';

export default function AccountLayout({ children }: { readonly children: ReactNode }) {
  return (
    <main id="main-content" tabIndex={-1} className="min-h-screen">
      {children}
    </main>
  );
}
