import { expect, test, type Page } from '@playwright/test';
import { DEV_PORTAL, ROWAN, fontsReady } from './helpers';

// Forest & ivory identity (D100): fonts are bundled and actually rendered, nothing is requested from another origin, and the
// theme reaches the rendered page. The rendered-font check uses Chrome's DevTools protocol (Chrome or Chromium only).

/** The font families Chrome actually used to draw the text of the first element matching `selector`. */
async function renderedFonts(page: Page, selector: string) {
  const cdp = await page.context().newCDPSession(page);
  await cdp.send('DOM.enable');
  await cdp.send('CSS.enable');
  const { root } = await cdp.send('DOM.getDocument', { depth: -1 });
  const { nodeId } = await cdp.send('DOM.querySelector', { nodeId: root.nodeId, selector });
  const { fonts } = await cdp.send('CSS.getPlatformFontsForNode', { nodeId });
  await cdp.detach();
  return fonts;
}

const css = (page: Page, selector: string, prop: string) => page.locator(selector).first().evaluate((e, p) => getComputedStyle(e).getPropertyValue(p), prop);

test('Manrope and Inter are rendered from the local bundle, with no requests to other origins', async ({ page, baseURL }) => {
  const origin = new URL(baseURL!).origin;
  const requests: string[] = [];
  page.on('request', (r) => {
    if (!r.url().startsWith('data:')) requests.push(r.url());
  });

  for (const path of ['/employees', `/employees/${ROWAN.id}`, '/projects', `/projects/${DEV_PORTAL.id}`, '/evaluation', '/status']) {
    await page.goto(path);
    await expect(page.getByRole('heading', { level: 1 }).first()).toBeVisible();
    await fontsReady(page);
  }

  // Rendered glyphs, not just computed CSS: Chrome reports the web fonts (custom) for headings and body text.
  await page.goto('/employees');
  await expect(page.getByRole('table', { name: 'Employees' })).toBeVisible();
  await fontsReady(page);
  // Chrome names a web font by the name inside the file (a variable font's default instance, e.g. "Manrope ExtraLight");
  // isCustomFont confirms it is the downloaded web font, not an installed system copy or a fallback.
  const expected: [string, RegExp][] = [['main h1', /^Manrope\b/], ['main table tbody td', /^Inter\b/], ['nav a', /^Inter\b/], ['footer p', /^Inter\b/]];
  for (const [selector, family] of expected) {
    const fonts = await renderedFonts(page, selector);
    expect(fonts.length, selector).toBeGreaterThan(0);
    for (const f of fonts) {
      expect(f.familyName, selector).toMatch(family);
      expect(f.isCustomFont, selector).toBe(true);
    }
  }

  const foreign = requests.filter((u) => !u.startsWith(origin));
  expect(foreign, 'requests to other origins').toEqual([]);
  const fontFiles = [...new Set(requests.filter((u) => /\.woff2(\?|$)/.test(u)).map((u) => new URL(u).pathname.split('/').pop()!.replace(/-[\w-]{8}\.woff2$/, '.woff2')))];
  // Only the Latin variable files are downloaded; other alphabets in the bundle are never requested.
  expect(fontFiles.sort()).toEqual(['inter-latin-wght-normal.woff2', 'manrope-latin-wght-normal.woff2']);
});

test('the forest & ivory theme reaches the rendered page, with sentence-case buttons and visible focus', async ({ page }) => {
  await page.goto('/employees');
  await expect(page.getByRole('table', { name: 'Employees' })).toBeVisible();
  await fontsReady(page);

  expect(await css(page, 'header', 'background-color')).toBe('rgb(38, 62, 53)');
  expect(await css(page, 'header', 'color')).toBe('rgb(245, 244, 233)');
  expect(await css(page, 'body', 'background-color')).toBe('rgb(246, 245, 239)');
  expect(await css(page, 'footer', 'background-color')).toBe('rgb(237, 239, 230)');
  expect(await css(page, 'main h1', 'font-family')).toMatch(/^"Manrope Variable"/);

  const add = page.getByRole('link', { name: 'Add employee' }).or(page.getByRole('button', { name: 'Add employee' })).first();
  await expect(add).toHaveCSS('text-transform', 'none');
  await expect(add).toHaveCSS('background-color', 'rgb(55, 107, 80)');

  // Keyboard focus: sage outline in the dark header, forest outline on light surfaces.
  await page.keyboard.press('Tab');
  const firstNav = page.getByRole('navigation', { name: 'Main navigation' }).getByRole('link', { name: 'Employees' });
  await expect(firstNav).toBeFocused();
  await expect(firstNav).toHaveCSS('outline-color', 'rgb(197, 217, 169)');
  await expect(firstNav).toHaveCSS('outline-style', 'solid');
  for (let i = 0; i < 20 && !(await add.evaluate((e) => e === document.activeElement)); i++) await page.keyboard.press('Tab');
  await expect(add).toBeFocused();
  await expect(add).toHaveCSS('outline-color', 'rgb(55, 107, 80)');
  await expect(add).toHaveCSS('outline-style', 'solid');

  // The active page has the sage underline bar.
  expect(await firstNav.evaluate((e) => getComputedStyle(e).boxShadow)).toContain('rgb(197, 217, 169)');
});
