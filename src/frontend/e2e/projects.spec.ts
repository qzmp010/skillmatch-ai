import { expect, test, type Page } from '@playwright/test';
import { DEV_PORTAL, SKILL, addSkill, expectFooterNotice, unique, writesDuring } from './helpers';

// TEST-ONLY mock: a scripted extraction response served by the browser. No request reaches the API's extraction endpoint or Anthropic.
const description =
  'Temporary fictional project from the browser smoke test. The team will build Kubernetes operators for the platform. ' +
  'Experience writing Terraform modules is useful. Python services already exist.';

function mockExtraction(page: Page) {
  return Promise.all([
    page.route(/anthropic\.com/, (route) => route.abort()),
    page.route('**/api/ai/status', (route) =>
      route.fulfill({
        json: {
          configured: true, provider: 'anthropic', model: 'claude-haiku-5-5', promptVersion: 'extract-v1', maxSourceLength: 4000,
          maxSuggestions: 25, maxAttemptsPerHour: 20, attemptsInLastHour: 0, notice: 'Test-only mocked status.',
        },
      }),
    ),
    page.route('**/api/ai/extract-skills', (route) =>
      route.fulfill({
        json: {
          type: 'project',
          suggestions: [
            { id: 'k8s', name: 'Kubernetes', evidence: 'build Kubernetes operators for the platform', match: 'exact', canonicalSkillId: SKILL.kubernetes.id, canonicalName: 'Kubernetes', canonicalAliases: ['K8s'], possibleMatches: [], kind: 'required' },
            { id: 'tf', name: 'Terraform', evidence: 'Experience writing Terraform modules is useful', match: 'exact', canonicalSkillId: SKILL.terraform.id, canonicalName: 'Terraform', canonicalAliases: [], possibleMatches: [], kind: null },
          ],
          warnings: [],
          provider: 'anthropic', model: 'claude-haiku-5-5', promptVersion: 'extract-v1', sourceHash: 'sha256:test-only',
          usage: { inputTokens: 0, outputTokens: 0, cacheReadInputTokens: 0, cacheCreationInputTokens: 0 },
          cost: { status: 'estimated', estimatedUsd: 0, pricingModel: 'claude-haiku-5-5', pricingSource: 'test-only mock', pricingAsOf: null, note: 'Mocked response.' },
          timing: { totalMs: 1, providerMs: 0 },
          providerRequestId: null,
        },
      }),
    ),
  ]);
}

test('project directory and development project requirements', async ({ page }) => {
  await page.goto('/projects');
  await page.getByRole('link', { name: DEV_PORTAL.name }).click();
  await expect(page.getByRole('heading', { level: 1, name: DEV_PORTAL.name })).toBeVisible();
  for (const skill of DEV_PORTAL.required) await expect(page.getByText(skill, { exact: true }).first()).toBeVisible();
  await expectFooterNotice(page);
});

test('create a temporary project with manual and AI-suggested skills (mocked); nothing is saved before Save', async ({ page }) => {
  await mockExtraction(page);
  const name = `E2E Temp Project ${unique()}`;
  await page.goto('/projects/new');
  await page.getByLabel(/Project name/).fill(name);
  await page.getByLabel(/^Description/).fill(description);
  await addSkill(page, 'Add required skill', SKILL.python.name);
  await addSkill(page, 'Add preferred skill', SKILL.graphql.name);

  const writes = await writesDuring(page, async () => {
    await page.getByRole('button', { name: 'Extract skills' }).click();
    const k8s = page.getByRole('listitem', { name: 'Suggestion Kubernetes' });
    const tf = page.getByRole('listitem', { name: 'Suggestion Terraform' });
    await expect(k8s).toContainText('Evidence: “build Kubernetes operators for the platform”');
    // Stated in the text: preselected, still needs an explicit Accept.
    await expect(k8s.getByRole('radio', { name: 'Required' })).toBeChecked();
    // Not stated: no preselection, Accept stays disabled until a choice is made.
    await expect(tf.getByRole('radio', { name: 'Required' })).not.toBeChecked();
    await expect(tf.getByRole('radio', { name: 'Preferred' })).not.toBeChecked();
    await expect(tf.getByRole('button', { name: 'Accept' })).toBeDisabled();

    await k8s.getByRole('button', { name: 'Accept' }).click();
    await expect(k8s).toContainText('Added to form — not saved yet');
    await tf.getByRole('radio', { name: 'Preferred' }).check();
    await tf.getByRole('button', { name: 'Accept' }).click();
    await expect(tf).toContainText('Added to form — not saved yet');
  });
  expect(writes, 'no application write before Save').toEqual([]);

  const saves = await writesDuring(page, async () => {
    await page.getByRole('button', { name: 'Create project' }).click();
    await expect(page.getByText('Project created.')).toBeVisible();
  });
  expect(saves).toEqual(['POST /api/projects']);
  await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();
  for (const s of ['Python', 'Kubernetes', 'GraphQL', 'Terraform']) await expect(page.getByText(s, { exact: true }).first()).toBeVisible();

  await page.getByRole('link', { name: 'Edit' }).click();
  await page.getByLabel(/Project name/).fill(`${name} (edited)`);
  await page.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByText('Changes saved.')).toBeVisible();
  await page.reload();
  await expect(page.getByRole('heading', { level: 1, name: `${name} (edited)` })).toBeVisible();

  await page.getByRole('button', { name: 'Archive' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Archive' }).click();
  await expect(page).toHaveURL(/\/projects$/);
});
