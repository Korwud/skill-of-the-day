import { test, expect } from '@playwright/test';
import { readFile, writeFile } from 'node:fs/promises';
import { randomBytes } from 'node:crypto';
import { Client, mailLink } from '../../backend/Services/AuthService/tests/helpers.mjs';

const local = new URL('../../demo/.local/', import.meta.url);
test.describe('Customer demonstration on real data', () => {
  test.skip(!process.env.CUSTOMER_DEMO_INTEGRATION, 'Prepare demo/prepare.mjs first and enable CUSTOMER_DEMO_INTEGRATION=1');
  test('Registration, market selection, roadmap, learning, administrator exclusion and Aspire work together', async ({ browser }) => {
    test.setTimeout(120000);
    const saved = JSON.parse(await readFile(new URL('accounts.json', local), 'utf8'));
    const scenario = saved.prepared;
    const user = new Client(), admin = new Client(), registration = new Client();
    const context = await browser.newContext(), adminContext = await browser.newContext(), guestContext = await browser.newContext();
    const page = await context.newPage(), adminPage = await adminContext.newPage(), guest = await guestContext.newPage();
    const freshEmail = `customer-smoke-${randomBytes(6).toString('hex')}@example.test`, freshPassword = randomBytes(24).toString('base64url');
    let registered = false, originalFlags, savedFlagsRevision, changedFlags = false, traceId;
    const report = { checkedAt: new Date().toISOString(), scenarios: [], measurements: {} };
    const api = async (path, client, body, method = body === undefined ? 'GET' : 'PUT') => {
      const response = await page.request.fetch('/api/' + path, { method, headers: { Authorization: 'Bearer ' + client.token }, ...(body === undefined ? {} : { data: body }) });
      expect(response.status(), path).toBe(200);
      return response.json();
    };
    const profileSettings = (profile, skills = profile.skills) => ({ direction: profile.direction, level: profile.level, regions: profile.regions, skills, version: profile.version });
    const login = async (target, credentials) => {
      await target.getByLabel('Электронная почта', { exact: true }).fill(credentials.email);
      await target.getByLabel('Пароль', { exact: true }).fill(credentials.password);
      await target.getByRole('button', { name: 'Войти', exact: true }).click();
    };
    const receivePlan = (target, route = '/plan?') => target.waitForResponse(response => response.url().includes('/api/recommendations' + route) && response.request().method() === (route.startsWith('/recalculate') ? 'POST' : 'GET'));
    try {
      await user.login(saved.accounts.user.email, saved.accounts.user.password);
      await admin.login(saved.accounts.admin.email, saved.accounts.admin.password);
      const initialProfile = await api('profile/me', user);
      expect(initialProfile.skills).toEqual(scenario.skills);
      const initialPlan = await api(`recommendations/plan?profileVersion=${initialProfile.version}`, user);
      expect(initialPlan.total).toBe(scenario.total); expect(initialPlan.covered).toBe(scenario.before);

      await test.step('Register through the market link and preserve the selected skill', async () => {
        await guest.goto('/#/market');
        await guest.locator('.ranking-row').filter({ has: guest.getByText(scenario.nextSkill.name, { exact: true }) }).getByRole('link', { name: 'Учесть в плане ↗' }).click();
        await expect(guest.getByRole('heading', { name: 'С возвращением', exact: true })).toBeVisible();
        await guest.getByRole('link', { name: 'Регистрация', exact: true }).click();
        await expect(guest.getByRole('heading', { name: 'Создайте профиль', exact: true })).toBeVisible();
        await guest.getByLabel('Электронная почта', { exact: true }).fill(freshEmail);
        await guest.getByLabel('Пароль', { exact: true }).fill(freshPassword);
        await guest.getByLabel('Повторите пароль', { exact: true }).fill(freshPassword);
        const registeredResponse = guest.waitForResponse(response => response.url().endsWith('/api/auth/register'));
        await guest.getByRole('button', { name: 'Зарегистрироваться', exact: true }).click();
        expect((await registeredResponse).status()).toBe(202); registered = true;
        const policy = await guest.request.get('/api/auth/config').then(response => response.json());
        if (policy.requireConfirmedEmail) {
          await registration.call('/confirm-email', await mailLink(freshEmail, 'confirm-email'), { expected: 204 });
          await guest.getByRole('link', { name: 'Вход', exact: true }).click();
        } else await guest.getByRole('link', { name: 'Перейти ко входу', exact: true }).click();
        await expect(guest.getByRole('heading', { name: 'С возвращением', exact: true })).toBeVisible();
        await login(guest, { email: freshEmail, password: freshPassword });
        await expect(guest.getByRole('region', { name: 'Выбранный навык из статистики' })).toContainText(scenario.nextSkill.name);
        await expect(guest.getByLabel(scenario.nextSkill.name, { exact: true })).not.toBeChecked();
        report.scenarios.push('registration-and-return-to-selection');
      });

      await test.step('Open the prepared profile from the public ranking and build its plan', async () => {
        await page.goto('/#/market');
        await page.locator('.region-picker summary').click();
        await page.getByLabel('Поиск региона').fill('Москва');
        await page.getByLabel('Москва', { exact: true }).check();
        await page.keyboard.press('Escape');
        await page.locator('.ranking-row').filter({ has: page.getByText(scenario.nextSkill.name, { exact: true }) }).getByRole('link', { name: 'Учесть в плане ↗' }).click();
        await expect(page.getByRole('heading', { name: 'С возвращением', exact: true })).toBeVisible();
        await login(page, saved.accounts.user);
        await expect(page.getByRole('region', { name: 'Выбранный навык из статистики' })).toContainText(scenario.nextSkill.name);
        await expect(page.getByLabel(scenario.nextSkill.name, { exact: true })).not.toBeChecked();
        const calculated = receivePlan(page);
        await page.getByRole('button', { name: 'Сохранить изменения', exact: true }).click();
        expect((await calculated).status()).toBe(200);
        await expect(page.getByRole('region', { name: 'Навык из публичной статистики' })).toContainText(scenario.nextSkill.name);
        await expect(page.locator('.metrics')).toContainText(`Охват · ${scenario.before} из ${scenario.total}`);
        report.scenarios.push('public-ranking-to-personal-plan');
      });

      await test.step('Switch views, select a deficit layer and return to the whole slice', async () => {
        await page.getByRole('tab', { name: 'Таблица', exact: true }).click();
        await expect(page.locator('.plan-table-row').first()).toBeVisible();
        await page.getByRole('tab', { name: 'Граф', exact: true }).click();
        const layer = initialPlan.layers.find(item => item.layer === 1);
        expect(layer).toBeDefined();
        let response = receivePlan(page);
        await page.getByRole('button', { name: `Слой 1 · ${layer.count}`, exact: true }).click();
        const filtered = await (await response).json(); expect(filtered.selectedLayer).toBe(1); expect(filtered.total).toBe(layer.count);
        response = receivePlan(page);
        await page.getByRole('button', { name: `Все · ${scenario.total}`, exact: true }).click();
        expect((await (await response).json()).total).toBe(scenario.total);
        report.scenarios.push('graph-table-and-deficit-layer');
      });

      await test.step('Read real evidence, learn the selected skill and verify increased coverage', async () => {
        await page.getByRole('button', { name: 'Показать карточку навыка', exact: true }).click();
        const dialog = page.getByRole('dialog', { name: 'Навык в вашем плане' });
        await expect(dialog.locator('.vacancy-example')).toHaveCount(scenario.gain);
        await expect(dialog.getByRole('link', { name: 'Открыть ↗' }).first()).toHaveAttribute('href', /^https:\/\//);
        const learned = receivePlan(page);
        await dialog.getByLabel('Отметить навык изученным', { exact: true }).click();
        const after = await (await learned).json(); expect(after.covered).toBe(scenario.after);
        await expect(page.locator('.metrics')).toContainText(`Охват · ${scenario.after} из ${scenario.total}`);
        await dialog.getByRole('button', { name: 'Закрыть', exact: true }).click();
        report.measurements = { total: scenario.total, before: scenario.before, afterLearning: after.covered, gain: scenario.gain, evidenceId: scenario.evidence.id };
        await page.screenshot({ path: new URL('roadmap-desktop.png', local).pathname, fullPage: true });
        await page.setViewportSize({ width: 390, height: 844 });
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
        await page.screenshot({ path: new URL('roadmap-mobile.png', local).pathname, fullPage: true });
        await page.setViewportSize({ width: 1440, height: 900 });
        report.scenarios.push('vacancy-evidence-and-learned-skill');
      });

      await test.step('Exclude an evidence vacancy in Admin and verify both calculations', async () => {
        const before = await api('vacancies/admin/reviews?query=' + scenario.evidence.id, admin);
        originalFlags = before.items.find(job => job.id === scenario.evidence.id);
        expect(originalFlags).toBeDefined(); expect(originalFlags.excluded).toBe(false);
        const beforeMarket = await api('market/statistics?direction=analyst&region=' + encodeURIComponent('Москва'), user);
        await adminPage.goto('/#/admin');
        await expect(adminPage.getByRole('heading', { name: 'С возвращением', exact: true })).toBeVisible();
        await login(adminPage, saved.accounts.admin);
        const review = adminPage.getByRole('region', { name: 'Ручная проверка вакансий', exact: true });
        await review.getByLabel('Поиск вакансии', { exact: true }).fill(scenario.evidence.id);
        await review.locator('.vacancy-review-row').filter({ hasText: `ID: ${scenario.evidence.id} ·` }).getByRole('button', { name: 'Изменить пометки' }).click();
        const dialog = adminPage.getByRole('dialog', { name: 'Пометки вакансии' });
        await dialog.getByLabel('Требует ручной проверки', { exact: true }).check();
        await dialog.getByLabel('Исключить из расчёта', { exact: true }).check();
        const flags = adminPage.waitForResponse(response => response.url().endsWith('/api/vacancies/admin/reviews/' + scenario.evidence.id) && response.request().method() === 'PUT');
        await dialog.getByRole('button', { name: 'Сохранить пометки', exact: true }).click();
        const response = await flags; expect(response.status()).toBe(200);
        savedFlagsRevision = (await response.json()).revision; changedFlags = true;
        await expect(dialog).toHaveCount(0);
        const recalculated = receivePlan(page, '/recalculate?');
        await page.getByRole('button', { name: 'Пересчитать план', exact: true }).click();
        const recalculation = await recalculated, result = await recalculation.json();
        traceId = recalculation.headers()['x-trace-id'];
        expect(result.total).toBe(scenario.total-1); expect(result.covered).toBe(scenario.after-1);
        const afterMarket = await api('market/statistics?direction=analyst&region=' + encodeURIComponent('Москва'), user);
        expect(afterMarket.total).toBe(beforeMarket.total-1);
        report.measurements.afterExclusion = result.covered;
        report.scenarios.push('admin-exclusion-changes-plan-and-public-statistics');
      });

      await test.step('Find the calculation trace spanning the actual services in Aspire', async () => {
        expect(traceId).toMatch(/^[a-f0-9]{32}$/);
        await expect.poll(async () => {
          const response = await page.request.get('http://127.0.0.1:18888/api/telemetry/traces/' + traceId);
          if (!response.ok()) return [];
          const trace = await response.json();
          return [...new Set(trace.data.resourceSpans.map(resource => resource.resource.attributes.find(attribute => attribute.key === 'service.name')?.value?.stringValue))];
        }, { timeout: 15000 }).toEqual(expect.arrayContaining(['api-gateway','recommendation-service','profile-service','auth-service','skill-service','vacancy-service']));
        report.traceId = traceId; report.traceUrl = 'http://127.0.0.1:18888/traces/detail/' + traceId;
        report.scenarios.push('aspire-distributed-trace');
      });
    } finally {
      try {
        if (changedFlags) {
          const current = (await api('vacancies/admin/reviews?query=' + scenario.evidence.id, admin)).items.find(job => job.id === scenario.evidence.id);
          expect(current.revision, 'Do not overwrite another administrator during restoration').toBe(savedFlagsRevision);
          await api('vacancies/admin/reviews/' + scenario.evidence.id, admin,
            { needsReview: originalFlags.needsReview, excluded: originalFlags.excluded, revision: current.revision });
        }
        if (user.token) {
          const current = await api('profile/me', user);
          await api('profile/me', user, { ...profileSettings(current, scenario.skills), direction: scenario.direction, level: scenario.level, regions: scenario.regions });
          const profile = await api('profile/me', user), restored = await api(`recommendations/plan?profileVersion=${profile.version}`, user);
          expect(restored.covered).toBe(scenario.before); expect(restored.total).toBe(scenario.total);
          report.startingStateRestored = true;
        }
      } finally {
        await writeFile(new URL('check-results.json', local), JSON.stringify(report,null,2)+'\n', { mode: 0o600 });
        if (registered) {
          await registration.login(freshEmail,freshPassword);
          await registration.call('/account', { currentPassword: freshPassword }, { method: 'DELETE', auth: true, expected: 204 });
        }
        for (const client of [user,admin]) if (client.token) await client.call('/logout', undefined, { expected: 204 });
        await context.close(); await adminContext.close(); await guestContext.close();
      }
    }
  });
});
