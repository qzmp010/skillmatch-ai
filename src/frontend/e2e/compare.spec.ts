import { expect, test } from '@playwright/test';
import { DEV_PORTAL, HELD_OUT, expectFooterNotice, expectLayoutSound } from './helpers';

test('traditional and hybrid matching for a development project respect mandatory skills', async ({ page }) => {
  await page.goto('/compare');
  await page.getByLabel('Project').selectOption(DEV_PORTAL.id);
  await page.getByRole('button', { name: 'Run matching' }).click();

  for (const column of ['Traditional', 'Hybrid (60% traditional + 40% AI-powered)']) {
    const list = page.getByRole('list', { name: `Ranked candidates — ${column}` });
    await expect(list.getByRole('listitem').first()).toBeVisible({ timeout: 45_000 });
    const rows = list.locator(':scope > li');
    const count = await rows.count();
    expect(count).toBeGreaterThan(0);
    for (let i = 0; i < count; i++) {
      for (const skill of DEV_PORTAL.required) await expect(rows.nth(i)).toContainText(`Required: ${skill}`);
    }
  }
  // Hybrid really ran: no fallback or unavailable notice.
  await expect(page.getByText(/Unavailable\./)).toHaveCount(0);

  const first = page.getByRole('list', { name: 'Ranked candidates — Hybrid (60% traditional + 40% AI-powered)' }).locator(':scope > li').first();
  await first.getByRole('button', { name: 'Show score explanation' }).click();
  await expect(first.getByRole('table').first()).toBeVisible();
  await expectFooterNotice(page);
  await expectLayoutSound(page);
});

test('held-out projects stay locked for interactive matching', async ({ page, request }) => {
  await page.goto('/compare');
  const option = page.locator(`option[value="${HELD_OUT.id}"]`);
  await expect(option).toBeDisabled();
  await expect(option).toContainText('reserved for testing');

  await page.goto(`/compare?projectId=${HELD_OUT.id}`);
  await expect(page.getByText('This project is reserved for evaluation and can’t be used for matching.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Run matching' })).toBeDisabled();

  // The backend refuses as well, for every strategy.
  for (const strategy of ['baseline', 'compare']) {
    const res = await request.post('/api/matches', { data: { projectId: HELD_OUT.id, strategy, topK: 5 } });
    expect(res.status()).toBeGreaterThanOrEqual(400);
    expect(res.status()).toBeLessThan(500);
    expect(JSON.stringify(await res.json())).toContain('heldOutProjectLocked');
  }
});
