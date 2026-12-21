import { test, expect } from "@playwright/test";
import { account, password } from "../../backend/Services/AuthService/tests/helpers.mjs";

test.describe("Real RecommendationService through Gateway", () => {
  test.skip(!process.env.RECOMMENDATION_INTEGRATION, "Run with RECOMMENDATION_INTEGRATION=1 against Docker Compose");
  test("The browser uses server plans and statistics, including the state before the first collection", async ({ page }) => {
    const { client, email } = await account();
    try {
      const saved = await page.request.put("/api/profile/me", { headers: { Authorization: `Bearer ${client.token}` }, data: {
        direction: "analyst", level: "all", regions: [], skills: ["Анализ требований", "Моделирование данных", "UML"], version: 0 } });
      expect(saved.status()).toBe(200);
      const profile = await saved.json();
      await page.goto("/#/login");
      await page.getByLabel("Электронная почта", { exact: true }).fill(email);
      await page.getByLabel("Пароль", { exact: true }).fill(password);
      const received = page.waitForResponse(response => response.url().includes('/api/recommendations/plan?'));
      await page.getByRole("button", { name: "Войти", exact: true }).click();
      const response = await received;
      expect([200, 503]).toContain(response.status());
      const data = await response.json();
      if (response.status() === 503) {
        await expect(page.getByRole('alert')).toContainText(data.title);
        await expect(page.locator('.roadmap-step')).toHaveCount(0);
        await expect(page.getByText('Ваш профиль и изученные навыки сохранены.', { exact: false })).toBeVisible();
        const retried = page.waitForResponse(r => r.url().includes('/api/recommendations/recalculate?'));
        await page.getByRole('button', { name: 'Повторить расчёт', exact: true }).click();
        expect([200, 503]).toContain((await retried).status());
      } else {
        expect(data.source).toBe('vacancy-service'); expect(data.profileVersion).toBe(profile.version);
        await expect(page.locator('.metrics')).toContainText(`Охват · ${data.covered} из ${data.total}`);
        await expect(page.locator('.scope-line')).toContainText(new Date(data.snapshotDate).toLocaleDateString('ru-RU', { timeZone: 'UTC' }));
        await expect(page.getByText('Рекомендации рассчитаны по демонстрационному срезу вакансий.', { exact: false })).toHaveCount(0);
        await page.getByRole('tab', { name: 'Таблица', exact: true }).click();
        await expect(page.locator('.plan-table-row')).toHaveCount(data.steps.length);
        await page.getByRole('tab', { name: 'Граф', exact: true }).click();
        const recalculated = page.waitForResponse(r => r.url().includes('/api/recommendations/recalculate?'));
        await page.getByRole('button', { name: 'Пересчитать план', exact: true }).click();
        expect((await recalculated).status()).toBe(200);
      }
      const statistics = page.waitForResponse(r => r.url().includes('/api/market/statistics?'));
      await page.goto('/#/market');
      const market = await statistics;
      expect([200, 503]).toContain(market.status());
      const marketData = await market.json();
      if (market.status() === 503) {
        await expect(page.getByRole('alert')).toContainText(marketData.title);
        await expect(page.locator('.ranking-row')).toHaveCount(0);
        await expect(page.locator('.chart-bar')).toHaveCount(0);
      } else {
        expect(marketData.source).toBe('vacancy-service');
        await expect(page.locator('.market-summary')).toContainText(`Вакансий: ${marketData.total}`);
        await expect(page.locator('.ranking-row')).toHaveCount(marketData.ranking.length);
      }
      for (const width of [1440, 390]) {
        await page.setViewportSize({ width, height: 900 });
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
      }
      await page.screenshot({ path: '/tmp/skill-day-market-live-mobile.png', fullPage: true });
      const persisted = await page.request.get('/api/profile/me', { headers: { Authorization: `Bearer ${client.token}` } });
      expect((await persisted.json()).skills).toEqual(profile.skills);
    } finally { await client.call("/account", { currentPassword: password }, { method: "DELETE", auth: true, expected: 204 }); }
  });
});
