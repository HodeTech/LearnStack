// Controlled API examples in the owned native HTTPS browser. Real provider and data operations have separate proof.
import assert from 'node:assert/strict';

import { bffProofCopy, withoutNavigationPrompt, withProofWaiters } from './bff-proof-support.mjs';

const revoked = '019a154b-0000-7000-8000-000000000081';
const receipt = '019a154b-0000-7000-8000-000000000082';
const active = '019a154b-0000-7000-8000-000000000012';
const lookup = '/studio/data-requests/erasure';
const submit = '/api/studio/data-request-erasure';
const activity = '/account/activity';
const resume = 'form[action="/api/auth/entry/continue"]';

async function open(page, url) {
  const response = await page.goto(url);
  assert.equal(response.status(), 200);
  assert.equal(await response.headerValue('cache-control'), 'no-store');
  assert.equal(await page.getByRole('heading', { level: 1 }).count(), 1);
}
async function checkView(page, kind) {
  assert.equal(await page.locator('[data-bff-page-view]').getAttribute('data-bff-page-view'), kind);
  assert.equal(await page.locator('.auth-data-requests form[action*="download"]').count(), 0);
}
export async function verifyStudioDataRequests(page, site, host) {
  const origin = 'https://' + site.host;
  const before = (await host.advance(0)).administrations;
  await open(page, origin + '/account/data');
  assert.equal(
    await page
      .locator(
        'main[data-data-request-view="session"] form[action="/api/account/data-requests/export"]',
      )
      .count(),
    1,
  );
  assert.equal(await page.locator(resume).count(), 0);
  await open(page, origin + '/studio/data-requests');
  await checkView(page, 'data_requests');
  await page.locator('a[href="' + lookup + '"]').click();
  await checkView(page, 'data_request_erasure');
  assert.equal(await page.locator('form[action="' + submit + '"]').count(), 0);
  const candidate = page.locator('form[action="' + lookup + '"] input[name="membership"]');
  await candidate.fill(active);
  await page.getByText(bffProofCopy(site.locale, 'session.unsaved'), { exact: true }).waitFor();
  await withoutNavigationPrompt(page, async () => {
    await candidate.press('Enter');
    await page.waitForURL(origin + lookup + '?membership=' + active);
  });
  await checkView(page, 'unavailable');
  assert.equal(
    await page
      .locator('section[aria-labelledby="page-failure-title"] > p[role="alert"]')
      .isVisible(),
    true,
  );
  assert.equal(await page.locator('form[action="' + submit + '"]').count(), 0);
  await page.locator('section[aria-labelledby="page-failure-title"] a').click();
  await candidate.fill(revoked);
  await candidate.press('Enter');
  await page.waitForURL(origin + lookup + '?membership=' + revoked);
  await checkView(page, 'data_request_erasure');
  assert.equal(await page.locator('.auth-data-requests code').textContent(), revoked);
  assert.equal(
    await page.locator('.auth-data-requests time').getAttribute('datetime'),
    '2026-11-23T12:00:00.000Z',
  );
  assert.equal(await page.locator('.auth-data-requests a[href^="/studio/members/"]').count(), 0);
  await page.locator('.auth-data-requests summary').press('Enter');
  const form = page.locator('form[action="' + submit + '"]');
  assert.equal(await form.evaluate((element) => element.checkValidity()), false);
  await form.getByRole('checkbox').press('Space');
  assert.equal(await form.evaluate((element) => element.checkValidity()), true);
  const [posted] = await withProofWaiters(
    [
      page.waitForResponse(
        (response) =>
          response.request().method() === 'POST' && new URL(response.url()).pathname === submit,
      ),
    ],
    () => form.locator('button').press('Enter'),
  );
  assert.equal(posted.status(), 303);
  assert.equal(await posted.request().headerValue('origin'), origin);
  assert.equal(
    await posted.headerValue('location'),
    origin + '/studio/data-requests/' + receipt + '?result=erasure',
  );
  const fields = new URLSearchParams(posted.request().postData());
  assert.deepEqual([...fields.keys()], ['csrfToken', 'idempotencyKey', 'membershipId', 'confirm']);
  assert.equal(fields.get('membershipId'), revoked);
  assert.equal(fields.get('confirm'), 'erase');
  await page.locator('#data-request-result-title').waitFor();
  await checkView(page, 'data_request');
  assert.equal(await page.locator('form[action="/api/studio/data-request-cancel"]').count(), 1);
  await open(page, origin + '/studio/data-requests');
  await checkView(page, 'data_requests');
  await page.locator('.auth-resource-list a[href="/studio/data-requests/' + receipt + '"]').click();
  await checkView(page, 'data_request');
  assert.equal(await page.locator('#data-request-result-title').count(), 0);
  const after = (await host.advance(0)).administrations;
  for (const [kind, count] of Object.entries({
    listOwnDataRequests: 1,
    listDataRequests: 2,
    getRevokedMembershipErasureTarget: 2,
    createDataErasureForSubject: 1,
    getDataRequest: 2,
    getMembership: 0,
  }))
    assert.equal((after[kind] ?? 0) - (before[kind] ?? 0), count);
}
async function checkContinuation(page, kind) {
  const form = page.locator(resume);
  assert.equal(await form.count(), 1);
  assert.equal(await form.getAttribute('method'), 'post');
  assert.deepEqual(await form.evaluate((element) => [...new FormData(element).keys()]), [
    'csrfToken',
    'activity',
  ]);
  assert.equal(await form.locator('input[name="activity"]').inputValue(), kind);
  assert.equal(await form.getByRole('button').isVisible(), true);
  assert.equal(await page.locator('form[action="/api/auth/signout"]').count(), 1);
}
async function checkLanguage(page, site) {
  assert.equal(await page.locator('html').getAttribute('lang'), site.locale.split('-')[0]);
}
export async function verifyPublicPreparationNoScript(page, site) {
  const origin = 'https://' + site.host;
  for (const path of ['/api/auth/entry', '/api/auth/signin']) {
    await open(page, origin + path);
    await page.locator('a[href="' + activity + '"]').click();
    await page.waitForURL(origin + activity);
    await checkLanguage(page, site);
    assert.equal(await page.locator('details').count(), 4);
    assert.equal(await page.locator('form,script,meta[http-equiv="refresh"]').count(), 0);
    assert.equal(await page.locator('a[href="/api/auth/signin"]').count(), 1);
  }
}
export async function verifyRetainedNoScript(page, site) {
  const origin = 'https://' + site.host;
  await page.locator('a[href="' + activity + '"]').click();
  await checkLanguage(page, site);
  assert.equal(await page.locator(resume).count(), 2);
  for (const kind of ['data', 'consents']) {
    await open(page, origin + '/account/' + kind);
    await checkLanguage(page, site);
    await checkContinuation(page, kind);
    assert.match(
      await page.locator('meta[http-equiv="refresh"]').getAttribute('content'),
      /^\d+;url=\/account\/activity$/,
    );
    await page.locator('a[href="' + activity + '"]').click();
    assert.equal(await page.locator('details').count(), 4);
  }
  // The synthetic grant cannot prove fresh presence. Exercise the actual redirect chain
  // and require the fixed safe recovery, with no private selection or pending action.
  const kind = site.locale.startsWith('tr') ? 'consents' : 'data';
  await open(page, origin + '/account/' + kind);
  const [submitted, callback] = await withProofWaiters(
    [
      page.waitForResponse(
        (response) =>
          response.url() === origin + '/api/auth/entry/continue' &&
          response.request().method() === 'POST',
      ),
      page.waitForResponse(
        (response) => new URL(response.url()).pathname === '/api/auth/callback/keycloak',
      ),
    ],
    () => page.locator(resume).getByRole('button').click(),
  );
  assert.equal(submitted.status(), 303);
  assert.equal(await submitted.request().headerValue('origin'), origin);
  const fields = new URLSearchParams(submitted.request().postData());
  assert.deepEqual([...fields.keys()], ['csrfToken', 'activity']);
  assert.equal(fields.get('activity'), kind);
  assert.equal(callback.status(), 303);
  assert.equal(
    new URL(await callback.headerValue('location'), origin).href,
    origin + '/api/auth/signin',
  );
  await page.waitForURL(origin + '/api/auth/signin');
  assert.equal(await page.locator('form[action="/api/auth/signin/keycloak"]').count(), 1);
  assert.doesNotMatch(
    await page.content(),
    /membershipId|idempotencyKey|Branch &lt;West&gt;|Fixture purpose notice/,
  );
  await open(page, origin + '/api/auth/entry');
}
async function focusDeepCheckbox(page) {
  await page.bringToFront();
  assert.equal(await page.locator('#entry-warning[aria-live="polite"]').textContent(), '');
  const box = page.getByRole('checkbox').last();
  await box.focus();
  await box.evaluate((element) => element.scrollIntoView({ block: 'center' }));
  assert.equal(await page.evaluate(() => scrollY > 0 && innerWidth === 320), true);
  assert.equal(
    await page
      .locator('#entry-continue')
      .evaluate((element) => element.getBoundingClientRect().bottom < 0),
    true,
  );
}
async function checkDeepWarning(page) {
  await page.bringToFront();
  const box = page.getByRole('checkbox').last();
  assert.ok((await page.locator('#entry-warning[aria-live="polite"]').textContent()).length > 0);
  assert.equal(
    await box.evaluate((element) => {
      const visible = (target) => {
        const rect = target.getBoundingClientRect();
        return (
          rect.width > 0 &&
          rect.height > 0 &&
          rect.top >= 0 &&
          rect.bottom <= innerHeight &&
          rect.left >= 0 &&
          rect.right <= innerWidth &&
          target.contains(
            document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2),
          )
        );
      };
      return (
        element === document.activeElement &&
        visible(element) &&
        visible(document.getElementById('entry-warning')) &&
        visible(document.querySelector('a[href="#entry-continue"]')) &&
        document.documentElement.scrollWidth <= innerWidth
      );
    }),
    true,
  );
  await page.locator('a[href="#entry-continue"]').click();
  await page.locator('button#entry-continue:focus').waitFor();
}
export async function verifyRetainedActivity(page, site, host) {
  const origin = 'https://' + site.host;
  await open(page, origin + activity);
  assert.equal(await page.locator('form,script,meta[http-equiv="refresh"]').count(), 0);
  await page.keyboard.press('Tab');
  assert.equal(await page.locator('a[href="#main"]:focus').count(), 1);
  await page.keyboard.press('Enter');
  await page.locator('main#main:focus').waitFor();
  await page.keyboard.press('Tab');
  await page.keyboard.press('Enter');
  assert.equal(await page.locator('details[open]').count(), 1);
  await page.locator('a[href="/api/auth/signin"]').click();
  await page.getByRole('button').click();
  await page.waitForURL(origin + '/api/auth/entry');
  // A fast browser clock must still receive the server's full remaining budget.
  await page.clock.install({ time: new Date(Date.now() + 300_000) });
  const before = await host.advance(0);
  await open(page, origin + '/account/data');
  assert.equal(await page.locator('main').getAttribute('data-data-request-view'), 'entry_scopes');
  const branch = page.locator('main code[dir="ltr"]');
  const reference = await branch.textContent();
  assert.match(reference, /^[0-9A-F]{4}(?:-[0-9A-F]{4}){2}$/);
  await page.getByRole('button', { name: /Branch <West>/ }).click();
  await page.locator('main[data-data-request-view="entry"]').waitFor();
  assert.equal(await branch.textContent(), reference);
  await page.locator('a[href*="step=closure"]').click();
  await page.locator('main[data-data-request-view="entry_closure"]').waitFor();
  assert.equal(await branch.textContent(), reference);
  await checkContinuation(page, 'data');
  assert.equal(await page.getByRole('checkbox').count(), 2);
  // Both tabs share the simulated browser clock and the same server-side entry.
  const consents = await page.context().newPage();
  await open(consents, origin + '/account/consents');
  await consents.locator('form[action="/api/auth/entry/consents"] button').click();
  await consents.getByText('Fixture purpose notice', { exact: true }).waitFor();
  await checkContinuation(consents, 'consents');
  for (const tab of [page, consents]) {
    await checkLanguage(tab, site);
    await focusDeepCheckbox(tab);
  }
  for (let i = 0; i < 3; i++) await host.advance(60_000);
  await page.clock.fastForward(181_000);
  for (const tab of [page, consents]) await checkDeepWarning(tab);
  await host.advance(60_000);
  await host.advance(60_000);
  await page.clock.fastForward(121_000);
  for (const tab of [page, consents]) {
    await tab.waitForURL(origin + activity);
    assert.equal(await tab.locator('form,script,meta[http-equiv="refresh"]').count(), 0);
    assert.equal(await tab.locator('a[href="/api/auth/signin"]').count(), 1);
    assert.equal((await tab.content()).includes(reference), false);
    assert.doesNotMatch(
      await tab.content(),
      /Fixture purpose notice|membershipId|idempotencyKey|Branch &lt;West&gt;/,
    );
  }
  const after = await host.advance(0);
  assert.equal(after.refreshes, before.refreshes);
  for (const [kind, count] of Object.entries({
    listRetainedDataRequestScopes: 1,
    readRetainedDataRequestScopeLabel: 3,
    listRetainedDataRequests: 2,
    listOwnConsentHistory: 1,
  }))
    assert.equal((after.administrations[kind] ?? 0) - (before.administrations[kind] ?? 0), count);
}
