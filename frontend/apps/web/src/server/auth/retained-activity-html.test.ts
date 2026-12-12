import { runInNewContext } from 'node:vm';

import { describe, expect, it, vi } from 'vitest';

import { prepareDataRequestCatalogues } from './data-request-copy';
import { retainedDeadline } from './retained-activity-html';
import en from '../../i18n/messages/en/data.json';
import tr from '../../i18n/messages/tr/data.json';

const ui = prepareDataRequestCatalogues({ en, tr })('en');
const proof = 'p'.repeat(43);

function clock() {
  const deadline = retainedDeadline(ui, 'consents', proof, 500_000, 240_000);
  const document = new DOMParser().parseFromString(deadline.panel, 'text/html');
  const listeners = new Map<string, () => void>();
  const replace = vi.fn();
  const timer = vi.fn();
  let elapsed = 0;
  let now = 260_000;
  runInNewContext(deadline.source, {
    document,
    Date: { now: () => now },
    performance: { now: () => elapsed },
    setTimeout: timer,
    clearTimeout: vi.fn(),
    addEventListener: (name: string, callback: () => void) => listeners.set(name, callback),
    location: { replace },
  });
  return {
    document,
    replace,
    timer,
    tick(ms: number, wall = ms) {
      elapsed += ms;
      now += wall;
      timer.mock.calls.at(-1)![0]();
    },
    resume(at: number) {
      now = at;
      document.dispatchEvent(new Event('visibilitychange'));
    },
  };
}

describe('retained entry deadline', () => {
  it('announces two minutes without moving focus, then veils the page and opens only public instructions', () => {
    const page = clock();
    const warning = page.document.getElementById('entry-warning')!;
    expect(warning.textContent).toBe('');
    expect(page.timer).toHaveBeenLastCalledWith(expect.any(Function), 120_000);
    page.tick(120_000);
    expect(warning.textContent).toBe(en.activity.warning);
    expect(page.document.activeElement).toBe(page.document.body);
    expect(page.replace).not.toHaveBeenCalled();
    page.tick(120_000, -500_000);
    expect(page.document.documentElement.style.visibility).toBe('hidden');
    expect(page.replace).toHaveBeenCalledExactlyOnceWith('/account/activity');
  });
  it('checks the absolute deadline after suspension before the next timer fires', () => {
    const page = clock();
    page.resume(500_000);
    expect(page.document.documentElement.style.visibility).toBe('hidden');
    expect(page.replace).toHaveBeenCalledExactlyOnceWith('/account/activity');
  });
});
