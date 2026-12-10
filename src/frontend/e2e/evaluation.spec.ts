import { expect, test } from '@playwright/test';
import { expectFooterNotice, expectLayoutSound } from './helpers';

test('the approved Evaluation dashboard shows the completed formal run and stays read-only', async ({ page }) => {
  const apiCalls: string[] = [];
  page.on('request', (r) => {
    if (r.url().includes('/api/')) apiCalls.push(`${r.method()} ${new URL(r.url()).pathname}`);
  });
  await page.goto('/evaluation');

  await expect(page.getByRole('heading', { level: 2, name: 'Does AI improve project matching?' })).toBeVisible();
  const cards = page.getByRole('region', { name: 'Key results' });
  await expect(cards).toContainText('94%');
  await expect(cards).toContainText('Up from 90% with traditional matching');
  await expect(cards).toContainText('7 of 10');
  await expect(cards).toContainText('3 unchanged, none worse');
  await expect(cards).toContainText('Across 150 recommendations');

  await expect(page.getByRole('list', { name: 'Suitable recommendations by approach' }).getByRole('listitem')).toHaveText(['Traditional90%', 'AI-powered92%', 'Hybrid94%']);
  await expect(page.getByRole('list', { name: 'Ranking quality by approach' }).getByRole('listitem')).toHaveText(['Traditional88.5/100', 'AI-powered92.1/100', 'Hybrid94.3/100']);

  const toggle = page.getByRole('button', { name: 'View individual project results' });
  await expect(toggle).toHaveAttribute('aria-expanded', 'false');
  await toggle.click();
  await expect(page.getByRole('article', { name: 'Payments Ledger API' })).toBeVisible();
  await expect(page.getByRole('list', { name: 'Payments Ledger API: Ranking quality' }).getByRole('listitem')).toHaveCount(3);
  await page.getByRole('button', { name: 'Suitable employees found' }).click();
  await expect(page.getByRole('list', { name: 'Payments Ledger API: Suitable employees found' })).toBeVisible();

  const text = (await page.locator('main').textContent()) ?? '';
  for (const removed of ['Latency', ' ms', 'Cost', '$', 'Method and limitations', 'Runs found', '20261210T072239Z', 'embeddinggemma', 'SHA']) {
    expect(text).not.toContain(removed);
  }
  expect(apiCalls.every((c) => c.startsWith('GET '))).toBe(true);
  await expectFooterNotice(page);
  await expectLayoutSound(page);
});
