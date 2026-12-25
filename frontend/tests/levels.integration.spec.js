import { test, expect } from '@playwright/test';
import { account, base, password } from '../../backend/Services/AuthService/tests/helpers.mjs';

test('Real grade filters select the same vacancies in public statistics and the saved personal roadmap', async ({ browser }) => {
  test.skip(!process.env.LEVEL_INTEGRATION, 'Enable LEVEL_INTEGRATION=1 with the running Compose stack');
  test.setTimeout(90000);
  const { client, email } = await account();
  const context = await browser.newContext(), page = await context.newPage();
  const api = async (path, body) => {
    const response = await fetch(base + '/api/' + path, { method: body === undefined ? 'GET' : 'PUT',
      headers: { Authorization: 'Bearer ' + client.token, ...(body ? { 'content-type': 'application/json' } : {}) },
      ...(body ? { body: JSON.stringify(body) } : {}) });
    expect(response.status, path).toBe(200); return response.json();
  };
  try {
    let profile = await api('profile/me', { direction: 'qa', level: 'all', regions: [], skills: [], version: 0 });
    const allPlan = await api('recommendations/plan?profileVersion=' + profile.version);
    const snapshotResponse = await fetch((process.env.VACANCY_TEST_ORIGIN || 'http://127.0.0.1:8082') + '/vacancies/snapshots/latest?direction=qa');
    expect(snapshotResponse.status).toBe(200);
    const snapshot = await snapshotResponse.json();
    expect(snapshot.levelClassifierVersion).toBe('hh-explicit-level-v2');
    const jobs = new Map(snapshot.vacancies.map(job => [job.id, job]));
    expect(snapshot.directionClassifierVersion).toBe('hh-direction-v1');
    expect(allPlan.jobs.every(job => jobs.get(job.id).directionRelevant)).toBe(true);
    expect(allPlan.jobs.some(job => !jobs.get(job.id).levels.length)).toBe(true);
    expect(snapshot.vacancies.some(job => !job.directionRelevant)).toBe(true);
    await page.goto('/#/plan');
    await page.getByLabel('Электронная почта', { exact: true }).fill(email);
    await page.getByLabel('Пароль', { exact: true }).fill(password);
    await page.getByRole('button', { name: 'Войти', exact: true }).click();
    await expect(page.getByLabel('Уровень', { exact: true })).toHaveValue('all');
    for (const level of ['intern', 'junior', 'middle', 'senior', 'unspecified', 'all']) {
      const expectedIds = allPlan.jobs.filter(job => level === 'all' || (jobs.get(job.id).levels?.length ? jobs.get(job.id).levels.includes(level) : level === 'unspecified')).map(job => job.id).sort();
      const saved = page.waitForResponse(response => response.url().endsWith('/api/profile/me') && response.request().method() === 'PUT');
      const calculated = page.waitForResponse(response => response.url().includes('/api/recommendations/plan?') &&
        Number(new URL(response.url()).searchParams.get('profileVersion')) === profile.version + 1);
      await page.getByLabel('Уровень', { exact: true }).selectOption(level);
      const savedResponse = await saved; expect(savedResponse.status()).toBe(200);
      const result = await calculated; expect(result.status()).toBe(200);
      const plan = await result.json();
      profile = await savedResponse.json();
      expect(profile.level).toBe(level);
      expect(plan.jobs.map(job => job.id).sort()).toEqual(expectedIds);
      const statistics = await api('market/statistics?direction=qa&level=' + level);
      expect(plan.total).toBe(statistics.total);
    }
    await page.getByRole('button', { name: 'Что означает «Уровень»?', exact: true }).hover();
    await expect(page.getByRole('tooltip')).toContainText('Стаж в годах сам по себе грейд не определяет');
    await page.keyboard.press('Escape');
    await page.reload();
    await expect(page.getByLabel('Уровень', { exact: true })).toHaveValue('all');
    await page.goto('/#/market');
    await page.getByLabel('Направление', { exact: true }).selectOption('qa');
    const statisticsResponse = page.waitForResponse(response => response.url().includes('/api/market/statistics?') &&
      new URL(response.url()).searchParams.get('direction') === 'qa' && new URL(response.url()).searchParams.get('level') === 'junior');
    await page.getByLabel('Уровень', { exact: true }).selectOption('junior');
    const stats = await (await statisticsResponse).json();
    await expect(page.locator('.market-summary')).toContainText('Вакансий: ' + stats.total);
  } finally {
    await context.close();
    await client.call('/account', { currentPassword: password }, { method: 'DELETE', auth: true, expected: 204 });
  }
});
