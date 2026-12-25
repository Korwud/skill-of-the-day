import { test, expect } from '@playwright/test';
import { account, base, password } from '../../backend/Services/AuthService/tests/helpers.mjs';

test('A country selection persists through the real profile API and scopes statistics and roadmap equally', async ({ browser }) => {
  test.skip(!process.env.GEOGRAPHY_INTEGRATION, 'Enable GEOGRAPHY_INTEGRATION=1 with the running Compose stack and synchronized HH dictionaries');
  test.setTimeout(90000);
  const { client, email } = await account();
  const context = await browser.newContext(), page = await context.newPage();
  const api = async path => {
    const response = await fetch(base + '/api/' + path, { headers: { Authorization: 'Bearer ' + client.token } });
    expect(response.status, path).toBe(200); return response.json();
  };
  try {
    await page.goto('/#/profile?tab=regions');
    await page.getByLabel('Электронная почта', { exact: true }).fill(email);
    await page.getByLabel('Пароль', { exact: true }).fill(password);
    await page.getByRole('button', { name: 'Войти', exact: true }).click();
    await page.getByRole('tab', { name: 'Региональные настройки', exact: true }).click();
    await page.getByRole('button', { name: 'Убрать Москва', exact: true }).click();
    await page.getByRole('button', { name: 'Убрать Удалённая работа', exact: true }).click();
    await page.locator('.region-picker summary').click();
    await page.getByLabel('Поиск региона').fill('Россия');
    await page.getByLabel('Россия', { exact: true }).check();
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Сохранить изменения', exact: true }).click();
    await expect.poll(async () => (await api('profile/me')).regions).toEqual(['hh:113']);
    await page.reload();
    await expect(page.getByRole('button', { name: 'Убрать Россия', exact: true })).toBeVisible();
    const profile = await api('profile/me');
    const plan = await api('recommendations/plan?profileVersion=' + profile.version);
    const stats = await api('market/statistics?direction=' + profile.direction + '&region=hh%3A113&level=all');
    expect(plan.scopeCount).toBe(stats.total); expect(plan.total).toBeGreaterThan(0);
    const catalog = await api('market/regions');
    const russianIds = new Set(catalog.regions.filter(item => item.id === '113' || item.ancestors.includes('113')).map(item => item.id));
    // The roadmap intentionally returns minimal evidence cards. Check their IDs
    // against the original snapshot, which owns geography, instead of expanding that contract.
    const snapshotResponse = await fetch((process.env.VACANCY_TEST_ORIGIN || 'http://127.0.0.1:8082') + '/vacancies/snapshots/latest?direction=' + profile.direction);
    expect(snapshotResponse.status).toBe(200);
    const snapshot = await snapshotResponse.json();
    const sourceJobs = new Map(snapshot.vacancies.map(job => [job.id, job]));
    expect(plan.jobs.every(job => russianIds.has(sourceJobs.get(job.id)?.areaId))).toBe(true);
    await page.goto('/#/plan');
    await expect(page.locator('.scope-line')).toContainText('Россия');
    await page.goto('/#/market');
    await page.locator('.region-picker summary').click();
    await page.getByLabel('Поиск региона').fill('Россия');
    const response = page.waitForResponse(item => item.url().includes('/api/market/statistics?') && new URL(item.url()).searchParams.get('region') === 'hh:113');
    await page.getByLabel('Россия', { exact: true }).check();
    expect((await (await response).json()).total).toBe(stats.total);
    await page.keyboard.press('Escape');
    await expect(page.locator('.region-picker summary')).toContainText('Россия');
    await page.setViewportSize({ width: 360, height: 800 });
    await page.locator('.region-picker summary').click();
    await page.getByLabel('Поиск региона').fill('Свердловская');
    await expect(page.getByLabel('Свердловская область', { exact: true })).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  } finally {
    await context.close();
    await client.call('/account', { currentPassword: password }, { method: 'DELETE', auth: true, expected: 204 });
  }
});
