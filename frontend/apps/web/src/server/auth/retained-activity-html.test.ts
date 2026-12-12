import { runInNewContext } from 'node:vm';

import { describe, expect, it, vi } from 'vitest';

import { prepareDataRequestCatalogues } from './data-request-copy';
import { activityDocument, retainedDeadline } from './retained-activity-html';
import en from '../../i18n/messages/en/data.json';
import tr from '../../i18n/messages/tr/data.json';

const ui = prepareDataRequestCatalogues({ en, tr })('en');
const proof = 'p'.repeat(43);

function clock(skew = 0) {
  const deadline = retainedDeadline(ui, 'consents', proof, 500_000, 240_000);
  const document = new DOMParser().parseFromString(deadline.reminder + deadline.panel, 'text/html');
  const listeners = new Map<string, () => void>();
  const replace = vi.fn();
  const timer = vi.fn();
  let elapsed = 0;
  let now = 260_000 + skew;
  runInNewContext(deadline.source, {
    document,
    innerHeight: 720,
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
    resume(ms: number) {
      now += ms;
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
    const jump = warning.nextElementSibling!;
    expect(jump.textContent).toBe(en.activity.jump);
    expect(jump.getAttribute('href')).toBe('#entry-continue');
    expect(page.document.getElementById('entry-continue')?.textContent).toBe(
      en.activity.continue_consents,
    );
    expect(page.replace).not.toHaveBeenCalled();
    page.tick(120_000, -500_000);
    expect(page.document.documentElement.style.visibility).toBe('hidden');
    expect(page.replace).toHaveBeenCalledExactlyOnceWith('/account/activity');
  });
  it('reveals a focused control when the new reminder would cover it', () => {
    const page = clock();
    const box = page.document.createElement('input');
    box.type = 'checkbox';
    page.document.body.append(box);
    Object.defineProperty(page.document, 'activeElement', { value: box });
    vi.spyOn(box, 'getBoundingClientRect').mockReturnValue(new DOMRect(20, 10, 24, 24));
    vi.spyOn(
      page.document.querySelector('.entry-reminder')!,
      'getBoundingClientRect',
    ).mockReturnValue(new DOMRect(0, 0, 320, 68));
    box.scrollIntoView = vi.fn();
    page.tick(120_000);
    expect(box.scrollIntoView).toHaveBeenCalledExactlyOnceWith({ block: 'center' });
    expect(page.document.activeElement).toBe(box);
  });
  it.each([300_000, -300_000])(
    'measures elapsed wall time across suspension with %i ms initial skew',
    (skew) => {
      const page = clock(skew);
      expect(page.replace).not.toHaveBeenCalled();
      expect(page.timer).toHaveBeenLastCalledWith(expect.any(Function), 120_000);
      page.resume(121_000);
      expect(page.document.getElementById('entry-warning')?.textContent).toBe(en.activity.warning);
      expect(page.replace).not.toHaveBeenCalled();
      page.resume(119_000);
      expect(page.document.documentElement.style.visibility).toBe('hidden');
      expect(page.replace).toHaveBeenCalledExactlyOnceWith('/account/activity');
    },
  );
});

it.each(['en', 'tr'] as const)(
  'starts public preparation with a localized skip target in %s',
  (locale) => {
    const copy = prepareDataRequestCatalogues({ en, tr })(locale);
    const page = new DOMParser().parseFromString(activityDocument(copy), 'text/html');
    expect(page.body.textContent).not.toMatch(
      /cancel (it here|the request on this page)|described below|buradan iptal|bu sayfadan iptal|aşağıda açıklanmıştır/i,
    );
    for (const key of ['erasure.timing', 'closure.warning_cancel', 'closure.warning_data'] as const)
      expect(page.body.textContent).toContain(copy.phrase(key));
    const skip = page.body.firstElementChild!;
    expect(skip.getAttribute('href')).toBe('#main');
    expect(skip.textContent).toBe(copy.phrase('common.skip'));
    expect(page.querySelector('main#main')?.getAttribute('tabindex')).toBe('-1');
  },
);
