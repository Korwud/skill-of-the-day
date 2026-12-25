import { test, expect } from '@playwright/test';
import { account, base, password } from '../../backend/Services/AuthService/tests/helpers.mjs';
import { administrator, remove } from '../../backend/Services/SkillService/tests/helpers.mjs';

test('Only administrators can inspect the live persistent collection schedule; viewing it never starts a collection', async ({ browser }) => {
  test.skip(!process.env.COLLECTION_INTEGRATION, 'Enable COLLECTION_INTEGRATION=1 with the running Compose stack');
  test.setTimeout(60000);
  const admin = await administrator(), user = await account();
  const context = await browser.newContext(), page = await context.newPage();
  const request = (path, method = 'GET', token) => fetch(base + '/api/collection/admin/' + path, { method, headers: token ? { Authorization: 'Bearer ' + token } : {} });
  try {
    for (const [path, method] of [['status', 'GET'], ['runs', 'POST']]) {
      expect((await request(path, method)).status).toBe(401);
      expect((await request(path, method, user.client.token)).status).toBe(403);
    }
    const beforeResponse = await request('status', 'GET', admin.client.token);
    expect(beforeResponse.status).toBe(200);
    expect(beforeResponse.headers.get('cache-control')).toBe('no-store');
    const before = await beforeResponse.json();
    expect(before.scheduled).toBe(true); expect(before.intervalDays).toBe(5); expect(before.retryMinutes).toBe(15);
    expect(before.sourceAvailable).toBe(true);
    expect((await fetch(base + '/api/vacancies/snapshots/progress')).status).toBe(404);
    await page.goto('/#/admin');
    await page.getByLabel('Электронная почта', { exact: true }).fill(admin.email);
    await page.getByLabel('Пароль', { exact: true }).fill(password);
    await page.getByRole('button', { name: 'Войти', exact: true }).click();
    const panel = page.getByRole('region', { name: 'Обновление вакансий', exact: true });
    await expect(panel).toContainText('каждые 5 дней');
    await expect(panel.getByRole('alert')).toHaveCount(0);
    await panel.getByRole('button', { name: 'Обновить статус сбора', exact: true }).click();
    await page.setViewportSize({ width: 360, height: 800 });
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
    const after = await (await request('status', 'GET', admin.client.token)).json();
    expect(after.history.map(item => item.id)).toEqual(before.history.map(item => item.id));
    expect(after.nextRunAt).toBe(before.nextRunAt);
    await admin.client.call('/logout', undefined, { auth: true, expected: 204 });
    expect((await request('status', 'GET', admin.client.token)).status).toBe(401);
  } finally {
    await context.close(); await remove(user.client);
    await admin.client.login(admin.email);
    await remove(admin.client);
  }
});
