import { expect, test } from '@playwright/test';
import { expectFooterNotice, expectLayoutSound } from './helpers';

test('services are healthy and Claude extraction is not configured in the isolated environment', async ({ request }) => {
  const health = await request.get('/api/health');
  expect(health.status()).toBe(200);
  const body = await health.json();
  expect(body.database.reachable).toBe(true);
  expect(body.ollama.digestMatches).toBe(true);
  expect(body.claude.configured).toBe(false);
  const ai = await (await request.get('/api/ai/status')).json();
  expect(ai.configured).toBe(false);
  expect(ai.model).toBe('claude-haiku-5-5');
});

test('navigation works and every page has the footer notice, not a top banner', async ({ page }) => {
  await page.goto('/');
  await expect(page).toHaveURL(/\/employees$/);
  // The navigation bar is the first element of the application shell.
  expect(await page.locator('#root > div > :first-child').evaluate((e) => e.tagName)).toBe('HEADER');
  await expect(page.getByRole('note')).toHaveCount(0);

  const nav = page.getByRole('navigation', { name: 'Main navigation' });
  await expect(nav.getByRole('link')).toHaveText(['Employees', 'Projects', 'Compare matches', 'Evaluation', 'System status']);
  const pages: [string, RegExp, string][] = [
    ['Projects', /\/projects$/, 'Projects'],
    ['Compare matches', /\/compare$/, 'Compare matches'],
    ['Evaluation', /\/evaluation$/, 'Evaluation results'],
    ['System status', /\/status$/, 'System status'],
    ['Employees', /\/employees$/, 'Employees'],
  ];
  for (const [link, url, heading] of pages) {
    await nav.getByRole('link', { name: link }).click();
    await expect(page).toHaveURL(url);
    await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
    await expectFooterNotice(page);
    await expectLayoutSound(page);
  }
});

test('system status explains readiness in plain language', async ({ page }) => {
  await page.goto('/status');
  await expect(page.getByTestId('overall-status')).toHaveText('Ready');
  await expect(page.getByText('Not configured. Skill extraction suggestions are unavailable; everything else works.')).toBeVisible();
  await expect(page.getByText(/Model checked when the service started/)).toBeVisible();
  await expectFooterNotice(page);
  await expectLayoutSound(page); // a short page: the footer sits at the bottom of the viewport
});

test('not-found page offers a way back and keeps the footer', async ({ page }) => {
  await page.goto('/no-such-page');
  await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible();
  await page.getByRole('link', { name: 'Go to Employees' }).click();
  await expect(page).toHaveURL(/\/employees$/);
  await expectFooterNotice(page);
});

test('primary navigation is keyboard accessible', async ({ page }) => {
  await page.goto('/employees');
  await expect(page.getByRole('heading', { level: 1, name: 'Employees' })).toBeVisible();
  await page.keyboard.press('Tab');
  await expect(page.getByRole('link', { name: 'Employees' })).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(page.getByRole('link', { name: 'Projects' })).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/\/projects$/);
});
