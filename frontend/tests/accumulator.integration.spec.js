import { test, expect } from '@playwright/test';
import { randomBytes } from 'node:crypto';
import { administrator, remove, sql, skills } from '../../backend/Services/SkillService/tests/helpers.mjs';
import { password } from '../../backend/Services/AuthService/tests/helpers.mjs';

test.describe('Real accumulator through Gateway', () => {
  test.skip(!process.env.ACCUMULATOR_INTEGRATION, 'Run with ACCUMULATOR_INTEGRATION=1 against Docker Compose');
  test('Create, link and reject survive reload; only uniquely owned fixtures are cleaned up', async ({ page }) => {
    const prefix = 'review-test-' + randomBytes(6).toString('hex') + '-';
    const code = prefix + 'skill', name = 'Тестовый навык ' + prefix;
    const admin = await administrator();
    try {
      sql(`WITH ingestion AS (
        INSERT INTO skill.vacancy_ingestions(snapshot,direction,vacancy_id,resolution)
        VALUES (gen_random_uuid(),'analyst','${prefix}job','{}') RETURNING id
      ), terms AS (
        INSERT INTO skill.unrecognized_terms(normalized,term)
        SELECT upper('${prefix}'||suffix),'${prefix}'||suffix FROM unnest(ARRAY['create','link','reject']) suffix RETURNING id
      ) INSERT INTO skill.unrecognized_occurrences(ingestion_id,term_id) SELECT ingestion.id,terms.id FROM ingestion CROSS JOIN terms;`);
      await page.goto('/#/login');
      await page.getByLabel('Электронная почта', { exact: true }).fill(admin.email);
      await page.getByLabel('Пароль', { exact: true }).fill(password);
      await page.getByRole('button', { name: 'Войти', exact: true }).click();
      await expect(page.getByRole('heading', { name: 'Ваш roadmap', exact: true })).toBeVisible();
      await page.goto('/#/admin');
      await page.getByLabel('Поиск необработанной записи').fill(prefix);
      await expect(page.locator('.raw-row')).toHaveCount(3);
      const row = suffix => page.locator('.raw-row').filter({ hasText: prefix + suffix });
      await row('create').getByRole('button', { name: 'Создать навык', exact: true }).click();
      let dialog = page.getByRole('dialog');
      await dialog.getByLabel('Канонический навык', { exact: true }).fill(name);
      await dialog.getByLabel('Постоянный код навыка').fill(code);
      await dialog.getByRole('button', { name: 'Сохранить', exact: true }).click();
      await expect(page.locator('.raw-row')).toHaveCount(2);
      await row('link').getByRole('button', { name: 'Связать с навыком', exact: true }).click();
      dialog = page.getByRole('dialog');
      await dialog.getByLabel('Канонический навык', { exact: true }).selectOption('sql');
      await dialog.getByRole('button', { name: 'Сохранить', exact: true }).click();
      await expect(page.locator('.raw-row')).toHaveCount(1);
      await row('reject').getByRole('button', { name: 'Отклонить', exact: true }).click();
      dialog = page.getByRole('dialog');
      await dialog.getByLabel('Причина отклонения').fill('Проверка отклонения');
      await dialog.getByRole('button', { name: 'Отклонить', exact: true }).click();
      await expect(page.locator('.raw-row')).toHaveCount(0);
      await page.reload();
      await page.getByLabel('Поиск необработанной записи').fill(prefix);
      await expect(page.locator('.raw-row')).toHaveCount(0);
      await page.getByLabel('Статус записи').selectOption('all');
      await expect(page.locator('.raw-row')).toHaveCount(3);
      await expect(row('create')).toContainText('Навык создан');
      await expect(row('link')).toContainText('Связано с навыком');
      await expect(row('reject')).toContainText('Проверка отклонения');
      const stored = (await skills(admin.client, '/admin/unrecognized?query=' + prefix + '&status=all')).json;
      expect(stored.items.map(item => item.status).sort()).toEqual(['created', 'linked', 'rejected']);
      const catalog = (await skills(null, '/catalog')).json;
      expect(catalog.skills.find(skill => skill.code === code).synonyms).toContain(prefix + 'create');
      expect(catalog.skills.find(skill => skill.code === 'sql').synonyms).toContain(prefix + 'link');
      await page.screenshot({ path: '/tmp/skill-day-accumulator-live-desktop.png', fullPage: true });
      await page.setViewportSize({ width: 390, height: 844 });
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
      await page.screenshot({ path: '/tmp/skill-day-accumulator-live-mobile.png', fullPage: true });
    } finally {
      // Never restore a whole old catalogue: remove only this test's terms, alias and skill.
      sql(`BEGIN; SELECT pg_advisory_xact_lock(72619112501);
        DELETE FROM skill.unrecognized_occurrences WHERE term_id IN (SELECT id FROM skill.unrecognized_terms WHERE normalized LIKE upper('${prefix}')||'%');
        DELETE FROM skill.unrecognized_terms WHERE normalized LIKE upper('${prefix}')||'%';
        DELETE FROM skill.vacancy_ingestions WHERE vacancy_id='${prefix}job';
        DELETE FROM skill.skill_synonyms WHERE synonym='${prefix}link';
        DELETE FROM skill.skills WHERE code='${code}';
        UPDATE skill.catalog_state SET version=version+1 WHERE id=1;
        DELETE FROM skill.catalog_imports WHERE actor_id='${admin.id}'; COMMIT;`);
      await remove(admin.client);
    }
  });
});
