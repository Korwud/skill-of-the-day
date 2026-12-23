import { test, expect } from '@playwright/test';
import { administrator, remove } from '../../backend/Services/SkillService/tests/helpers.mjs';
import { password } from '../../backend/Services/AuthService/tests/helpers.mjs';

test.describe('Real vacancy review through Gateway', () => {
  test.skip(!process.env.VACANCY_REVIEW_INTEGRATION, 'Run with VACANCY_REVIEW_INTEGRATION=1 against Docker Compose');
  test('Admin displays actual latest vacancies and opens saved flags without modifying real data', async ({ page }) => {
    const admin = await administrator();
    const headers = { Authorization: `Bearer ${admin.client.token}` };
    try {
      const read = async () => {
        const response = await page.request.get('/api/vacancies/admin/reviews', { headers });
        expect(response.status()).toBe(200);
        expect(response.headers()['cache-control']).toBe('no-store');
        return response.json();
      };
      const initial = await read();
      expect(initial.snapshotCount).toBeGreaterThan(0);
      expect(initial.items.length).toBeGreaterThan(0);
      expect(initial.total).toBe(initial.vacancies);
      expect(initial.items.every(job => !Object.hasOwn(job, 'description') && !Object.hasOwn(job, 'employer'))).toBe(true);
      await page.goto('/#/login');
      await page.getByLabel('Электронная почта', { exact: true }).fill(admin.email);
      await page.getByLabel('Пароль', { exact: true }).fill(password);
      await page.getByRole('button', { name: 'Войти', exact: true }).click();
      await expect(page.getByRole('heading', { name: 'Ваш roadmap', exact: true })).toBeVisible();
      await page.goto('/#/admin');
      const review = page.getByRole('region', { name: 'Ручная проверка вакансий', exact: true });
      await expect(review.locator('.vacancy-review-row')).toHaveCount(initial.items.length);
      await expect(review.locator('.vacancy-metrics')).toContainText(`Вакансий: ${initial.vacancies}`);
      await expect(review.locator('.vacancy-metrics')).toContainText(`${initial.unrecognized} из ${initial.vacancies}`);
      const job = initial.items[0];
      await review.getByLabel('Поиск вакансии', { exact: true }).fill(job.id);
      const row = review.locator('.vacancy-review-row').filter({ hasText: `ID: ${job.id} ·` });
      await expect(row.getByRole('heading', { name: job.title, exact: true })).toBeVisible();
      await row.getByRole('button', { name: 'Изменить пометки' }).click();
      const dialog = page.getByRole('dialog', { name: 'Пометки вакансии' });
      await expect(dialog.getByLabel('Требует ручной проверки', { exact: true })).toBeChecked({ checked: job.needsReview });
      await expect(dialog.getByLabel('Исключить из расчёта', { exact: true })).toBeChecked({ checked: job.excluded });
      // Edit and cancel: exercising the form must not silently persist changes.
      await dialog.getByLabel('Требует ручной проверки', { exact: true }).click();
      await dialog.getByRole('button', { name: 'Закрыть', exact: true }).click();
      expect(await read()).toEqual(initial);
      await page.setViewportSize({ width: 390, height: 844 });
      await review.scrollIntoViewIfNeeded();
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
      await page.screenshot({ path: '/tmp/skill-day-vacancy-review-live-mobile.png' });
    } finally { await remove(admin.client); }
  });
});
