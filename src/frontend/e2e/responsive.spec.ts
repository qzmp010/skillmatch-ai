import { expect, test, type Page } from '@playwright/test';
import { DEV_PORTAL, ROWAN, expectFooterNotice, expectLayoutSound, fontsReady } from './helpers';

// Responsive check of the major pages at desktop, tablet and phone widths. Screenshots go to the gitignored test-results folder.
const widths = [1280, 820, 390] as const;

const pages: { name: string; path: string; ready: (page: Page) => Promise<void> }[] = [
  { name: 'employees', path: '/employees', ready: (p) => expect(p.getByRole('table', { name: 'Employees' })).toBeVisible() },
  { name: 'employee-detail', path: `/employees/${ROWAN.id}`, ready: (p) => expect(p.getByRole('heading', { level: 1, name: ROWAN.name })).toBeVisible() },
  { name: 'employee-form', path: `/employees/${ROWAN.id}/edit`, ready: (p) => expect(p.getByLabel(/Display name/)).toHaveValue(ROWAN.name) },
  { name: 'projects', path: '/projects', ready: (p) => expect(p.getByRole('table', { name: 'Projects' })).toBeVisible() },
  { name: 'project-detail', path: `/projects/${DEV_PORTAL.id}`, ready: (p) => expect(p.getByRole('heading', { level: 1, name: DEV_PORTAL.name })).toBeVisible() },
  { name: 'project-form', path: `/projects/${DEV_PORTAL.id}/edit`, ready: (p) => expect(p.getByLabel(/Project name/)).toHaveValue(DEV_PORTAL.name) },
  {
    name: 'compare-results',
    path: `/compare?projectId=${DEV_PORTAL.id}`,
    ready: async (p) => {
      await p.getByRole('button', { name: 'Run matching' }).click();
      await expect(p.getByRole('list', { name: 'Ranked candidates — Hybrid (60% traditional + 40% AI-powered)' }).getByRole('listitem').first()).toBeVisible({ timeout: 45_000 });
    },
  },
  { name: 'evaluation', path: '/evaluation', ready: (p) => expect(p.getByRole('region', { name: 'Key results' })).toBeVisible() },
  { name: 'status', path: '/status', ready: (p) => expect(p.getByTestId('overall-status')).toBeVisible() },
];

for (const width of widths) {
  test(`major pages at ${width} px have no overflow and a correctly placed footer`, async ({ page }) => {
    await page.setViewportSize({ width, height: width === 390 ? 844 : 900 });
    for (const { name, path, ready } of pages) {
      await test.step(name, async () => {
        await page.goto(path);
        await ready(page);
        await fontsReady(page);
        await expectLayoutSound(page);
        await expectFooterNotice(page);
        await page.getByRole('contentinfo').scrollIntoViewIfNeeded();
        await expect(page.getByRole('contentinfo')).toBeInViewport();
        await page.screenshot({ path: test.info().outputPath(`responsive/${width}-${name}.png`), fullPage: true });
      });
    }
  });
}
