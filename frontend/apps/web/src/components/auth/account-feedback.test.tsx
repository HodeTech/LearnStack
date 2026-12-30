import { render, screen } from '@testing-library/react';
import type { ReactNode } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, describe, expect, it, vi } from 'vitest';

import PortalError from '@/app/(portal)/error';
import PortalLayout from '@/app/(portal)/layout';
import PublicError from '@/app/(public)/error';
import StudioError from '@/app/(studio)/error';
import StudioLayout from '@/app/(studio)/layout';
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
    ['en', enAdmin, StudioLayout, StudioError],
    ['tr', trAdmin, PortalLayout, PortalError],
  ] as const)(
    'provides one main and bounded %s feedback only with a prepared page',
    (locale, messages, Layout, ErrorView) => {
      const view = (children: ReactNode, defaultLocale?: string) => (
        <AccountFeedback locale={locale} defaultLocale={defaultLocale}>
          <Layout>{children}</Layout>
        </AccountFeedback>
      );
      const { rerender } = render(view(<ErrorView />));
      expect(screen.queryByRole('link')).toBeNull();
      rerender(view(<ErrorView />, 'en'));
      expect(screen.getAllByRole('main')).toHaveLength(1);
      expect(screen.getByRole('main')).toHaveAttribute('id', 'main-content');
      const shell = screen.getByRole('alert').closest('section');
      expect(shell).toHaveClass('auth-shell');
      expect(shell).toHaveAttribute('lang', locale);
      expect(screen.getByRole('alert')).toHaveTextContent(messages.failure.title);
      expect(screen.getByRole('button', { name: messages.failure.retry })).toBeEnabled();
      expect(screen.getByRole('link')).toHaveAttribute('href', '/en/courses');
      expect(document.body.textContent).not.toContain('lockey_');
    },
  );

  it('shows only a bounded reference that matches the diagnostic record', () => {
    const log = vi.spyOn(console, 'warn').mockImplementation(() => undefined);
    const error = Object.assign(new Error('private-canary'), { digest: '1234567890' });
    const { rerender, container } = render(<StudioError error={error} />);
    expect(screen.getByRole('status')).toHaveTextContent('web-1234567890');
    expect(log).toHaveBeenCalledWith('LearnStack page recovery', 'web-1234567890');
    const unsafe = Object.assign(new Error('private-canary'), { digest: 'unsafe-canary' });
    rerender(<StudioError error={unsafe} />);
    expect(screen.getByRole('status')).toHaveTextContent(/browser-[a-f\d-]{36}/);
    expect(container.textContent).toContain(log.mock.calls.at(-1)?.[1]);
    const getter = vi.fn(() => '1234567890');
    const accessor = Object.defineProperty(new Error(), 'digest', { get: getter });
    rerender(<StudioError error={accessor} />);
    expect(getter).not.toHaveBeenCalled();
    expect(screen.getByRole('status')).toHaveTextContent(/browser-[a-f\d-]{36}/);
    expect(container.textContent).not.toContain('canary');
    expect(JSON.stringify(log.mock.calls)).not.toContain('canary');
    log.mockRestore();
  });

  it.each([
    ['en', enPublic],
    ['tr', trPublic],
  ] as const)(
    'keeps only the verified %s recovery labels when a provider is missing',
    (locale, messages) => {
      document.documentElement.lang = locale;
      const { title, retry, reference } = messages.page.error;
      expect(emergencyLabels[locale]).toEqual({ title, retry, reference });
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
