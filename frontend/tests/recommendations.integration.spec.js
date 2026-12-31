import { test, expect } from "@playwright/test";
import { account, password } from "../../backend/Services/AuthService/tests/helpers.mjs";

test.describe("Real RecommendationService through Gateway", () => {
  test.skip(!process.env.RECOMMENDATION_INTEGRATION, "Run with RECOMMENDATION_INTEGRATION=1 against Docker Compose");
  test("Skills from real vacancies can be learned and unlearned regardless of catalogue direction", async ({ page }) => {
    const { client, email } = await account();
    const headers = { Authorization: `Bearer ${client.token}` };
    const get = async path => {
      const response = await page.request.get(path, { headers });
      expect(response.status()).toBe(200);
      return response.json();
    };
    const save = async data => {
      const { direction, level, regions, skills, version } = data;
      const response = await page.request.put("/api/profile/me", { headers, data: { direction, level, regions, skills, version } });
      expect(response.status()).toBe(200);
      return response.json();
    };
    try {
      const catalog = await get("/api/skills/catalog");
      let profile = await save({ direction: "analyst", level: "all", regions: [], skills: [], version: 0 });
      const response = await page.request.get(`/api/recommendations/plan?profileVersion=${profile.version}`, { headers });
      if (process.env.REQUIRE_COLLECTED_DATA !== "1" && response.status() === 503) {
        test.skip(true, "A completed vacancy slice is required for the membership scenario");
      }
      expect(response.status()).toBe(200);
      const initial = await response.json();
      const requested = new Set(initial.jobs.flatMap(job => job.required));
      const candidate = catalog.skills.find(skill => !skill.directions.includes(profile.direction) && requested.has(skill.name));
      expect(candidate, "The real slice must contain a skill outside its curated catalogue direction").toBeDefined();
      const profileCatalog = await get("/api/profile/catalog");
      expect(profileCatalog.skills).toContain(candidate.name);
      expect(profileCatalog.directions.analyst).not.toContain(candidate.name);
      await page.goto("/#/login");
      await page.getByLabel("Электронная почта", { exact: true }).fill(email);
      await page.getByLabel("Пароль", { exact: true }).fill(password);
      await page.getByRole("button", { name: "Войти", exact: true }).click();
      await expect(page.getByRole("heading", { name: "Ваш roadmap", exact: true })).toBeVisible();
      await page.goto("/#/profile?tab=skills");
      // Initial pages are bounded; search must still reach a real skill from
      // the full catalogue, including skills outside the curated direction.
      const rendered = await page.locator('.profile-skill-row input[type="checkbox"]').count();
      expect(rendered).toBeGreaterThan(0);
      expect(rendered).toBeLessThanOrEqual(Math.min(60, catalog.skills.length));
      const other = page.getByRole("group", { name: "Другие навыки справочника", exact: true });
      await other.getByRole("searchbox").fill(candidate.name);
      await other.getByLabel(candidate.name, { exact: true }).check();
      await page.getByRole("button", { name: "Сохранить изменения", exact: true }).click();
      await expect(page.getByRole("status")).toContainText("сохранены на сервере");
      await page.reload();
      await expect(page.getByLabel(candidate.name, { exact: true })).toBeChecked();
      profile = await get("/api/profile/me");
      expect(profile.skills).toEqual([candidate.name]);
      const changed = await get(`/api/recommendations/plan?profileVersion=${profile.version}`);
      expect(changed.noSkills).toBe(false);
      expect(changed.covered).toBe(initial.jobs.filter(job => job.required.every(skill => skill === candidate.name)).length);
      expect(changed.steps.flatMap(step => step.skills)).not.toContain(candidate.name);
      // All canonical skills demanded by this slice can be saved together,
      // and the server independently verifies complete coverage.
      profile = await save({ ...profile, skills: [...requested] });
      const complete = await get(`/api/recommendations/plan?profileVersion=${profile.version}`);
      expect(complete.covered).toBe(complete.total);
      expect(complete.steps).toEqual([]);
      await page.reload();
      // Only a page of selected skills is rendered; the server remains the
      // authority for all saved choices, including those outside that page.
      expect((await get("/api/profile/me")).skills.sort()).toEqual([...requested].sort());
      await other.getByRole("searchbox").fill(candidate.name);
      await expect(other.getByLabel(candidate.name, { exact: true })).toBeChecked();
      await page.getByLabel(candidate.name, { exact: true }).uncheck();
      await page.getByRole("button", { name: "Сохранить изменения", exact: true }).click();
      await expect(page.getByRole("status")).toContainText("сохранены на сервере");
      profile = await get("/api/profile/me");
      const unlearned = await get(`/api/recommendations/plan?profileVersion=${profile.version}`);
      expect(unlearned.covered).toBe(initial.jobs.filter(job => !job.required.includes(candidate.name)).length);
      expect(unlearned.covered).toBeLessThan(complete.covered);
      await page.setViewportSize({ width: 390, height: 900 });
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
      await page.screenshot({ path: "/tmp/skill-day-membership-live-profile-mobile.png", fullPage: true });
    } finally { await client.call("/account", { currentPassword: password }, { method: "DELETE", auth: true, expected: 204 }); }
  });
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
      const requireCollectedData = process.env.REQUIRE_COLLECTED_DATA === "1";
      expect(requireCollectedData ? [200] : [200, 503]).toContain(response.status());
      const data = await response.json();
      if (requireCollectedData) {
        expect(data.total).toBeGreaterThan(0);
        expect(data.steps.length).toBeGreaterThan(0);
        expect(data.jobs).toHaveLength(data.total);
      }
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
        await expect(page.locator('.plan-table-row')).toHaveCount(data.basicSkills.length + data.steps.reduce((count, step) => count + step.skills.length, 0));
        await page.getByRole('tab', { name: 'Граф', exact: true }).click();
        const metric = data.steps.flatMap(step => step.metrics).find(item => item.gain > 0);
        if (requireCollectedData) expect(metric).toBeDefined();
        if (metric) {
          await page.getByRole('button', { name: metric.skill, exact: true }).click();
          const dialog = page.getByRole('dialog', { name: 'Навык в вашем плане' });
          await expect(dialog).toBeVisible();
          while (await dialog.getByRole('button', { name: /^Показать ещё вакансии/ }).count())
            await dialog.getByRole('button', { name: /^Показать ещё вакансии/ }).click();
          await expect(dialog.locator('.vacancy-example')).toHaveCount(metric.gain);
          const jobs = data.jobs.filter(job => metric.basisIds.includes(job.id));
          expect(jobs).toHaveLength(metric.gain);
          // Real vacancies can share a title. Match each row in the API order,
          // then check its title and URL together instead of assuming unique titles.
          for (const [index, job] of jobs.entries()) {
            const vacancy = dialog.locator('.vacancy-example').nth(index);
            await expect(vacancy.getByText(job.title, { exact: true })).toBeVisible();
            if (job.url) {
              await expect(vacancy.getByRole('link', { name: 'Открыть ↗' })).toHaveAttribute('href', job.url);
            }
          }
          await dialog.getByRole('button', { name: 'Закрыть', exact: true }).click();
        }
        const recalculate = page.getByRole('button', { name: 'Пересчитать план', exact: true });
        if (data.total === 0) {
          await expect(recalculate).toBeDisabled();
          await expect(page.getByRole('heading', { name: 'Вакансий нет', exact: true })).toBeVisible();
          expect(data.covered).toBe(0);
          expect(data.steps).toEqual([]);
          if (data.excludedVacancies > 0) {
            await expect(page.getByText(`Исключено из расчёта: ${data.excludedVacancies}`, { exact: false })).toBeVisible();
          }
        } else {
          const recalculated = page.waitForResponse(r => r.url().includes('/api/recommendations/recalculate?'));
          await recalculate.click();
          expect((await recalculated).status()).toBe(200);
        }
      }
      const statistics = page.waitForResponse(r => r.url().includes('/api/market/statistics?'));
      await page.goto('/#/market');
      const market = await statistics;
      expect(requireCollectedData ? [200] : [200, 503]).toContain(market.status());
      const marketData = await market.json();
      if (requireCollectedData) {
        expect(marketData.total).toBeGreaterThan(0);
        expect(marketData.ranking.length).toBeGreaterThan(0);
      }
      if (market.status() === 503) {
        await expect(page.getByRole('alert')).toContainText(marketData.title);
        await expect(page.locator('.ranking-row')).toHaveCount(0);
        await expect(page.locator('.chart-bar')).toHaveCount(0);
      } else {
        expect(marketData.source).toBe('vacancy-service');
        await expect(page.locator('.market-summary')).toContainText(`Вакансий: ${marketData.total}`);
        await expect(page.locator('.ranking-row')).toHaveCount(marketData.ranking.length);
        if (marketData.classifierVersion === 'hh-key-skills-v1') {
          await expect(page.getByLabel('Тип требования', { exact: true })).toHaveCount(0);
          await expect(page.locator('.requirement-legend')).toContainText('Расчёт по списку ключевых навыков HH');
          expect(marketData.ranking.every(item => item.category === 'required')).toBe(true);
        }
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
