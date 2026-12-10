import { expect, type Page } from '@playwright/test';

// Shared helpers for the browser smoke tests. Records referenced here come from the canonical synthetic-v1 dataset seeded into
// the disposable skillmatch_e2e database by scripts/e2e-db-reset.sh.

export const NOTICE = 'Synthetic demo — advisory recommendations only. Fictional data; no hiring, staffing or other personnel decisions.';

export const ROWAN = { id: '6d790258-be60-88df-8af0-fead8f523fa2', name: 'Rowan Ashgrove' }; // emp-001
export const DEV_PORTAL = { id: '52059830-daf8-8cd5-972f-c6bfea32a248', name: 'Internal Developer Portal Refresh', required: ['React', 'TypeScript'] }; // prj-dev-01
export const HELD_OUT = { id: 'dd123216-d7fe-8893-b09c-fdae07acec19', name: 'Payments Ledger API' }; // prj-test-01 (held out)

export const SKILL = {
  python: { id: '9262fa1c-7977-8c9d-a404-1d275f4092e6', name: 'Python' },
  graphql: { id: '9b81489c-e713-8fc8-8c4d-77546bd83e18', name: 'GraphQL' },
  kubernetes: { id: '56cdb7d9-eca7-8bcc-b8b4-a1ec4db7db9a', name: 'Kubernetes' },
  terraform: { id: '0f480655-3174-8426-a8f3-9e2d53500b53', name: 'Terraform' },
};

/** A short unique suffix so temporary records never collide across runs. */
export const unique = () => `${Date.now().toString(36)}${Math.floor(Math.random() * 1e4).toString(36)}`;

/** The notice is shown exactly once, in the footer, and not in the header. */
export async function expectFooterNotice(page: Page) {
  const footer = page.getByRole('contentinfo');
  await expect(footer).toContainText(NOTICE);
  await expect(page.getByText(NOTICE)).toHaveCount(1);
  await expect(page.getByRole('banner')).not.toContainText('Synthetic demo');
}

/** No horizontal page overflow, and the footer starts below the page content (never overlapping it). */
export async function expectLayoutSound(page: Page) {
  const m = await page.evaluate(() => {
    const main = document.querySelector('main')!.getBoundingClientRect();
    const footer = document.querySelector('footer')!.getBoundingClientRect();
    return {
      overflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
      mainBottom: main.bottom + window.scrollY,
      footerTop: footer.top + window.scrollY,
      footerBottom: footer.bottom + window.scrollY,
      docHeight: document.documentElement.scrollHeight,
      viewport: window.innerHeight,
    };
  });
  expect(m.overflow, 'horizontal page overflow (px)').toBeLessThanOrEqual(0);
  expect(m.footerTop).toBeGreaterThanOrEqual(m.mainBottom - 1);
  // Short pages: the footer ends at the bottom of the viewport; long pages: it ends the document.
  expect(Math.abs(m.footerBottom - Math.max(m.docHeight, m.viewport))).toBeLessThanOrEqual(1);
}

/** Collects every non-GET request to the application API made while `fn` runs. */
export async function writesDuring(page: Page, fn: () => Promise<void>, exclude: RegExp = /\/api\/ai\//) {
  const writes: string[] = [];
  const listener = (r: { method(): string; url(): string }) => {
    if (r.method() !== 'GET' && r.url().includes('/api/') && !exclude.test(r.url())) writes.push(`${r.method()} ${new URL(r.url()).pathname}`);
  };
  page.on('request', listener);
  try {
    await fn();
  } finally {
    page.off('request', listener);
  }
  return writes;
}

/** Picks a catalog skill through a SkillAutocomplete field. */
export async function addSkill(page: Page, fieldLabel: string, skillName: string) {
  const field = page.getByLabel(fieldLabel);
  await field.fill(skillName);
  await page.getByRole('option', { name: new RegExp(`^${skillName}\\b`) }).first().click();
}

/** Waits until every web font the page uses has loaded, so screenshots and measurements use the final fonts. */
export async function fontsReady(page: Page) {
  await page.evaluate(async () => {
    await document.fonts.ready;
  });
}
