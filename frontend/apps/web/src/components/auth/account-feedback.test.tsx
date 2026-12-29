import { render, screen } from '@testing-library/react';
import type { ReactNode } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, describe, expect, it, vi } from 'vitest';

import PortalError from '@/app/(portal)/error';
import PortalLayout from '@/app/(portal)/layout';
import PortalLoading from '@/app/(portal)/loading';
import PublicError from '@/app/(public)/error';
import StudioError from '@/app/(studio)/error';
import StudioLayout from '@/app/(studio)/layout';
import StudioLoading from '@/app/(studio)/loading';
import GlobalError from '@/app/global-error';
import { emergencyLabels } from '@/i18n/emergency';
import enAdmin from '@/i18n/messages/en/admin.json';
import enPublic from '@/i18n/messages/en/public.json';
import trAdmin from '@/i18n/messages/tr/admin.json';
import trPublic from '@/i18n/messages/tr/public.json';

import { AccountFeedback } from './account-feedback';

afterEach(() => document.documentElement.removeAttribute('lang'));

describe('route feedback', () => {
  it.each([
    ['en', enAdmin, StudioLayout, StudioLoading, StudioError],
    ['tr', trAdmin, PortalLayout, PortalLoading, PortalError],
  ] as const)(
    'provides one main and bounded %s feedback only with a prepared page',
    (locale, messages, Layout, Loading, ErrorView) => {
      const view = (children: ReactNode, defaultLocale?: string) => (
        <AccountFeedback locale={locale} defaultLocale={defaultLocale}>
          <Layout>{children}</Layout>
        </AccountFeedback>
      );
      const { rerender } = render(view(<Loading />));
      expect(screen.queryByRole('status')).toBeNull();
      rerender(view(<Loading />, 'en'));
      expect(screen.getAllByRole('main')).toHaveLength(1);
      expect(screen.getByRole('main')).toHaveAttribute('id', 'main-content');
      expect(screen.getByRole('status')).toHaveAttribute('lang', locale);
      expect(screen.getByRole('heading')).toHaveTextContent(messages.loading.title);
      rerender(view(<ErrorView />, 'en'));
      expect(screen.getByRole('alert')).toHaveTextContent(messages.failure.title);
      expect(screen.getByRole('button', { name: messages.failure.retry })).toBeEnabled();
      expect(screen.getByRole('link')).toHaveAttribute('href', '/en/courses');
      expect(document.body.textContent).not.toContain('lockey_');
    },
  );

  it.each([
    ['en', enPublic],
    ['tr', trPublic],
  ] as const)(
    'keeps only the verified %s recovery labels when a provider is missing',
    (locale, messages) => {
      document.documentElement.lang = locale;
      const { title, retry } = messages.page.error;
      expect(emergencyLabels[locale]).toEqual({ title, retry });
      const reset = vi.fn();
      const { container } = render(
        <PublicError error={new Error('private-canary')} reset={reset} />,
      );
      expect(container.textContent).not.toContain('private-canary');
      expect(screen.getByRole('heading')).toHaveTextContent(title);
      screen.getByRole('button', { name: retry }).click();
      expect(reset).toHaveBeenCalledOnce();
      const html = new DOMParser().parseFromString(
        renderToStaticMarkup(<GlobalError />),
        'text/html',
      );
      expect(html.documentElement.lang).toBe(locale);
      expect(html.title).toBe(title);
      expect(html.querySelector('main button')?.textContent).toBe(retry);
      expect(html.querySelector('meta[name="robots"]')?.getAttribute('content')).toBe(
        'noindex,nofollow',
      );
    },
  );
});
