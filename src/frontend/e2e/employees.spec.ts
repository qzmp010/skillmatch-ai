import { expect, test } from '@playwright/test';
import { ROWAN, addSkill, expectFooterNotice, unique } from './helpers';

test('directory search and profile', async ({ page }) => {
  await page.goto('/employees');
  await page.getByLabel('Search name, title or skill').fill('Rowan');
  await page.getByRole('link', { name: ROWAN.name }).click();
  await expect(page).toHaveURL(new RegExp(`/employees/${ROWAN.id}$`));
  await expect(page.getByRole('heading', { level: 1, name: ROWAN.name })).toBeVisible();
  await expect(page.getByRole('table', { name: 'Confirmed skills' })).toContainText('Java');
  await expectFooterNotice(page);
});

test('create, edit and archive a temporary fictional employee; extraction stays off without a key', async ({ page }) => {
  const name = `E2E Temp Employee ${unique()}`;
  await page.goto('/employees');
  await page.getByRole('link', { name: 'Add employee' }).click();
  await page.getByLabel(/Display name/).fill(name);
  await page.getByLabel(/^Title/).fill('Fixture Engineer');
  await page.getByLabel('Summary').fill('Temporary fictional record created by the browser smoke test.');
  await addSkill(page, 'Add skill', 'Python');

  // No API key in the isolated environment: extraction explains itself and cannot run.
  await expect(page.getByText('AI extraction is not configured on the server. Add skills manually.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Extract skills' })).toBeDisabled();

  await page.getByRole('button', { name: 'Create employee' }).click();
  await expect(page.getByText('Employee created.')).toBeVisible();
  await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();
  await expect(page.getByRole('table', { name: 'Confirmed skills' })).toContainText('Python');

  await page.getByRole('link', { name: 'Edit' }).click();
  await page.getByLabel(/^Title/).fill('Senior Fixture Engineer');
  await page.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByText('Changes saved.')).toBeVisible();
  await page.reload();
  await expect(page.getByText('Senior Fixture Engineer')).toBeVisible(); // persisted

  await page.getByRole('button', { name: 'Archive' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Archive' }).click();
  await expect(page).toHaveURL(/\/employees$/);
});
