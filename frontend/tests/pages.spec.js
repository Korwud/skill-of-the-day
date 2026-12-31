import { test, expect } from "@playwright/test";
import { demoProfile, seedProfile, basicSkills } from "../src/data.js";
import { planFixture } from "./helpers/recommendations.js";
import { marketFixture } from "./helpers/market.js";
import { readFileSync } from "node:fs";
const catalogFixture = JSON.parse(readFileSync(new URL("../../backend/Services/SkillService/catalog.example.json", import.meta.url), "utf8"));

const serverProfiles = new WeakMap();
const serverCollections = new WeakMap();
async function selectRegion(page, name) {
  await page.locator('.region-picker summary').click();
  await page.getByLabel('Поиск региона').fill(name);
  await page.getByLabel(name, { exact: true }).check();
  await page.keyboard.press('Escape');
}

test.beforeEach(async ({ page }) => {
  const collection = { scheduled: true, intervalDays: 5, retryMinutes: 15, checkedAt: '2026-12-25T10:00:00Z',
    lastSuccessfulAt: '2026-12-23T08:00:00Z', nextRunAt: '2026-12-28T08:00:00Z', active: null,
    history: [], snapshots: [], sourceAvailable: true };
  serverCollections.set(page, collection);
  await page.route('**/api/collection/admin/**', route => {
    if (route.request().method() === 'POST') {
      collection.active = { id: '00000000-0000-4000-8000-000000000001', status: 'queued', trigger: 'manual', createdAt: collection.checkedAt,
        published: null, failed: null, error: null };
      collection.history = [collection.active]; collection.nextRunAt = null;
      return route.fulfill({ status: 202, json: collection.active });
    }
    return route.fulfill({ json: collection });
  });
  let catalog = { ...catalogFixture, version: 1, skills: [...catalogFixture.skills] };
  const queue = [
    { id: 1, term: "Postgre SQL", count: 42 }, { id: 2, term: "RESTful", count: 32 },
    { id: 3, term: "gRPC", count: 18 }, { id: 4, term: "team player", count: 9 },
  ].map(item => ({ ...item, directions: ["analyst"], status: "pending", revision: 0,
    firstSeenAt: "2026-12-20T08:00:00Z", lastSeenAt: "2026-12-23T08:00:00Z", reviewedAt: null, reason: null }));
  await page.route("**/api/skills/admin/unrecognized**", async route => {
    const url = new URL(route.request().url()), body = route.request().method() === "POST" ? route.request().postDataJSON() : null;
    if (body) {
      const [, id, action] = url.pathname.match(/unrecognized\/(\d+)\/(create|link|reject)/);
      const item = queue.find(item => item.id === Number(id));
      if (item.status !== "pending" || body.revision !== item.revision)
        return route.fulfill({ status: 409, json: { title: "Запись уже обработана. Обновите накопитель." } });
      item.status = { create: "created", link: "linked", reject: "rejected" }[action]; item.revision++;
      item.reviewedAt = "2026-12-23T09:00:00Z"; item.reason = body.reason || null;
      if (action !== "reject") {
        const skill = action === "create" ? body.skill : catalog.skills.find(skill => skill.code === body.skillCode);
        item.skillCode = skill.code; item.skillName = skill.name;
        if (action === "create") catalog.skills.push(skill);
        catalog.version++;
      }
      return route.fulfill({ status: 200, json: { id: item.id, status: item.status, revision: item.revision, catalogVersion: catalog.version, skillCode: item.skillCode } });
    }
    const status = url.searchParams.get("status"), query = url.searchParams.get("query").toLowerCase();
    const scoped = queue.filter(item => item.term.toLowerCase().includes(query));
    const items = scoped.filter(item => status === "all" || item.status === status);
    return route.fulfill({ status: 200, json: { items, total: items.length, pending: scoped.filter(item => item.status === "pending").length,
      processed: scoped.filter(item => item.status !== "pending").length, known: 0, occurrences: items.reduce((sum, item) => sum + item.count, 0),
      page: 1, pageSize: 25, catalogVersion: catalog.version } });
  });
  await page.route("**/api/market/statistics?**", route => route.fulfill({ status: 200, json: marketFixture(new URL(route.request().url()).searchParams) }));
  await page.route("**/api/market/regions", route => route.fulfill({ status: 200, json: { schemaVersion: 1, version: 1, regions: [
    { id: "113", name: "Россия", parentId: null, ancestors: [], path: ["Россия"] },
    ...[["1", "Москва"], ["2", "Санкт-Петербург"], ["3", "Екатеринбург"], ["22", "Владивосток"]].map(([id, name]) =>
      ({ id, name, parentId: "113", ancestors: ["113"], path: ["Россия", name] }))
  ] } }));
  await page.route("**/api/skills/catalog", route => route.fulfill({ status: 200, json: catalog }));
  const reviewedJobs = [
    { id: "hh-1", title: "Системный аналитик API", required: ["sql"], structureRecognized: true, directions: ["analyst"] },
    { id: "hh-2", title: "Тестировщик API", required: [], structureRecognized: false, directions: ["qa"] },
  ].map(job => ({ ...job, url: "https://hh.ru/vacancy/123", snapshotDate: "2026-12-23T08:00:00Z", desired: [], mentioned: [],
    needsReview: false, excluded: false, revision: 0, updatedAt: null }));
  await page.route("**/api/vacancies/admin/reviews**", route => {
    const url = new URL(route.request().url()), params = url.searchParams;
    if (route.request().method() === "PUT") {
      const job = reviewedJobs.find(job => job.id === url.pathname.split("/").at(-1)), body = route.request().postDataJSON();
      if (body.revision !== job.revision) return route.fulfill({ status: 409, json: { title: "Пометки изменены другим администратором." } });
      Object.assign(job, body, { revision: job.revision + 1, updatedAt: "2026-12-23T09:00:00Z" });
      return route.fulfill({ status: 200, json: job });
    }
    const scope = reviewedJobs.filter(job => (params.get("direction") === "all" || job.directions.includes(params.get("direction"))) &&
      (job.title.toLowerCase().includes(params.get("query").toLowerCase()) || job.id.includes(params.get("query"))));
    const items = scope.filter(job => params.get("status") === "all" || params.get("status") === "review" && job.needsReview ||
      params.get("status") === "excluded" && job.excluded || params.get("status") === "unrecognized" && !job.structureRecognized);
    return route.fulfill({ status: 200, json: { page: 1, pageSize: 25, total: items.length, vacancies: scope.length, snapshotCount: 2,
      needsReview: scope.filter(job => job.needsReview).length, excluded: scope.filter(job => job.excluded).length,
      unrecognized: scope.filter(job => !job.structureRecognized).length, items } });
  });
  const state = { profile: null };
  serverProfiles.set(page, state);
  await page.route("**/api/recommendations/**", route => {
    const params = new URL(route.request().url()).searchParams;
    const layer = params.has("layer") ? Number(params.get("layer")) : null;
    if (params.has("profileVersion") && Number(params.get("profileVersion")) !== (state.profile?.version || 0))
      return route.fulfill({ status: 409, json: { title: "Профиль изменён на другом устройстве. Загрузите актуальный профиль и повторите расчёт." } });
    return route.fulfill({ status: 200, json: planFixture(state.profile || seedProfile, catalogFixture, layer, state.jobs) });
  });
  await page.route("**/api/profile/**", async (route) => {
    if (route.request().method() === "PUT") {
      const value = route.request().postDataJSON();
      if (value.version !== (state.profile?.version || 0))
        return route.fulfill({ status: 409, json: { title: "Профиль изменён на другом устройстве." } });
      state.profile = { ...value, userId: "browser-test-user", version: value.version + 1 };
    }
    return route.fulfill({ status: 200, json: state.profile || { ...seedProfile, userId: "browser-test-user", version: 0 } });
  });
  let user = {
    id: "browser-test-user",
    email: "alex@example.test",
    roles: ["User", "Admin"],
  };
  await page.route("**/api/auth/**", async (route) => {
    const path = new URL(route.request().url()).pathname;
    if (path.endsWith("/config"))
      return route.fulfill({ status: 200, json: { requireConfirmedEmail: true } });
    if (path.endsWith("/refresh") || path.endsWith("/login"))
      return route.fulfill({
        status: user ? 200 : 401,
        json: user
          ? { accessToken: "browser-test-token", expiresIn: 600, user }
          : { title: "Войдите заново" },
      });
    if (
      path.endsWith("/account") ||
      path.endsWith("/change-password") ||
      path.endsWith("/logout")
    ) {
      user = null;
      return route.fulfill({ status: 204 });
    }
    return route.fulfill({ status: 202 });
  });
});

async function partialProfile(page, overrides = {}) {
  serverProfiles.get(page).profile = { ...demoProfile, ...overrides, userId: "browser-test-user", version: 1 };
  await page.goto("/");
  await page.reload();
}
async function fits(page) {
  const overflow = await page.evaluate(() => ({
    width: innerWidth,
    scroll: document.documentElement.scrollWidth,
  }));
  expect(overflow.scroll, JSON.stringify(overflow)).toBeLessThanOrEqual(
    overflow.width,
  );
}

test("Public statistics report failures and retry without falling back to browser mocks", async ({ page }) => {
  let unavailable = true;
  await page.route("**/api/market/**", route => unavailable
    ? route.fulfill({ status: 503, json: { title: "Данные по этому направлению ещё не собраны." } }) : route.fallback());
  await page.goto("/#/market");
  await expect(page.getByRole("alert")).toContainText("ещё не собраны");
  await expect(page.locator(".ranking-row")).toHaveCount(0);
  await expect(page.locator(".market-summary")).toHaveCount(0);
  await expect(page.locator(".chart-bar")).toHaveCount(0);
  unavailable = false;
  await page.getByRole("button", { name: "Повторить загрузку", exact: true }).click();
  await expect(page.locator(".ranking-row").first()).toBeVisible();
  await expect(page.getByRole("alert")).toHaveCount(0);
});

test("One server snapshot shows no invented trend or growth", async ({ page }) => {
  await page.route("**/api/market/**", route => {
    const data = marketFixture(new URL(route.request().url()).searchParams);
    data.previousSnapshotDate = null; data.trends = data.trends.slice(-1);
    data.ranking = data.ranking.map(item => ({ ...item, delta: null }));
    return route.fulfill({ status: 200, json: data });
  });
  await page.goto("/#/market");
  await expect(page.locator(".ranking-row").first()).toContainText("Пока один срез");
  await expect(page.locator(".trends")).toContainText("хотя бы два завершённых среза");
  await expect(page.locator(".chart-bar")).toHaveCount(0);
});

test("Structured HH skills explain coverage without pretending to know requirement categories", async ({ page }) => {
  await page.route("**/api/market/**", route => {
    const data = marketFixture(new URL(route.request().url()).searchParams);
    data.classifierVersion = "hh-key-skills-v1";
    data.ranking = data.ranking.map(item => ({ ...item, category: "required" }));
    return route.fulfill({ status: 200, json: data });
  });
  await page.goto("/#/market");
  await expect(page.locator(".ranking-row").first()).toBeVisible();
  await expect(page.getByLabel("Тип требования", { exact: true })).toHaveCount(0);
  await expect(page.locator(".requirement-legend")).toContainText("HH не разделяет их на обязательные и желательные");
  await expect(page.locator(".ranking-row .tag").first()).toHaveText("Ключевой");
  await expect(page.locator(".ranking-row").first()).toContainText("Вакансий с навыком");
  await page.locator(".ranking-row .tag").first().getByRole("button").focus();
  await expect(page.getByRole("tooltip")).toContainText("Обязательность навыка по тексту вакансии не определяется");
});

test("Slow old statistics cannot replace results for the latest filters", async ({ page }) => {
  let release;
  const delayed = new Promise(resolve => { release = resolve; });
  let requested;
  const started = new Promise(resolve => { requested = resolve; });
  await page.route("**/api/market/**", async route => {
    const params = new URL(route.request().url()).searchParams;
    if (params.get('direction') === 'analyst') { requested(); await delayed; }
    return route.fulfill({ status: 200, json: marketFixture(params) }).catch(() => {});
  });
  await page.goto("/#/market"); await started;
  await page.getByLabel("Направление", { exact: true }).selectOption("csharp");
  await expect(page.locator(".ranking-row").first()).toContainText("C#");
  release();
  await expect(page.locator(".ranking-row").first()).toContainText("C#");
});

test("Catalog import rejects invalid roots and oversized files before sending them to the server", async ({ page }) => {
  await page.goto("/#/admin");
  const panel = page.locator(".catalog-import"), input = panel.locator('input[type="file"]');
  for (const value of ["null", "[]", "false"]) {
    await input.setInputFiles({ name: "invalid.json", mimeType: "application/json", buffer: Buffer.from(value) });
    await expect(panel.getByRole("alert")).toContainText("В корне JSON должен быть объект");
    await expect(panel.getByRole("button", { name: "Проверить файл" })).toBeDisabled();
  }
  await input.setInputFiles({ name: "too-big.json", mimeType: "application/json", buffer: Buffer.alloc(1024 * 1024 + 1, " ") });
  await expect(panel.getByRole("alert")).toContainText("не должен превышать 1 МБ");
  await expect(panel.getByRole("button", { name: "Импортировать справочник" })).toHaveCount(0);
});

test("An unavailable recommendation service shows a retry without substituting a local roadmap", async ({ page }) => {
  let failed = true;
  await page.route("**/api/recommendations/**", route => failed
    ? route.fulfill({ status: 503, json: { title: "Источник вакансий временно недоступен." } }) : route.fallback());
  await partialProfile(page);
  await page.goto("/#/plan");
  await expect(page.getByRole("alert")).toContainText("Источник вакансий временно недоступен");
  await expect(page.locator(".roadmap-step")).toHaveCount(0);
  failed = false;
  await page.getByRole("button", { name: "Повторить расчёт", exact: true }).click();
  await expect(page.locator(".metrics")).toContainText("Охват · 24 из 120");
});

test("A failed recalculation preserves the labelled previous result and can be retried", async ({ page }) => {
  let failed = true;
  await page.route("**/api/recommendations/recalculate**", route => failed
    ? route.fulfill({ status: 503, json: { title: "Источник вакансий временно недоступен." } }) : route.fallback());
  await partialProfile(page); await page.goto("/#/plan");
  await page.getByRole("button", { name: "Пересчитать план", exact: true }).click();
  await expect(page.getByRole("alert")).toContainText("Показан предыдущий результат");
  await expect(page.locator(".metrics")).toContainText("Охват · 24 из 120");
  await expect(page.locator(".plan-content")).toHaveAttribute("disabled", "");
  await expect(page.locator(".roadmap-step button").first()).toBeDisabled();
  failed = false;
  await page.getByRole("button", { name: "Повторить расчёт", exact: true }).click();
  await expect(page.getByRole("alert")).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Пересчитать план", exact: true })).toBeEnabled();
});

test("A changed server profile must be reloaded before recalculation", async ({ page }) => {
  await partialProfile(page); await page.goto("/#/plan");
  await expect(page.locator(".metrics")).toContainText("Охват · 24 из 120");
  const state = serverProfiles.get(page);
  state.profile = { ...state.profile, version: 2, skills: [...state.profile.skills, "SQL", "REST API", "Git"] };
  await page.getByRole("button", { name: "Пересчитать план", exact: true }).click();
  await expect(page.getByRole("alert")).toContainText("Профиль изменён на другом устройстве");
  await page.getByRole("button", { name: "Загрузить актуальный профиль", exact: true }).click();
  await expect(page.locator(".metrics")).toContainText("Охват · 96 из 120");
});

test("Deficit selection recalculates both views and evidence; tabs remain next to data", async ({
  page,
}) => {
  await partialProfile(page);
  await page.goto("/#/plan");
  await expect(page.locator(".scope-line")).toContainText(
    "Дата обновления: 20.10.2026",
  );
  await page.getByRole("button", { name: "Слой 3 · 46", exact: true }).click();
  await expect(page.locator(".metrics")).toContainText("Охват · 0 из 46");
  await page.getByRole("button", { name: "Git", exact: true }).hover();
  await expect(page.getByRole("tooltip")).toContainText("+52,2 п.п.");
  await page.getByRole("button", { name: "Git", exact: true }).click();
  await expect(
    page.getByRole("dialog").locator(".vacancy-example"),
  ).toHaveCount(24);
  await expect(page.getByRole("dialog")).toContainText("24 из 46");
  await page.keyboard.press("Escape");
  await page.getByRole("tab", { name: "Таблица", exact: true }).click();
  const rows = page.locator(".plan-table-row[data-kind=recommendation]");
  for (const [i, value] of ["+24", "+14", "+8"].entries())
    await expect(rows.nth(i)).toContainText(value);
  const placement = await page.evaluate(() => ({
    filter: document.querySelector(".layers").getBoundingClientRect().bottom,
    tabs: document.querySelector("[role=tablist]").getBoundingClientRect().top,
    data: document.querySelector("#plan-view").getBoundingClientRect().top,
    legend: document
      .querySelector(".journey-method")
      .getBoundingClientRect().bottom,
  }));
  expect(placement.filter).toBeLessThan(placement.tabs);
  expect(placement.legend).toBeLessThan(placement.tabs);
  expect(placement.tabs).toBeLessThan(placement.data);
  await expect(page.locator(".table-order").first()).toHaveCSS(
    "text-align",
    "center",
  );
  await page.getByRole("button", { name: "Все · 120", exact: true }).click();
  await expect(rows.nth(1)).toContainText("+16");
  await page.getByRole("tab", { name: "Таблица" }).press("ArrowLeft");
  await expect(
    page.getByRole("tab", { name: "Граф", exact: true }),
  ).toHaveAttribute("aria-selected", "true");
});

test("A disappeared layer resets to All and stays there when the layer reappears", async ({ page }) => {
  await partialProfile(page); await page.goto("/#/plan");
  await page.getByRole("button", { name: "Слой 4 · 2", exact: true }).click();
  await expect(page.locator(".metrics")).toContainText("из 2");
  await page.getByRole("button", { name: "SQL", exact: true }).click();
  await page.getByRole("dialog").getByLabel("Отметить навык изученным").click();
  await expect(page.getByRole("dialog").getByLabel("Отметить навык изученным")).toBeChecked();
  await page.keyboard.press("Escape");
  await expect(page.getByRole("button", { name: "Все · 120", exact: true })).toHaveAttribute("aria-pressed", "true");
  await page.locator(".journey-learned summary").click();
  await page.getByRole("button", { name: "Снять отметку SQL", exact: true }).click();
  await expect(page.getByRole("button", { name: "Слой 4 · 2", exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "Все · 120", exact: true })).toHaveAttribute("aria-pressed", "true");
  await expect(page.locator(".metrics")).toContainText("Охват · 24 из 120");
});

test("Level filters landing statistics, market and saved profile; mentioned counts are labelled correctly", async ({
  page,
}) => {
  await partialProfile(page);
  await page.goto("/");
  await page.getByLabel("Уровень", { exact: true }).selectOption("junior");
  for (const card of await page.locator(".market-card").all())
    await expect(card).toContainText("Вакансий: 30");
  await page.goto("/#/market");
  await page.getByLabel("Уровень", { exact: true }).selectOption("middle");
  await expect(page.locator(".market-summary")).toContainText(
    "Вакансий: 30",
  );
  await page
    .getByLabel("Тип требования", { exact: true })
    .selectOption("mentioned");
  await expect(page.locator(".ranking-row").first()).toContainText(
    "Вакансий с упоминанием",
  );
  await page.goto("/#/profile");
  await page.getByRole("tab", { name: "Навыки", exact: true }).click();
  await page.getByLabel("Уровень", { exact: true }).selectOption("senior");
  await page
    .getByRole("button", { name: "Сохранить изменения", exact: true })
    .click();
  await page.goto("/#/plan");
  await expect(page.getByLabel("Уровень", { exact: true })).toHaveValue(
    "senior",
  );
  await expect(page.locator(".metrics")).toContainText("из 30");
  await page.reload();
  await expect(page.getByLabel("Уровень", { exact: true })).toHaveValue(
    "senior",
  );
});

test("Long routes reveal steps progressively and keep the same sequence in both views", async ({ page }) => {
  const stressSkills = Array.from({ length: 20 }, (_, i) => "Навык " + (i + 1));
  serverProfiles.get(page).jobs = stressSkills.map((_, i) => ({ id: "stress-" + i, title: "Тестовая вакансия", region: "Москва", remote: false,
    level: "junior", required: [...basicSkills.analyst, ...stressSkills.slice(0, i + 1)], desired: [], mentioned: [], url: null }));
  await partialProfile(page);
  await page.goto("/#/plan");
  await expect(page.locator(".roadmap-step")).toHaveCount(8);
  const showMore = page.getByRole("button", { name: /Показать ещё/ });
  await showMore.click();
  await expect(page.locator(".roadmap-step")).toHaveCount(16);
  await showMore.click();
  await expect(page.locator(".roadmap-step")).toHaveCount(21);
  await expect(showMore).toHaveCount(0);
  for (const width of [1440, 390]) {
    await page.setViewportSize({ width, height: 900 });
    await fits(page);
    await expect(page.locator(".roadmap-step .skill-node").last()).toHaveText("Навык 20");
    await expect(page.locator(".roadmap-step .skill-node").last()).not.toContainText("+");
    await page.getByRole("tab", { name: "Таблица", exact: true }).click();
    await expect(page.locator(".plan-table-row")).toHaveCount(25);
    await fits(page);
    await page.getByRole("tab", { name: "Граф", exact: true }).click();
    await expect(page.locator(".roadmap-step")).toHaveCount(21);
  }
});

test("A long skill hint fits a short viewport without covering its node", async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 480 });
  await partialProfile(page);
  await page.goto("/#/plan");
  const node = page.getByRole("button", { name: "Git", exact: true });
  await node.scrollIntoViewIfNeeded();
  await node.evaluate(element => element.scrollIntoView({ block: "center" }));
  await node.hover();
  const hint = page.getByRole("tooltip");
  await expect(hint).toBeVisible();
  const overlap = await hint.evaluate(element => {
    const box = element.getBoundingClientRect();
    const anchor = [...document.querySelectorAll('.skill-node')].find(item => item.textContent === 'Git').getBoundingClientRect();
    return { top: box.top, bottom: box.bottom, intersects: box.top < anchor.bottom && box.bottom > anchor.top };
  });
  expect(overlap.intersects).toBe(false);
  expect(overlap.top).toBeGreaterThanOrEqual(0);
  expect(overlap.bottom).toBeLessThanOrEqual(480);
  await node.click();
  await expect(page.getByRole("dialog", { name: "Навык в вашем плане" })).toBeVisible();
});

test.describe("Touch interaction", () => {
  test.use({
    viewport: { width: 390, height: 844 },
    hasTouch: true,
    isMobile: true,
  });
  test("A tap opens the skill hint; another tap opens its full card", async ({
    page,
  }) => {
    await partialProfile(page);
    await page.goto("/#/plan");
    const node = page.getByRole("button", { name: "Git", exact: true });
    await node.tap();
    await expect(page.getByRole("tooltip")).toContainText(
      "Вакансии-основания: 24",
    );
    await expect(page.getByRole("dialog")).toHaveCount(0);
    await node.tap();
    await expect(page.getByRole("dialog")).toBeVisible();
    await expect(
      page.getByRole("dialog").locator(".vacancy-example"),
    ).toHaveCount(24);
    await page.keyboard.press("Escape");
    await page.getByRole("button", { name: "Слой 3 · 46", exact: true }).click();
    // A previous mouse interaction must not turn the first touch into a click-through.
    await node.hover();
    await node.tap();
    await expect(page.getByRole("tooltip")).toContainText("+52,2 п.п.");
    await expect(page.getByRole("dialog")).toHaveCount(0);
    await node.tap();
    await expect(page.getByRole("dialog")).toBeVisible();
  });
});

test("All pages and both roadmap views fit desktop, tablet and mobile", async ({
  page,
}) => {
  const errors = [];
  page.on("pageerror", (error) => errors.push(error.message));
  await partialProfile(page);
  for (const width of [1440, 1024, 768, 390, 360]) {
    await page.setViewportSize({ width, height: 900 });
    for (const route of [
      "",
      "market",
      "login",
      "register",
      "reset",
      "plan",
      "profile",
      "admin",
    ]) {
      await page.goto("/#/" + route);
      await expect(page.locator("h1")).toBeVisible();
      await fits(page);
      if (route === "plan") {
        await expect(
          page.getByRole("region", {
            name: "Графический roadmap",
            exact: true,
          }),
        ).toBeVisible();
        await page.getByRole("tab", { name: "Таблица", exact: true }).click();
        await expect(
          page.getByRole("heading", { name: "Табличный список рекомендаций" }),
        ).toBeVisible();
        await fits(page);
      }
    }
  }
  expect(errors).toEqual([]);
});

test("Public statistics use real selectors and filters, with five skills per landing card", async ({
  page,
}) => {
  await page.goto("/");
  await expect(page.locator(".market-card")).toHaveCount(3);
  for (const card of await page.locator(".market-card").all())
    await expect(card.locator(".market-card-row")).toHaveCount(5);
  await expect(page.locator(".slice-date").first()).toContainText("20.10.2026");
  await page.goto("/#/market");
  await page.getByLabel("Направление", { exact: true }).selectOption("csharp");
  await expect(page.locator(".ranking-row").first()).toContainText("C#");
  await page.getByLabel("Поиск навыка", { exact: true }).fill("Docker");
  await expect(page.locator(".ranking-row")).toHaveCount(1);
  await page
    .getByLabel("Тип требования", { exact: true })
    .selectOption("desired");
  await expect(page.locator(".ranking-row .tag")).toHaveText("Желательный");
  await selectRegion(page, "Владивосток");
  await expect(page.locator(".ranking-list")).toContainText(
    "Нет вакансий для расчёта",
  );
  await expect(page.locator(".market-summary")).toContainText(
    "Вакансий: 0",
  );
  await expect(
    page.getByText("Сортировка: вакансий с требованием"),
  ).toHaveCount(0);
  await expect(page.locator(".trends")).toContainText("интервал обновления — 5 дней");
});

test("Zero state becomes a graphical roadmap through real skill selection and persists", async ({
  page,
}) => {
  await page.goto("/#/plan");
  await expect(
    page.getByRole("heading", { name: "Неизученные базовые навыки" }),
  ).toBeVisible();
  await expect(page.locator(".graph-plan")).toHaveCount(0);
  await page.getByLabel("Анализ требований", { exact: true }).click();
  await expect(page.locator(".graph-plan")).toBeVisible();
  await expect(page.locator(".journey-step[data-kind=foundation] .skill-node")).toHaveCount(5);
  for (const skill of ["Моделирование данных", "UML"]) {
    await page.getByRole("button", { name: skill, exact: true }).click();
    await page
      .getByRole("dialog")
      .getByLabel("Отметить навык изученным")
      .click();
    await expect(page.getByRole("dialog").getByLabel("Отметить навык изученным")).toBeChecked();
    await page.keyboard.press("Escape");
  }
  await expect(page.locator(".metrics").first()).toContainText(
    "Охват · 24 из 120",
  );
  await expect(page.locator(".journey-step[data-kind=foundation] .skill-node")).toHaveCount(5);
  await page.getByRole("button", { name: "Git", exact: true }).hover();
  await expect(page.getByRole("tooltip")).toContainText("Вклад навыка: +24");
  await expect(page.locator(".layer-controls button")).toHaveCount(6);
  await page.reload();
  await expect(page.locator(".metrics")).toContainText("Охват · 24 из 120");
});

test("Graph, table and selected skill share the same forecast; learned markers reflect actual knowledge", async ({
  page,
}) => {
  await partialProfile(page);
  await page.goto("/#/plan");
  await expect(page.locator(".roadmap-step")).toHaveCount(4);
  const step = page.locator(".roadmap-step[data-kind=recommendation]").first();
  await expect(step.locator(".skill-node")).toHaveText("Git");
  await expect(step.locator(".roadmap-step-number")).toHaveText("Шаг 2");
  const opener = step.getByRole("button", { name: "Git", exact: true });
  await opener.hover();
  await expect(page.getByRole("tooltip")).toContainText("Вклад навыка: +24");
  await expect(page.getByRole("tooltip")).toContainText(
    "Прирост охвата: +20 п.п.",
  );
  await page.keyboard.press("Escape");
  await opener.focus();
  await page.keyboard.press("Shift+Tab");
  await page.keyboard.press("Tab");
  await expect(opener).toBeFocused();
  await expect(page.getByRole("tooltip")).toContainText("Вклад навыка: +24");
  await page.keyboard.press("Escape");
  await opener.click();
  const dialog = page.getByRole("dialog");
  await expect(dialog.locator(".coverage-comparison")).toContainText(
    "72 из 120 (60%)",
  );
  await expect(dialog.locator(".coverage-comparison")).toContainText(
    "96 из 120 (80%)",
  );
  await expect(dialog.locator(".vacancy-example")).toHaveCount(24);
  const first = dialog.locator(".vacancy-example").first();
  await expect(first).toContainText("Анализ требований — изучен");
  await expect(first).toContainText("SQL — не изучен");
  await expect(first).toContainText("REST API — не изучен");
  await expect(dialog.getByRole("tab")).toHaveCount(0);
  await expect(dialog).not.toContainText("прокручиваемый");
  await page.keyboard.press("Escape");
  await expect(dialog).toHaveCount(0);
  await expect(opener).toBeFocused();
  await page.getByRole("tab", { name: "Таблица", exact: true }).click();
  await expect(page.locator(".plan-table-row")).toHaveCount(8);
  for (const [index, value] of ["+24", "+16", "+8"].entries())
    await expect(page.locator(".plan-table-row[data-kind=recommendation]").nth(index)).toContainText(
      value,
    );
  await page.getByRole("button", { name: "Git", exact: true }).click();
  await expect(dialog.locator(".coverage-comparison")).toContainText(
    "96 из 120 (80%)",
  );
  await dialog.getByLabel("Отметить навык изученным").click();
  await expect(dialog.getByLabel("Отметить навык изученным")).toBeChecked();
  await expect(
    dialog
      .locator(".required-skills li.studied")
      .filter({ hasText: "Git" })
      .first(),
  ).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(page.locator(".plan-table-row.is-complete[data-kind=recommendation]")).toContainText("Git");
});

test("Manual recalculation uses the service and finishes without changing the forecast", async ({
  page,
}) => {
  await partialProfile(page);
  await page.goto("/#/plan");
  let release;
  const gate = new Promise((resolve) => {
    release = resolve;
  });
  await page.route("**/api/recommendations/recalculate**", async (route) => {
    await gate;
    await route.fallback();
  });
  const serverRequest = page.waitForRequest(request => request.url().includes("/api/recommendations/recalculate"));
  await page
    .getByRole("button", { name: "Пересчитать план", exact: true })
    .click();
  try {
    await expect(page.getByRole("status")).toContainText(
      "Пересчёт выполняется",
    );
    await expect(page.locator(".plan-content")).toHaveAttribute("disabled", "");
    await expect(page.locator(".roadmap-step button").first()).toBeDisabled();
    await expect(page.getByRole("button", { name: "Git", exact: true })).toBeVisible();
  } finally {
    release();
    await serverRequest;
  }
  await expect(
    page.getByRole("button", { name: "Пересчитать план", exact: true }),
  ).toBeEnabled();
  await expect(page.locator(".plan-content")).toHaveAttribute(
    "aria-busy",
    "false",
  );
  await page.getByRole("button", { name: "Git", exact: true }).hover();
  await expect(page.getByRole("tooltip")).toContainText("Вклад навыка: +24");
  await expect(page.getByRole("alert")).toHaveCount(0);
});

test("Region settings support search and keyboard dismissal; an empty scope has no layers", async ({
  page,
}) => {
  await page.setViewportSize({ width: 360, height: 800 });
  await partialProfile(page);
  await page.goto("/#/profile");
  await page.getByRole("tab", { name: "Региональные настройки", exact: true }).click();
  const picker = page.locator(".region-picker");
  await picker.locator("summary").click();
  await page.getByLabel("Поиск региона").fill("Влади");
  await expect(
    page.getByLabel("Удалённая работа", { exact: true }),
  ).toBeVisible();
  await page.getByLabel("Владивосток", { exact: true }).check();
  await page.keyboard.press("Escape");
  await expect(picker.locator("summary")).toBeFocused();
  await page
    .getByRole("button", { name: "Убрать Москва", exact: true })
    .click();
  await page
    .getByRole("button", { name: "Убрать Удалённая работа", exact: true })
    .click();
  await page
    .getByRole("button", { name: "Сохранить изменения", exact: true })
    .click();
  await page.goto("/#/plan");
  await expect(
    page.getByRole("heading", { name: "Вакансий нет" }),
  ).toBeVisible();
  await expect(page.locator(".layers")).toContainText("Слоёв нет");
  await expect(page.locator(".journey-zero .zero-skill")).toHaveCount(2);
  await fits(page);
});

test("Admin term decisions and vacancy flags use the API and survive reload", async ({
  page,
}) => {
  await page.goto("/#/admin");
  await expect(page.locator(".admin-metrics")).toContainText("Записей в очереди");
  await expect(page.locator(".raw-count")).toHaveText(["42", "32", "18", "9"]);
  const first = page.locator(".raw-row").first();
  await first
    .getByRole("button", { name: "Создать навык", exact: true })
    .click();
  await page
    .getByRole("dialog")
    .getByLabel("Канонический навык")
    .fill("PostgreSQL");
  await page
    .getByRole("dialog")
    .getByRole("button", { name: "Сохранить", exact: true })
    .click();
  await expect(page.locator(".raw-row")).toHaveCount(3);
  await page
    .locator(".raw-row")
    .first()
    .getByRole("button", { name: "Связать с навыком", exact: true })
    .click();
  await page
    .getByRole("dialog")
    .getByLabel("Канонический навык")
    .selectOption("rest-api");
  await page
    .getByRole("dialog")
    .getByRole("button", { name: "Сохранить", exact: true })
    .click();
  await page
    .locator(".raw-row")
    .first()
    .getByRole("button", { name: "Отклонить", exact: true })
    .click();
  await page.getByRole("dialog").getByRole("button", { name: "Отклонить", exact: true }).click();
  await expect(page.locator(".raw-row")).toHaveCount(1);
  await page.locator(".vacancy-review-row").first().getByRole("button", { name: "Изменить пометки" }).click();
  await page.getByLabel("Требует ручной проверки", { exact: true }).check();
  await page.getByLabel("Исключить из расчёта", { exact: true }).check();
  await page
    .getByRole("button", { name: "Сохранить пометки", exact: true })
    .click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await page.reload();
  await expect(page.locator(".raw-row")).toHaveCount(1);
  await page.locator(".vacancy-review-row").first().getByRole("button", { name: "Изменить пометки" }).click();
  await expect(
    page.getByLabel("Требует ручной проверки", { exact: true }),
  ).toBeChecked();
  await expect(
    page.getByLabel("Исключить из расчёта", { exact: true }),
  ).toBeChecked();
});

test("Vacancy review filters real API rows and does not restore obsolete local demo flags", async ({ page }) => {
  await page.goto("/");
  await page.evaluate(() => localStorage.setItem("skill-day-admin", JSON.stringify({ flags: { "hh-1": { review: true, excluded: true } } })));
  await page.goto("/#/admin");
  const review = page.getByRole("region", { name: "Ручная проверка вакансий", exact: true });
  await expect(review.locator(".vacancy-review-row")).toHaveCount(2);
  await expect(review.locator(".vacancy-metrics")).toContainText("1 из 2 (50%)");
  await expect(review.locator(".vacancy-review-row").first()).toContainText("Без ручного исключения");
  await review.getByLabel("Пометки вакансий", { exact: true }).selectOption("unrecognized");
  await expect(review.locator(".vacancy-review-row")).toHaveCount(1);
  await expect(review.locator(".vacancy-review-row")).toContainText("Тестировщик API");
  await review.getByLabel("Направление вакансий", { exact: true }).selectOption("analyst");
  await expect(review.locator(".vacancy-review-row")).toHaveCount(0);
  await review.getByLabel("Пометки вакансий", { exact: true }).selectOption("all");
  await review.getByLabel("Поиск вакансии", { exact: true }).fill("hh-1");
  await expect(review.locator(".vacancy-review-row")).toHaveCount(1);
  await review.getByRole("button", { name: "Изменить пометки" }).click();
  const dialog = page.getByRole("dialog", { name: "Пометки вакансии" });
  await expect(dialog.getByLabel("Исключить из расчёта", { exact: true })).not.toBeChecked();
  await dialog.getByRole("button", { name: "Закрыть", exact: true }).click();
});

test("Vacancy outages show no fake records and conflicts preserve drafts until explicit refresh", async ({ page }) => {
  let unavailable = true;
  await page.route("**/api/vacancies/admin/reviews**", route => unavailable
    ? route.fulfill({ status: 503, json: { title: "Хранилище вакансий временно недоступно." } }) : route.fallback());
  await page.goto("/#/admin");
  const review = page.getByRole("region", { name: "Ручная проверка вакансий", exact: true });
  await expect(review.getByRole("alert")).toContainText("недоступно");
  await expect(review.locator(".vacancy-review-row")).toHaveCount(0);
  unavailable = false;
  await review.getByRole("button", { name: "Повторить загрузку вакансий" }).click();
  await review.locator(".vacancy-review-row").first().getByRole("button", { name: "Изменить пометки" }).click();
  const dialog = page.getByRole("dialog", { name: "Пометки вакансии" });
  await dialog.getByLabel("Исключить из расчёта", { exact: true }).check();
  await page.route("**/api/vacancies/admin/reviews/hh-1", route => route.fulfill({ status: 409, json: { title: "Пометки изменены другим администратором." } }));
  await dialog.getByRole("button", { name: "Сохранить пометки" }).click();
  await expect(dialog.getByRole("alert")).toContainText("другим администратором");
  await expect(dialog.getByLabel("Исключить из расчёта", { exact: true })).toBeChecked();
  await dialog.getByRole("button", { name: "Закрыть и обновить список" }).click();
  await expect(dialog).toHaveCount(0);
  await review.locator(".vacancy-review-row").first().getByRole("button", { name: "Изменить пометки" }).click();
  await expect(dialog.getByLabel("Исключить из расчёта", { exact: true })).not.toBeChecked();
});

test("Accumulator failures never fall back to local demo rows; conflicting decisions stay visible", async ({ page }) => {
  let unavailable = true;
  await page.route("**/api/skills/admin/unrecognized?**", route => unavailable
    ? route.fulfill({ status: 503, json: { title: "Хранилище навыков временно недоступно." } }) : route.fallback());
  await page.goto("/#/admin");
  await expect(page.locator(".accumulator").getByRole("alert")).toContainText("временно недоступно");
  await expect(page.locator(".raw-row")).toHaveCount(0);
  unavailable = false;
  await page.getByRole("button", { name: "Повторить загрузку накопителя" }).click();
  await expect(page.locator(".raw-row")).toHaveCount(4);
  await page.route("**/api/skills/admin/unrecognized/*/link", route => route.fulfill({ status: 409, json: { title: "Справочник изменён. Обновите накопитель." } }));
  await page.locator(".raw-row").first().getByRole("button", { name: "Связать с навыком" }).click();
  await page.getByRole("dialog").getByRole("button", { name: "Сохранить", exact: true }).click();
  await expect(page.getByRole("dialog").getByRole("alert")).toContainText("Справочник изменён");
  await page.getByRole("dialog").getByRole("button", { name: "Отмена", exact: true }).click();
  await expect(page.locator(".raw-row")).toHaveCount(4);
});

test("Account actions send requests, keep passwords ephemeral and require deletion confirmation", async ({
  page,
}) => {
  await page.goto("/#/profile");
  await page
    .getByLabel("Электронная почта", { exact: true })
    .fill("danil@example.test");
  await page
    .getByLabel("Пароль для смены почты", { exact: true })
    .fill("Current passphrase 123");
  const changeEmail = page.waitForRequest((request) =>
    request.url().endsWith("/change-email"),
  );
  await page
    .getByRole("button", { name: "Подтвердить новую почту", exact: true })
    .click();
  expect((await changeEmail).postDataJSON()).toEqual({
    newEmail: "danil@example.test",
    currentPassword: "Current passphrase 123",
  });
  await expect(page.getByRole("status")).toContainText("письмо отправлено");
  await page.getByText("Изменить пароль", { exact: true }).click();
  await page
    .getByLabel("Текущий пароль", { exact: true })
    .fill("Current passphrase 123");
  await page
    .getByLabel("Новый пароль", { exact: true })
    .fill("New passphrase 123");
  await page
    .getByLabel("Повторите новый пароль", { exact: true })
    .fill("Different passphrase 123");
  await page
    .getByRole("button", { name: "Сменить пароль", exact: true })
    .click();
  await expect(page.locator(".password-settings [role=status]")).toContainText(
    "не совпадают",
  );
  expect(await page.evaluate(() => JSON.stringify(localStorage))).not.toContain(
    "passphrase",
  );
  await page.getByRole("tab", { name: "Удаление учётки", exact: true }).click();
  await page
    .getByRole("button", { name: "Удалить учётную запись", exact: true })
    .click();
  await page
    .getByRole("dialog")
    .getByRole("button", { name: "Отмена", exact: true })
    .click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await page
    .getByRole("button", { name: "Удалить учётную запись", exact: true })
    .click();
  await page
    .getByRole("dialog")
    .getByLabel("Пароль для удаления", { exact: true })
    .fill("Current passphrase 123");
  await page
    .getByRole("dialog")
    .getByRole("button", { name: "Да, удалить", exact: true })
    .click();
  await expect(page).toHaveURL(/#\/login$/);
});

test("Registration validates password confirmation and recovery displays a neutral response", async ({
  page,
}) => {
  await page.goto("/#/register");
  await page
    .getByLabel("Электронная почта", { exact: true })
    .fill("alex@example.test");
  await page
    .getByLabel("Пароль", { exact: true })
    .fill("Testing passphrase 123");
  await page
    .getByLabel("Повторите пароль", { exact: true })
    .fill("Different passphrase 123");
  await page
    .getByRole("button", { name: "Зарегистрироваться", exact: true })
    .click();
  await expect(page.getByRole("status")).toContainText("Пароли не совпадают");
  await page
    .getByLabel("Повторите пароль", { exact: true })
    .fill("Testing passphrase 123");
  await page
    .getByRole("button", { name: "Зарегистрироваться", exact: true })
    .click();
  await expect(page.getByRole("status")).toContainText("Подтвердите почту");
  expect(await page.evaluate(() => JSON.stringify(localStorage))).not.toContain(
    "passphrase",
  );
  await page.goto("/#/reset");
  await page
    .getByLabel("Электронная почта", { exact: true })
    .fill("alex@example.test");
  await page
    .getByRole("button", { name: "Отправить ссылку", exact: true })
    .click();
  await expect(page.getByRole("status")).toContainText(
    "Если адрес зарегистрирован",
  );
});

test("Registration without email confirmation offers immediate login and hides resend", async ({ page }) => {
  await page.route("**/api/auth/config", route => route.fulfill({ status: 200, json: { requireConfirmedEmail: false } }));
  await page.goto("/#/register");
  await expect(page.getByText("Подтверждение почты не требуется.", { exact: false })).toBeVisible();
  await expect(page.getByRole("button", { name: "Отправить подтверждение почты повторно" })).toHaveCount(0);
  await page.getByLabel("Электронная почта", { exact: true }).fill("direct@example.test");
  await page.getByLabel("Пароль", { exact: true }).fill("Testing passphrase 123");
  await page.getByLabel("Повторите пароль", { exact: true }).fill("Testing passphrase 123");
  await page.getByRole("button", { name: "Зарегистрироваться", exact: true }).click();
  await expect(page.getByRole("status")).toContainText("Можно сразу войти");
  await page.getByRole("link", { name: "Перейти ко входу", exact: true }).click();
  await expect(page).toHaveURL(/#\/login$/);
  await expect(page.getByRole("heading", { name: "С возвращением", exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "Отправить подтверждение почты повторно" })).toHaveCount(0);
  await page.getByLabel("Электронная почта", { exact: true }).fill("direct@example.test");
  await page.getByLabel("Пароль", { exact: true }).fill("Testing passphrase 123");
  await page.getByRole("button", { name: "Войти", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Ваш roadmap", exact: true })).toBeVisible();
});

test("Registration can retry unavailable confirmation settings without guessing the policy", async ({ page }) => {
  await page.route("**/api/auth/config", route => route.fulfill({ status: 503, json: { title: "Настройки временно недоступны" } }));
  await page.goto("/#/register");
  await expect(page.getByRole("alert")).toContainText("Настройки временно недоступны");
  await expect(page.getByRole("button", { name: "Зарегистрироваться", exact: true })).toBeDisabled();
  await page.route("**/api/auth/config", route => route.fulfill({ status: 200, json: { requireConfirmedEmail: false } }));
  await page.getByRole("button", { name: "Повторить загрузку настроек" }).click();
  await expect(page.getByRole("button", { name: "Зарегистрироваться", exact: true })).toBeEnabled();
  await expect(page.getByRole("alert")).toHaveCount(0);
});

test("A successful login recovers from an earlier auth-service outage", async ({
  page,
}) => {
  await page.route("**/api/auth/refresh", (route) =>
    route.fulfill({
      status: 503,
      json: { title: "Сервис временно недоступен" },
    }),
  );
  await page.goto("/#/profile");
  await expect(
    page.getByRole("heading", { name: "Авторизация временно недоступна" }),
  ).toBeVisible();
  await page.goto("/#/login");
  await page
    .getByLabel("Электронная почта", { exact: true })
    .fill("alex@example.test");
  await page
    .getByLabel("Пароль", { exact: true })
    .fill("A valid test passphrase 123");
  await page.getByRole("button", { name: "Войти", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Ваш roadmap", exact: true }),
  ).toBeVisible();
});

test("Profile loading failure is visible and can be retried without substituting local data", async ({ page }) => {
  await page.route("**/api/profile/me", route => route.abort(), { times: 1 });
  await page.goto("/#/profile");
  await expect(page.getByRole("heading", { name: "Профиль временно недоступен" })).toBeVisible();
  await expect(page.getByRole("alert")).toContainText("Сервис профиля недоступен");
  await page.getByRole("button", { name: "Повторить загрузку", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Ваш профиль", exact: true })).toBeVisible();
});

test("Failed profile writes do not report success or change the saved server settings", async ({ page }) => {
  await partialProfile(page);
  await page.goto("/#/profile");
  await page.getByRole("tab", { name: "Навыки", exact: true }).click();
  await page.getByLabel("Уровень", { exact: true }).selectOption("senior");
  await page.route("**/api/profile/me", async route => {
    if (route.request().method() === "PUT") return route.fulfill({ status: 503, json: { title: "Сервис профиля временно недоступен." } });
    return route.fallback();
  });
  await page.getByRole("button", { name: "Сохранить изменения", exact: true }).click();
  await expect(page.getByRole("alert")).toContainText("недоступен");
  await expect(page.getByText("Параметры сохранены на сервере", { exact: false })).toHaveCount(0);
  await page.reload();
  await page.getByRole("tab", { name: "Навыки", exact: true }).click();
  await expect(page.getByLabel("Уровень", { exact: true })).toHaveValue("all");
});

test("Market skill selection opens a draft for its direction and keeps knowledge unchanged until saving", async ({ page }) => {
  await partialProfile(page, { skills: ["Git"], level: "senior" });
  const state = serverProfiles.get(page), original = structuredClone(state.profile);
  await page.goto("/#/market");
  await page.getByLabel("Направление", { exact: true }).selectOption("qa");
  const row = page.locator(".ranking-row").filter({ has: page.getByText("Postman", { exact: true }) });
  await expect(row.getByRole("link", { name: "Учесть в плане ↗" })).toHaveAttribute("href", "#/profile?tab=skills&direction=qa&skill=postman");
  await row.getByRole("link", { name: "Учесть в плане ↗" }).click();
  await expect(page.getByRole("heading", { name: "Ваш профиль", exact: true })).toBeVisible();
  await expect(page.getByLabel("Направление", { exact: true })).toHaveValue("qa");
  await expect(page.getByLabel("Postman", { exact: true })).not.toBeChecked();
  await expect(page.locator(".selected-skill-row")).toHaveCount(1);
  expect(state.profile).toEqual(original);
  await page.getByRole("button", { name: "Сохранить изменения", exact: true }).click();
  await expect(page).toHaveURL(/#\/plan\?direction=qa&skill=postman$/);
  await expect(page.getByRole("region", { name: "Навык из публичной статистики" })).toContainText("Postman");
  expect(state.profile.skills).toEqual(["Git"]);
  expect(state.profile.level).toBe("senior");
  expect(state.profile.regions).toEqual(original.regions);
  await page.getByRole("button", { name: "Показать карточку навыка" }).click();
  await expect(page.getByRole("dialog").getByRole("heading", { name: "Postman", exact: true })).toBeVisible();
  await expect(page.getByRole("dialog").getByLabel("Отметить навык изученным")).not.toBeChecked();
});

test("Guest selection survives registration and login without creating a learned skill", async ({ page }) => {
  let signedIn = false;
  await page.route("**/api/auth/**", route => {
    const path = new URL(route.request().url()).pathname;
    if (path.endsWith("/config")) return route.fulfill({ status: 200, json: { requireConfirmedEmail: false } });
    if (path.endsWith("/login")) signedIn = true;
    if (path.endsWith("/login") || path.endsWith("/refresh")) return route.fulfill({ status: signedIn ? 200 : 401,
      json: signedIn ? { accessToken: "browser-test-token", expiresIn: 600, user: { id: "browser-test-user", email: "guest@example.test", roles: ["User"] } } : { title: "Войдите" } });
    return route.fallback();
  });
  await page.goto("/#/market");
  await page.locator(".ranking-row").filter({ has: page.getByText("SQL", { exact: true }) }).getByRole("link", { name: "Учесть в плане ↗" }).click();
  await expect(page.getByRole("heading", { name: "С возвращением", exact: true })).toBeVisible();
  await page.getByRole("link", { name: "Регистрация", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Создайте профиль", exact: true })).toBeVisible();
  await page.getByLabel("Электронная почта", { exact: true }).fill("guest@example.test");
  await page.getByLabel("Пароль", { exact: true }).fill("A long test passphrase 24680");
  await page.getByLabel("Повторите пароль", { exact: true }).fill("A long test passphrase 24680");
  await page.getByRole("button", { name: "Зарегистрироваться", exact: true }).click();
  await page.getByRole("link", { name: "Перейти ко входу" }).click();
  await expect(page.getByRole("heading", { name: "С возвращением", exact: true })).toBeVisible();
  await page.getByLabel("Электронная почта", { exact: true }).fill("guest@example.test");
  await page.getByLabel("Пароль", { exact: true }).fill("A long test passphrase 24680");
  await page.getByRole("button", { name: "Войти", exact: true }).click();
  await expect(page).toHaveURL(/#\/profile\?tab=skills&direction=analyst&skill=sql$/);
  await expect(page.getByRole("region", { name: "Выбранный навык из статистики" })).toContainText("SQL");
  await expect(page.getByLabel("SQL", { exact: true })).not.toBeChecked();
  expect(serverProfiles.get(page).profile).toBeNull();
});

test("Changing selection on the same page updates its draft; failed saves retain the intent", async ({ page }) => {
  await partialProfile(page);
  await page.goto("/#/profile?tab=skills&direction=analyst&skill=sql");
  await expect(page.locator(".selected-skill-row")).toContainText("SQL");
  await page.goto("/#/profile?tab=skills&direction=qa&skill=postman");
  await expect(page.locator(".selected-skill-row")).toContainText("Postman");
  await page.getByRole("button", { name: "Показать все навыки" }).click();
  await expect(page.getByLabel("SQL", { exact: true })).toBeVisible();
  await page.getByLabel("Postman", { exact: true }).check();
  await page.route("**/api/profile/me", route => route.request().method() === "PUT"
    ? route.fulfill({ status: 503, json: { title: "Сервис профиля временно недоступен." } }) : route.fallback());
  await page.getByRole("button", { name: "Сохранить изменения", exact: true }).click();
  await expect(page.getByRole("alert")).toContainText("недоступен");
  await expect(page).toHaveURL(/direction=qa&skill=postman/);
  await expect(page.getByLabel("Postman", { exact: true })).toBeChecked();
  expect(serverProfiles.get(page).profile.direction).toBe("analyst");
});

test("Learning progress reflects studied skills, including zero and saved changes", async ({ page }) => {
  await page.goto("/#/plan");
  const progress = page.getByRole("progressbar", { name: /Изучение навыков плана/ });
  await expect(progress).toHaveAttribute("value", "0");
  await expect(progress).toHaveAttribute("max", "8");
  await partialProfile(page); await page.goto("/#/plan");
  await expect(progress).toHaveAttribute("value", "3");
  await expect(progress).toHaveAttribute("aria-valuetext", "3 из 8 · 38%");
  await page.goto("/#/profile");
  await page.getByRole("tab", { name: "Навыки", exact: true }).click();
  const skills = page.getByRole("progressbar", { name: /Изучение навыков направления/ });
  await expect(skills).toHaveAttribute("value", "3");
  await expect(skills).toHaveAttribute("max", "8");
  await page.getByLabel("SQL", { exact: true }).check();
  await expect(skills).toHaveAttribute("aria-valuetext", "4 из 8 · 50%");
  await page.getByRole("button", { name: "Сохранить изменения", exact: true }).click();
  await expect(page.getByRole("status")).toContainText("сохранены на сервере");
  await page.goto("/#/plan");
  await expect(progress).toHaveAttribute("aria-valuetext", "4 из 8 · 50%");
});

test("Every roadmap skill is selectable in profile even outside its catalogue direction", async ({ page }) => {
  await partialProfile(page);
  const state = serverProfiles.get(page);
  state.jobs = [
    { id: "cross-1", title: "Аналитик API", required: ["Postman"], desired: [], mentioned: [] },
    { id: "cross-2", title: "Аналитик автоматизации", required: ["Postman", "Python"], desired: [], mentioned: [] },
  ];
  await page.goto("/#/plan");
  await expect(page.getByRole("button", { name: "Postman", exact: true })).toBeVisible();
  await page.goto("/#/profile?tab=skills");
  const other = page.getByRole("group", { name: "Другие навыки справочника", exact: true });
  await expect(other.getByLabel("Postman", { exact: true })).toBeVisible();
  await other.getByRole("searchbox").fill("post");
  await other.getByLabel("Postman", { exact: true }).check();
  await expect(other.getByLabel("Python", { exact: true })).toHaveCount(0);
  await page.getByRole("button", { name: "Сохранить изменения", exact: true }).click();
  await expect(page.getByRole("status")).toContainText("сохранены на сервере");
  await page.reload();
  await expect(page.getByLabel("Postman", { exact: true })).toBeChecked();
  await page.getByLabel("Направление", { exact: true }).selectOption("qa");
  await expect(page.getByRole("group", { name: "Базовые навыки", exact: true }).getByLabel("Postman", { exact: true })).toBeChecked();
  await page.getByLabel("Направление", { exact: true }).selectOption("analyst");
  await expect(other.getByLabel("Postman", { exact: true })).toBeChecked();
  // Only an out-of-direction skill remains studied. It still unlocks the
  // nonzero plan because it is present in the selected vacancies.
  for (const skill of demoProfile.skills) await page.getByLabel(skill, { exact: true }).uncheck();
  await page.getByRole("button", { name: "Сохранить изменения", exact: true }).click();
  await expect(page.getByRole("status")).toContainText("сохранены на сервере");
  await page.goto("/#/plan");
  await expect(page.locator(".metrics")).toContainText("Охват · 1 из 2");
  await expect(page.getByRole("button", { name: "Python", exact: true })).toBeVisible();
  await page.getByRole("button", { name: "Python", exact: true }).click();
  await page.getByRole("dialog").getByLabel("Отметить навык изученным").click();
  await expect(page.getByRole("dialog").getByLabel("Отметить навык изученным")).toBeChecked();
  await expect(page.locator(".metrics")).toContainText("Охват · 2 из 2");
  await page.goto("/#/profile?tab=skills");
  await expect(page.getByLabel("Python", { exact: true })).toBeChecked();
  await page.setViewportSize({ width: 390, height: 900 });
  await fits(page);
});

test("Example steps share an axis and chart bar heights follow a common linear scale", async ({ page }) => {
  for (const width of [1440, 360]) {
    await page.setViewportSize({ width, height: 900 });
    await page.goto("/");
    await expect(page.locator(".example-node > strong")).toHaveText(["SQL", "REST API", "Git"]);
    const centers = await page.locator(".example-node > strong, .flow-arrow").evaluateAll(nodes => nodes.map(node => {
      const rect = node.getBoundingClientRect(); return rect.x + rect.width / 2;
    }));
    for (const center of centers) expect(Math.abs(center - centers[0])).toBeLessThan(1);
    await page.goto("/#/login");
    const line = await page.locator(".auth-mini-route strong, .mini-arrow").evaluateAll(nodes => nodes.map(node => {
      const rect = node.getBoundingClientRect(); return rect.y + rect.height / 2;
    }));
    for (const center of line) expect(Math.abs(center - line[0])).toBeLessThan(1);
    // Each viewport starts with the full market; otherwise the region selected
    // below is intentionally restored on the next visit.
    await page.goto("/#/market?direction=analyst&level=all&region=all&type=all");
    await expect(page.locator(".chart-bar")).toHaveCount(6);
    const bars = await page.locator(".chart-bar").evaluateAll(nodes => nodes.map(node => ({
      count: Number(node.dataset.count), height: node.getBoundingClientRect().height, bottom: node.getBoundingClientRect().bottom,
    })));
    const scale = bars.find(bar => bar.count > 0);
    for (const bar of bars) {
      expect(Math.abs(bar.height - bar.count / scale.count * scale.height)).toBeLessThan(.2);
      expect(Math.abs(bar.bottom - scale.bottom)).toBeLessThan(1);
    }
    expect(new Set(bars.map(bar => bar.height)).size).toBeGreaterThan(1);
    await selectRegion(page, "Владивосток");
    await expect(page.locator(".trends")).toContainText("Нет навыков для сравнения");
    await expect(page.locator(".chart-bar")).toHaveCount(0);
    await fits(page);
  }
});

test("Five settings tabs are keyboard accessible and keep a shared draft across sections", async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 900 });
  await partialProfile(page); await page.goto("/#/profile");
  const tabs = page.getByRole("tablist", { name: "Разделы настроек" });
  await expect(tabs.getByRole("tab")).toHaveText(["Учётная запись", "Региональные настройки", "Навыки", "Классификация требований", "Удаление учётки"]);
  await expect(page.getByRole("tabpanel")).toHaveCount(1);
  await expect(tabs.getByRole("tab", { selected: true })).toHaveText("Учётная запись");
  await tabs.getByRole("tab", { name: "Учётная запись", exact: true }).focus();
  await page.keyboard.press("ArrowRight");
  await expect(tabs.getByRole("tab", { selected: true })).toHaveText("Региональные настройки");
  await page.getByRole("button", { name: "Убрать Москва", exact: true }).click();
  await tabs.getByRole("tab", { name: "Навыки", exact: true }).click();
  await page.getByLabel("Уровень", { exact: true }).selectOption("senior");
  await page.getByLabel("SQL", { exact: true }).check();
  await tabs.getByRole("tab", { name: "Региональные настройки", exact: true }).click();
  await expect(page.getByRole("button", { name: "Убрать Москва", exact: true })).toHaveCount(0);
  await page.getByRole("button", { name: "Сохранить изменения", exact: true }).click();
  await expect(page.getByRole("status")).toContainText("сохранены на сервере");
  await page.reload();
  await expect(tabs.getByRole("tab", { selected: true })).toHaveText("Региональные настройки");
  for (const name of ["Навыки", "Классификация требований", "Удаление учётки", "Учётная запись", "Региональные настройки"]) {
    await page.getByRole("tab", { name, exact: true }).click(); await fits(page);
  }
  await tabs.getByRole("tab", { name: "Навыки", exact: true }).click();
  await expect(page.getByLabel("Уровень", { exact: true })).toHaveValue("senior");
  await expect(page.getByLabel("SQL", { exact: true })).toBeChecked();
  await page.screenshot({ path: "/tmp/skill-day-settings-reviewed-mobile.png", fullPage: true });
});

test("Glossary explanations work with focus, Escape and inside the skill dialog", async ({ page }) => {
  await partialProfile(page); await page.goto("/#/plan");
  const help = page.locator(".layers").getByRole("button", { name: "Что означает «Слои дефицита»?", exact: true });
  await help.focus();
  await expect(page.locator(".term-tooltip")).toContainText("Выбор слоя пересчитывает план");
  await page.keyboard.press("Escape");
  await expect(page.locator(".term-tooltip")).toHaveCount(0);
  await expect(help).toBeFocused();
  await page.getByRole("button", { name: "Git", exact: true }).click();
  const dialog = page.getByRole("dialog");
  await page.keyboard.press("Tab");
  await dialog.getByRole("button", { name: "Что означает «Вклад навыка»?", exact: true }).focus();
  const tooltip = dialog.locator(".term-tooltip");
  await expect(tooltip).toBeVisible();
  expect(await tooltip.evaluate(node => {
    const r = node.getBoundingClientRect(); const hit = document.elementFromPoint(r.x + 10, r.y + 10);
    return node.contains(hit);
  })).toBe(true);
  await page.keyboard.press("Escape");
  await expect(tooltip).toHaveCount(0);
  await expect(dialog).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(dialog).toHaveCount(0);
  await page.locator("h1").click();
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.screenshot({ path: "/tmp/skill-day-plan-reviewed-desktop.png", fullPage: true });
});

test.describe("Glossary on touch devices", () => {
  test.use({ viewport: { width: 360, height: 800 }, hasTouch: true, isMobile: true });
  test("A tap opens a readable in-viewport explanation and outside tap closes it", async ({ page }) => {
    await partialProfile(page); await page.goto("/#/plan");
    await page.locator(".layers").getByRole("button", { name: "Что означает «Слои дефицита»?", exact: true }).tap();
    const tooltip = page.locator(".term-tooltip");
    await expect(tooltip).toBeVisible();
    const box = await tooltip.boundingBox();
    expect(box.x).toBeGreaterThanOrEqual(0); expect(box.x + box.width).toBeLessThanOrEqual(360);
    await page.locator("h1").tap();
    await expect(tooltip).toHaveCount(0);
    await page.screenshot({ path: "/tmp/skill-day-plan-reviewed-mobile.png", fullPage: true });
  });
});

test("Region search distinguishes equal city names and keeps exact country matches above the result limit", async ({ page }) => {
  const nested = (id, name, parentId, path) => ({ id, name, parentId, path, ancestors: [parentId] });
  await page.route('**/api/market/regions', route => route.fulfill({ json: { schemaVersion: 1, version: 5, regions: [
    ...Array.from({ length: 150 }, (_, i) => nested(String(1000 + i), `Город ${i}`, '113', ['Россия', `Город ${i}`])),
    { id: '113', name: 'Россия', parentId: null, ancestors: [], path: ['Россия'] },
    { id: '40', name: 'Другая страна', parentId: null, ancestors: [], path: ['Другая страна'] },
    nested('67', 'Одинаковый город', '113', ['Россия', 'Одинаковый город']),
    nested('41', 'Одинаковый город', '40', ['Другая страна', 'Одинаковый город'])
  ] } }));
  await page.goto('/#/profile?tab=regions');
  await page.locator('.region-picker summary').click();
  await page.getByLabel('Поиск региона').fill('Россия');
  await expect(page.locator('.region-scroll input')).toHaveCount(100);
  await expect(page.locator('.region-scroll input').first()).toHaveAccessibleName('Россия');
  await page.getByLabel('Россия', { exact: true }).check();
  await page.getByLabel('Поиск региона').fill('Одинаковый');
  await expect(page.locator('.region-scroll input')).toHaveCount(2);
  await page.getByLabel('Другая страна · Одинаковый город', { exact: true }).check();
  await page.keyboard.press('Escape');
  const saved = page.waitForRequest(request => request.method() === 'PUT' && request.url().endsWith('/api/profile/me'));
  await page.getByRole('button', { name: 'Сохранить изменения', exact: true }).click();
  expect((await saved).postDataJSON().regions).toEqual(['Москва', 'Удалённая работа', 'hh:113', 'hh:41']);
  await page.reload();
  await expect(page.getByRole('button', { name: 'Убрать Другая страна · Одинаковый город', exact: true })).toBeVisible();
});

test("An unavailable region dictionary shows a retry without inventing city options", async ({ page }) => {
  let available = false;
  await page.route('**/api/market/regions', route => route.fulfill(available
    ? { json: { schemaVersion: 1, version: 1, regions: [{ id: '113', name: 'Россия', parentId: null, ancestors: [], path: ['Россия'] }] } }
    : { status: 503, json: { title: 'Справочник регионов недоступен' } }));
  await page.goto('/#/profile?tab=regions');
  await page.locator('.region-picker summary').click();
  await expect(page.getByRole('alert')).toContainText('Справочник регионов недоступен');
  await expect(page.locator('.region-scroll input')).toHaveCount(0);
  available = true;
  await page.getByRole('button', { name: 'Повторить загрузку регионов', exact: true }).click();
  await expect(page.getByLabel('Россия', { exact: true })).toBeVisible();
  await expect(page.getByRole('alert')).toHaveCount(0);
});

test('Collection panel distinguishes loading, downstream processing, completion and failures', async ({ page }) => {
  await page.goto('/#/admin');
  const panel = page.getByRole('region', { name: 'Обновление вакансий', exact: true });
  await expect(panel).toContainText('каждые 5 дней');
  await expect(panel.getByRole('button', { name: 'Запустить сбор вакансий', exact: true })).toBeEnabled();
  await panel.getByRole('button', { name: 'Запустить сбор вакансий', exact: true }).click();
  await expect(panel).toContainText('В очереди');
  await expect(panel.getByRole('button', { name: 'Запустить сбор вакансий', exact: true })).toBeDisabled();
  const collection = serverCollections.get(page);
  collection.active.status = 'processing';
  collection.snapshots = [{ direction: 'qa', received: 2, expected: 5, complete: false }];
  await panel.getByRole('button', { name: 'Обновить статус сбора', exact: true }).click();
  await expect(panel).toContainText('Обработка и сохранение');
  await expect(panel).toContainText('2 / 5');
  collection.active.status = 'failed'; collection.active.error = 'Обработка не завершена. Предыдущий срез сохранён.';
  collection.active = null;
  await panel.getByRole('button', { name: 'Обновить статус сбора', exact: true }).click();
  await expect(panel).toContainText('Активного сбора нет');
  await panel.getByText('История запусков', { exact: true }).click();
  await expect(panel).toContainText('Обработка не завершена. Предыдущий срез сохранён.');
  await page.route('**/api/collection/admin/status', route => route.fulfill({ status: 503, json: { title: 'История сборов недоступна' } }));
  await panel.getByRole('button', { name: 'Обновить статус сбора', exact: true }).click();
  await expect(panel.getByRole('alert')).toContainText('Показан последний полученный статус');
  await expect(panel.getByRole('button', { name: 'Запустить сбор вакансий', exact: true })).toBeDisabled();
});

test('A collection start error stays visible after successful status refresh', async ({ page }) => {
  await page.route('**/api/collection/admin/runs', route => route.fulfill({ status: 409, json: { title: 'Сбор уже поставлен в очередь' } }));
  await page.goto('/#/admin');
  const panel = page.getByRole('region', { name: 'Обновление вакансий', exact: true });
  await panel.getByRole('button', { name: 'Запустить сбор вакансий', exact: true }).click();
  await expect(panel.getByRole('alert')).toContainText('Сбор уже поставлен в очередь');
});

test('An older status response cannot unlock the start button after a run was accepted', async ({ page }) => {
  await page.goto('/#/admin');
  const panel = page.getByRole('region', { name: 'Обновление вакансий', exact: true });
  await expect(panel).toContainText('Активного сбора нет');
  let release, entered;
  const ready = new Promise(resolve => { entered = resolve; });
  const old = structuredClone(serverCollections.get(page));
  await page.route('**/api/collection/admin/status', async route => {
    entered(); await new Promise(resolve => { release = resolve; });
    return route.fulfill({ json: old });
  });
  await panel.getByRole('button', { name: 'Обновить статус сбора', exact: true }).click();
  await ready;
  await panel.getByRole('button', { name: 'Запустить сбор вакансий', exact: true }).click();
  await expect(panel).toContainText('В очереди');
  const response = page.waitForResponse(item => item.url().endsWith('/api/collection/admin/status'));
  release(); await response;
  await expect(panel.getByRole('button', { name: 'Запустить сбор вакансий', exact: true })).toBeDisabled();
  await expect(panel).toContainText('В очереди');
});


test('Completing a collection refreshes the catalogue shown in the admin page', async ({ page }) => {
  await page.goto('/#/admin');
  const panel = page.getByRole('region', { name: 'Обновление вакансий', exact: true });
  await expect(page.locator('.catalog-import')).toContainText('Версия: 1.');
  // The initial collection request must establish its baseline before the
  // simulated completion. Catalogue loading can finish earlier than status.
  await expect(panel.getByText('Активного сбора нет', { exact: true })).toBeVisible();
  const updated = { ...catalogFixture, version: 2, skills: [...catalogFixture.skills,
    { code: 'hh-browser-auto', name: 'Auto-imported tool', synonyms: [], directions: ['qa'], basicFor: [] }] };
  await page.route('**/api/skills/catalog', route => route.fulfill({ json: updated }));
  const collection = serverCollections.get(page);
  collection.lastSuccessfulAt = '2026-12-25T10:01:00Z';
  await panel.getByRole('button', { name: 'Обновить статус сбора', exact: true }).click();
  await expect(page.locator('.catalog-import')).toContainText('Версия: 2.');
  await expect(page.locator('.catalog-import')).toContainText('В справочнике: ' + updated.skills.length);
});

test("Unified route keeps foundations and recommendations in one graph and one accessible table", async ({ page }, testInfo) => {
  await partialProfile(page, { skills: ["Анализ требований", "Моделирование данных", "UML"] });
  await page.goto('/#/plan');
  const workspace = page.getByRole('region', { name: 'Ваш маршрут изучения', exact: true });
  await expect(workspace).toBeVisible();
  await expect(workspace.locator('.graph-basics, .basics, .plan-aside')).toHaveCount(0);
  await expect(workspace.locator('.roadmap-step')).toHaveCount(4);
  const graphSkills = await workspace.locator('.skill-node').allTextContents();
  expect(graphSkills).toContain('SQL'); expect(graphSkills).toContain('REST API'); expect(graphSkills).toContain('Git');
  await expect(workspace.locator('.roadmap-step').first()).toContainText('Шаг 1');
  await expect(workspace.locator('.roadmap-step').nth(1)).toContainText('Шаг 2');
  await expect(workspace.locator('.journey-outcome').first()).toContainText('Охват после шага');
  await page.setViewportSize({ width: 1440, height: 1100 });
  await page.screenshot({ path: testInfo.outputPath('plan-desktop.png'), fullPage: true });
  await workspace.screenshot({ path: testInfo.outputPath('route-desktop.png') });
  for (const width of [1440, 768, 390, 320]) {
    await page.setViewportSize({ width, height: 900 });
    await fits(page);
    await page.getByRole('tab', { name: 'Таблица', exact: true }).click();
    await expect(workspace.getByRole('table')).toHaveCount(1);
    await expect(workspace.locator('.plan-table-row .skill-link')).toHaveText(graphSkills);
    await expect(workspace.getByRole('checkbox', { name: 'Изучен SQL', exact: true })).toBeVisible();
    await fits(page);
    if (width === 1440) await page.screenshot({ path: testInfo.outputPath('plan-table-desktop.png'), fullPage: true });
    if (width === 390) await page.screenshot({ path: testInfo.outputPath('plan-table-mobile.png'), fullPage: true });
    await page.getByRole('tab', { name: 'Граф', exact: true }).click();
    if (width === 390) {
      await page.screenshot({ path: testInfo.outputPath('plan-mobile.png'), fullPage: true });
      await workspace.screenshot({ path: testInfo.outputPath('route-mobile.png') });
    }
  }
  await page.setViewportSize({ width: 1440, height: 1000 });
  await workspace.getByRole('button', { name: 'Git', exact: true }).click();
  await expect(page.getByRole('dialog')).toContainText('Прогноз шага 2');
  await expect(page.getByRole('dialog').locator('.vacancy-example')).toHaveCount(24);
  await page.keyboard.press('Escape');
  await page.getByRole('tab', { name: 'Таблица', exact: true }).click();
  await workspace.getByRole('checkbox', { name: 'Изучен SQL', exact: true }).click();
  await expect(workspace.getByRole('checkbox', { name: 'Изучен SQL', exact: true })).toBeChecked();
  await page.reload();
  await page.getByRole('tab', { name: 'Таблица', exact: true }).click();
  await expect(workspace.getByRole('checkbox', { name: 'Изучен SQL', exact: true })).toBeChecked();
  await page.getByRole('tab', { name: 'Граф', exact: true }).click();
  await workspace.getByRole('checkbox', { name: 'Изучен REST API', exact: true }).click();
  await expect(workspace.getByRole('checkbox', { name: 'Изучен REST API', exact: true })).toBeChecked();
  await expect(workspace.locator('.roadmap-step').first()).toHaveClass(/is-complete/);
  await expect(workspace.locator('.roadmap-step').nth(1)).toContainText('Git');
  await expect(workspace.locator('.roadmap-step').nth(1)).toContainText('Шаг 2');
});

test('Skill labels explain overlapping categories and learning stays visible with undo and reload', async ({ page }, testInfo) => {
  await partialProfile(page); await page.goto('/#/plan');
  const workspace = page.getByRole('region', { name: 'Ваш маршрут изучения', exact: true });
  await expect(workspace.getByLabel('Обозначения навыков')).toContainText('Один навык может иметь обе метки');
  const sql = workspace.locator('.journey-skill-item').filter({ has: page.getByRole('checkbox', { name: 'Изучен SQL', exact: true }) });
  const git = workspace.locator('.journey-skill-item').filter({ has: page.getByRole('checkbox', { name: 'Изучен Git', exact: true }) });
  await expect(sql.locator('.origin-basic')).toContainText('Базовый');
  await expect(sql.locator('.origin-key')).toContainText('Ключевой');
  await expect(git.locator('.origin-basic')).toHaveCount(0);
  await expect(git.locator('.origin-key')).toContainText('Ключевой');
  const names = await workspace.locator('.skill-node').allTextContents();
  await sql.getByRole('checkbox').click();
  await expect(page.locator('.journey-save-feedback')).toContainText('SQL — изучен');
  await expect(sql.getByRole('checkbox')).toBeChecked();
  await expect(sql.locator('.origin-studied')).toContainText('Изучен');
  await expect(workspace.locator('.skill-node')).toHaveText(names);
  await page.locator('.journey-save-feedback').getByRole('button', { name: 'Отменить', exact: true }).click();
  await expect(sql.getByRole('checkbox')).not.toBeChecked();
  await expect(workspace.getByRole('button', { name: 'SQL', exact: true })).toBeVisible();
  await git.getByRole('checkbox').click();
  await expect(page.locator('.journey-save-feedback')).toContainText('Git — изучен');
  await expect(git.getByRole('checkbox')).toBeChecked();
  await expect(git.locator('.origin-studied')).toContainText('Изучен');
  await expect(workspace.locator('.roadmap-step').nth(1)).toHaveClass(/is-complete/);
  await page.reload();
  await expect(git.getByRole('checkbox')).toBeChecked();
  await expect(workspace.locator('.roadmap-step').nth(1)).toContainText('Git');
  await page.getByRole('tab', { name: 'Таблица', exact: true }).click();
  const row = workspace.getByRole('row').filter({ has: page.getByRole('checkbox', { name: 'Изучен Git', exact: true }) });
  await expect(row).toHaveClass(/is-complete/);
  await expect(row).toContainText('Уже учтён');
  await expect(row.locator('.journey-table-gain')).toHaveCount(0);
  await expect(row.getByRole('checkbox')).toBeChecked();
  await row.getByRole('button', { name: 'Git', exact: true }).click();
  await expect(page.getByRole('dialog', { name: 'Изученный навык', exact: true })).toContainText('Git');
  await expect(page.getByRole('dialog').locator('.coverage-comparison')).toHaveCount(0);
  await page.keyboard.press('Escape');
  await row.getByRole('checkbox').click();
  await expect(row.getByRole('button', { name: 'Git', exact: true })).toBeVisible();
  await expect(row.getByRole('checkbox')).not.toBeChecked();
  await page.getByRole('tab', { name: 'Граф', exact: true }).click();
  await sql.getByRole('checkbox').click();
  await expect(sql.getByRole('checkbox')).toBeChecked();
  await page.locator('.journey-save-feedback').getByRole('button', { name: 'Закрыть уведомление' }).click();
  await page.setViewportSize({ width: 390, height: 900 });
  await workspace.screenshot({ path: testInfo.outputPath('completed-route-mobile.png') });
  await fits(page);
});

test('Long skill names stay on one line on narrow screens and full names remain available', async ({ page }, testInfo) => {
  const longNames = ['Моделирование интеграционных взаимодействий между информационными системами', 'SuperLongUnbrokenTechnologyIdentifierWithManyCharactersAndNoSpaces'];
  serverProfiles.get(page).jobs = longNames.map((skill, i) => ({ id: 'long-' + i, title: 'Вакансия с длинным навыком', region: 'Москва', remote: false,
    level: 'junior', required: [...basicSkills.analyst, ...longNames.slice(0, i + 1)], desired: [], mentioned: [], url: null }));
  await partialProfile(page); await page.goto('/#/plan');
  for (const width of [320, 360, 390, 768, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    const node = page.getByRole('button', { name: longNames[1], exact: true });
    await expect(node).toBeVisible(); await expect(node).toHaveAttribute('title', longNames[1]);
    await expect(node.locator('.skill-name-text')).toHaveCSS('white-space', 'nowrap');
    const layout = await node.evaluate(element => {
      const checkbox = element.parentElement.querySelector('input');
      return { node: element.getBoundingClientRect().width, checkbox: checkbox.getBoundingClientRect().width, height: element.getBoundingClientRect().height };
    });
    expect(layout.node).toBeGreaterThan(100); expect(layout.checkbox).toBeGreaterThanOrEqual(17); expect(layout.height).toBeLessThanOrEqual(56);
    await fits(page);
    if (width === 390) await page.getByRole('region', { name: 'Ваш маршрут изучения', exact: true }).screenshot({ path: testInfo.outputPath('long-names-mobile.png') });
    await page.getByRole('tab', { name: 'Таблица', exact: true }).click();
    const tableName = page.getByRole('button', { name: longNames[1], exact: true });
    await expect(tableName).toHaveAttribute('title', longNames[1]);
    await expect(tableName.locator('.skill-name-text')).toHaveCSS('white-space', 'nowrap');
    await fits(page);
    await page.getByRole('tab', { name: 'Граф', exact: true }).click();
  }
  await page.getByRole('button', { name: longNames[1], exact: true }).hover();
  await expect(page.getByRole('tooltip').locator('.tooltip-skill-name')).toHaveText(longNames[1]);
  await page.setViewportSize({ width: 320, height: 900 });
  await page.getByRole('checkbox', { name: 'Изучен ' + longNames[1], exact: true }).click();
  await expect(page.getByRole('checkbox', { name: 'Изучен ' + longNames[1], exact: true })).toBeChecked();
  await page.getByRole('button', { name: longNames[1], exact: true }).click();
  await expect(page.getByRole('dialog', { name: 'Изученный навык', exact: true }).locator('.selected-skill-name')).toHaveText(longNames[1]);
});

test('A failed learned-state save leaves the node unfinished and shows no success notification', async ({ page }) => {
  await partialProfile(page); await page.goto('/#/plan');
  await page.route('**/api/profile/me', route => route.request().method() === 'PUT'
    ? route.fulfill({ status: 503, json: { title: 'Сохранение временно недоступно.' } }) : route.fallback());
  const checkbox = page.getByRole('checkbox', { name: 'Изучен SQL', exact: true });
  await checkbox.click();
  await expect(page.getByRole('alert')).toContainText('Сохранение временно недоступно');
  await expect(checkbox).not.toBeChecked();
  await expect(page.getByRole('button', { name: 'SQL', exact: true })).toBeVisible();
  await expect(page.locator('.journey-save-feedback')).toHaveCount(0);
});

test('Plan filters preserve numbering and joint forecasts across graph and table without recalculation', async ({ page }, testInfo) => {
  await partialProfile(page); await page.goto('/#/plan');
  const workspace = page.getByRole('region', { name: 'Ваш маршрут изучения', exact: true });
  const search = page.getByRole('searchbox', { name: 'Поиск навыка в плане', exact: true });
  await expect(workspace.locator('.roadmap-step')).toHaveCount(4);
  const outcome = await workspace.locator('.journey-outcome').first().innerText();
  const requests = [];
  page.on('request', request => { if (request.url().includes('/api/recommendations/')) requests.push(request.url()); });
  await search.fill('  sql  ');
  await expect(workspace.locator('.roadmap-step')).toHaveCount(1);
  await expect(workspace.locator('.skill-node')).toHaveText(['SQL']);
  await expect(workspace.locator('.roadmap-step')).toContainText('Шаг 1');
  await expect(workspace.locator('.roadmap-step')).toContainText('Показана часть шага');
  expect((await workspace.locator('.journey-outcome').innerText()).replace('полного ', '')).toEqual(outcome);
  await page.getByRole('tab', { name: 'Таблица', exact: true }).click();
  await expect(workspace.locator('.plan-table-row .skill-link')).toHaveText(['SQL']);
  await search.fill('gIt');
  await expect(workspace.locator('.plan-table-row .table-order')).toHaveText(['02']);
  await page.getByRole('tab', { name: 'Граф', exact: true }).click();
  await expect(workspace.locator('.roadmap-step')).toContainText('Шаг 2');
  await expect(workspace.locator('.next-step-label')).toHaveCount(0);
  await workspace.getByRole('button', { name: 'Изученные', exact: true }).click();
  await expect(workspace.getByRole('heading', { name: 'Навыки не найдены' })).toBeVisible();
  await workspace.getByRole('button', { name: 'Показать весь маршрут', exact: true }).click();
  await expect(search).toHaveValue('');
  await expect(workspace.locator('.roadmap-step')).toHaveCount(4);
  await workspace.getByRole('button', { name: 'Изученные', exact: true }).click();
  await expect(workspace.locator('.skill-node')).toHaveText(demoProfile.skills);
  await expect(workspace.locator('.next-step-label')).toHaveCount(0);
  await expect(workspace.locator('.journey-finish')).toHaveCount(0);
  expect(requests).toEqual([]);
  await page.setViewportSize({ width: 320, height: 900 });
  await fits(page);
  await workspace.screenshot({ path: testInfo.outputPath('filtered-route-mobile.png') });
  await workspace.getByRole('button', { name: 'К изучению', exact: true }).click();
  await expect(workspace.getByRole('checkbox', { checked: true })).toHaveCount(0);
  await workspace.getByRole('checkbox', { name: 'Изучен SQL', exact: true }).click();
  await expect(workspace.getByRole('checkbox', { name: 'Изучен SQL', exact: true })).toHaveCount(0);
  await workspace.getByRole('button', { name: 'Все', exact: true }).click();
  await expect(workspace.getByRole('checkbox', { name: 'Изучен SQL', exact: true })).toBeChecked();
});

test('Profile puts selected skills first and pages large groups without losing choices or saved values', async ({ page }, testInfo) => {
  const extras = Array.from({ length: 65 }, (_, i) => ({ code: 'tool-' + i, name: 'Инструмент ' + String(i).padStart(2, '0'),
    synonyms: [], directions: ['analyst'], basicFor: [] }));
  await page.route('**/api/skills/catalog', route => route.fulfill({ json: { ...catalogFixture, skills: [...catalogFixture.skills, ...extras] } }));
  await partialProfile(page, { skills: [...demoProfile.skills, extras[64].name] });
  await page.goto('/#/profile?tab=skills');
  const group = page.getByRole('group', { name: 'Специализированные навыки', exact: true });
  const chosen = group.getByRole('group', { name: 'Выбранные: специализированные навыки', exact: true });
  const others = group.getByRole('group', { name: 'Остальные: специализированные навыки', exact: true });
  await expect(chosen.getByRole('checkbox')).toHaveCount(1);
  await expect(chosen.getByLabel(extras[64].name, { exact: true })).toBeChecked();
  await expect(others.getByRole('checkbox')).toHaveCount(20);
  await others.getByRole('button', { name: 'Показать ещё навыки (20)', exact: true }).click();
  await expect(others.getByRole('checkbox')).toHaveCount(40);
  await group.getByRole('searchbox').fill(extras[40].name);
  await expect(others.getByRole('checkbox')).toHaveCount(1);
  await others.getByLabel(extras[40].name, { exact: true }).click();
  await expect(chosen.getByLabel(extras[40].name, { exact: true })).toBeChecked();
  await expect(chosen.getByLabel(extras[40].name, { exact: true })).toBeFocused();
  await group.getByRole('searchbox').fill('нет такого навыка');
  await expect(group).toContainText('Навык не найден');
  await group.getByRole('searchbox').fill('');
  await expect(chosen.getByRole('checkbox')).toHaveCount(2);
  await expect(others.getByRole('checkbox')).toHaveCount(20);
  await page.setViewportSize({ width: 320, height: 900 });
  await fits(page);
  await group.screenshot({ path: testInfo.outputPath('profile-skills-mobile.png') });
  await page.getByRole('button', { name: 'Сохранить изменения', exact: true }).click();
  await expect(page.getByRole('status')).toContainText('сохранены на сервере');
  await page.reload();
  await expect(chosen.getByLabel(extras[40].name, { exact: true })).toBeChecked();
  await expect(chosen.getByLabel(extras[64].name, { exact: true })).toBeChecked();
});

test('Market filters survive reload, navigation and shared links; browser back restores the URL selection', async ({ page }) => {
  await page.goto('/#/market');
  await page.getByLabel('Направление', { exact: true }).selectOption('qa');
  await selectRegion(page, 'Москва');
  await page.getByLabel('Уровень', { exact: true }).selectOption('middle');
  await page.getByLabel('Тип требования', { exact: true }).selectOption('desired');
  await page.getByRole('searchbox', { name: 'Поиск навыка', exact: true }).fill('Postman');
  await expect(page).toHaveURL(/(?:\?|&)q=Postman(?:&|$)/);
  const shared = page.url();
  const params = new URLSearchParams(new URL(shared).hash.split('?')[1]);
  expect(Object.fromEntries(params)).toEqual({ direction: 'qa', level: 'middle', region: 'hh:1', type: 'desired', q: 'Postman' });
  await page.reload();
  await expect(page.getByLabel('Направление', { exact: true })).toHaveValue('qa');
  await expect(page.getByRole('searchbox', { name: 'Поиск навыка', exact: true })).toHaveValue('Postman');
  await page.getByRole('banner').locator('.brand').click();
  await page.getByRole('navigation', { name: 'Главная навигация' }).getByRole('link', { name: 'Статистика', exact: true }).click();
  await expect(page).toHaveURL(shared);
  await page.evaluate(() => { location.hash = '/market?direction=csharp&level=senior&region=all&type=all'; });
  await expect(page.getByLabel('Направление', { exact: true })).toHaveValue('csharp');
  await page.goBack();
  await expect(page.getByLabel('Направление', { exact: true })).toHaveValue('qa');
  await expect(page.getByLabel('Уровень', { exact: true })).toHaveValue('middle');
  await expect(page.getByLabel('Тип требования', { exact: true })).toHaveValue('desired');
  await expect(page.locator('.region-picker summary')).toContainText('Москва');
  await expect(page.getByRole('searchbox', { name: 'Поиск навыка', exact: true })).toHaveValue('Postman');
  // Reload without remembered filters: the URL alone must restore the selection.
  await page.evaluate(() => sessionStorage.removeItem('skill-day-market-filters'));
  await page.reload();
  await expect(page.getByLabel('Направление', { exact: true })).toHaveValue('qa');
  await expect(page.getByLabel('Уровень', { exact: true })).toHaveValue('middle');
  await expect(page.getByLabel('Тип требования', { exact: true })).toHaveValue('desired');
  await expect(page.getByRole('searchbox', { name: 'Поиск навыка', exact: true })).toHaveValue('Postman');
  await page.getByRole('button', { name: 'Сбросить фильтры статистики', exact: true }).click();
  await expect(page.getByLabel('Направление', { exact: true })).toHaveValue('analyst');
  await expect(page.getByLabel('Уровень', { exact: true })).toHaveValue('all');
  await expect(page.getByRole('searchbox', { name: 'Поиск навыка', exact: true })).toHaveValue('');
});

test('Settings keep save and discard visible, preserve a failed draft and report success only after the server saves it', async ({ page }, testInfo) => {
  await partialProfile(page); await page.goto('/#/profile?tab=skills');
  await page.setViewportSize({ width: 320, height: 700 });
  const bar = page.locator('.profile-save-bar');
  const save = bar.getByRole('button', { name: 'Сохранить изменения', exact: true });
  await expect(save).toBeDisabled();
  const writes = [];
  page.on('request', request => { if (request.method() === 'PUT' && request.url().endsWith('/api/profile/me')) writes.push(request); });
  await page.getByLabel('SQL', { exact: true }).click();
  await expect(bar).toContainText('Есть несохранённые изменения');
  await expect(save).toBeInViewport();
  await page.getByRole('tab', { name: 'Региональные настройки', exact: true }).click();
  await page.getByRole('button', { name: 'Убрать Москва', exact: true }).click();
  await page.getByRole('tab', { name: 'Учётная запись', exact: true }).click();
  await expect(save).toBeInViewport();
  await bar.getByRole('button', { name: 'Отменить изменения', exact: true }).click();
  expect(writes).toHaveLength(0);
  await page.getByRole('tab', { name: 'Региональные настройки', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Убрать Москва', exact: true })).toBeVisible();
  await page.getByRole('tab', { name: 'Навыки', exact: true }).click();
  await expect(page.getByLabel('SQL', { exact: true })).not.toBeChecked();
  await page.getByLabel('SQL', { exact: true }).click();
  let unavailable = true;
  await page.route('**/api/profile/me', route => unavailable && route.request().method() === 'PUT'
    ? route.fulfill({ status: 503, json: { title: 'Не удалось сохранить настройки.' } }) : route.fallback());
  await save.click();
  await expect(page.getByRole('alert')).toContainText('Не удалось сохранить');
  await expect(page.getByLabel('SQL', { exact: true })).toBeChecked();
  await expect(bar).toContainText('Есть несохранённые изменения');
  unavailable = false;
  await save.click();
  await expect(bar.getByRole('status')).toContainText('сохранены на сервере. План пересчитается при открытии');
  await expect(save).toBeDisabled();
  await fits(page);
  await bar.screenshot({ path: testInfo.outputPath('settings-save-mobile.png') });
  await page.reload();
  await expect(page.getByLabel('SQL', { exact: true })).toBeChecked();
  await expect(save).toBeDisabled();
});

test('Evidence search covers every vacancy, pages long lists and never changes the displayed contribution', async ({ page }, testInfo) => {
  await partialProfile(page);
  serverProfiles.get(page).jobs = Array.from({ length: 63 }, (_, index) => ({
    id: 'basis-' + index, title: index === 62 ? 'Редкая вакансия интеграций' : 'Аналитик ' + index,
    required: index === 62 ? ['Git', 'SQL', 'REST API'] : ['Git', 'SQL'], desired: [], mentioned: [],
  }));
  await page.goto('/#/plan');
  await page.getByRole('button', { name: 'Git', exact: true }).click();
  const dialog = page.getByRole('dialog', { name: 'Навык в вашем плане', exact: true });
  await expect(dialog.locator('.vacancy-example')).toHaveCount(25);
  await expect(dialog.getByRole('heading', { name: /Вакансии-основания.*63/ })).toBeVisible();
  const contribution = await dialog.locator('.skill-classification').textContent();
  const coverage = await dialog.getByRole('region', { name: 'Охват до и после' }).textContent();
  await dialog.getByRole('button', { name: 'Показать ещё вакансии (25)', exact: true }).click();
  await expect(dialog.locator('.vacancy-example')).toHaveCount(50);
  const search = dialog.getByRole('searchbox', { name: 'Поиск вакансий-оснований', exact: true });
  await search.fill('редкая');
  await expect(dialog.locator('.vacancy-example')).toHaveCount(1);
  await expect(dialog.locator('.vacancy-example')).toContainText('Редкая вакансия интеграций');
  await search.fill('rest api');
  await expect(dialog.locator('.vacancy-example')).toHaveCount(1);
  await expect(dialog.locator('.skill-classification')).toHaveText(contribution);
  await expect(dialog.getByRole('region', { name: 'Охват до и после' })).toHaveText(coverage);
  await search.fill('невозможно найти');
  await expect(dialog).toContainText('Вакансии по запросу не найдены');
  await dialog.getByRole('button', { name: 'Сбросить поиск вакансий', exact: true }).click();
  await expect(dialog.locator('.vacancy-example')).toHaveCount(25);
  await page.setViewportSize({ width: 320, height: 700 });
  await search.fill('редкая');
  await fits(page);
  await dialog.screenshot({ path: testInfo.outputPath('evidence-search-mobile.png') });
  await page.keyboard.press('Escape');
  // Native search inputs clear their value on the first Escape; once empty,
  // Escape cancels the enclosing dialog and restores focus to its opener.
  await expect(search).toHaveValue('');
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Git', exact: true })).toBeFocused();
  await page.locator('.journey-learned summary').click();
  await page.getByRole('searchbox', { name: 'Поиск изученного навыка', exact: true }).fill('Нет такого навыка');
  await expect(page.locator('.journey-learned')).toContainText('Изученный навык не найден');
});

test('Admin navigation is discoverable and the mobile menu dismisses with Escape or outside click', async ({ page }) => {
  await partialProfile(page);
  for (const width of [1440, 900, 768]) {
    await page.setViewportSize({ width, height: 900 });
    await expect(page.getByRole('navigation', { name: 'Главная навигация' }).getByRole('link', { name: 'Админка', exact: true })).toBeVisible();
    await fits(page);
  }
  await page.setViewportSize({ width: 320, height: 700 });
  const menu = page.getByRole('button', { name: 'Меню', exact: true });
  await menu.click();
  await expect(menu).toHaveAttribute('aria-expanded', 'true');
  await page.keyboard.press('Escape');
  await expect(menu).toHaveAttribute('aria-expanded', 'false');
  await expect(menu).toBeFocused();
  await menu.click();
  await page.getByRole('main').click({ position: { x: 8, y: 8 } });
  await expect(menu).toHaveAttribute('aria-expanded', 'false');
  await menu.click();
  await page.getByRole('navigation', { name: 'Главная навигация' }).getByRole('link', { name: 'Админка', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Контроль качества данных', exact: true })).toBeVisible();
  await expect(menu).toHaveAttribute('aria-expanded', 'false');
});

test('Ordinary users do not see admin links and direct navigation stays restricted', async ({ page }) => {
  await page.route('**/api/auth/refresh', route => route.fulfill({ status: 200, json: {
    accessToken: 'browser-test-token', expiresIn: 600, user: { id: 'browser-test-user', email: 'alex@example.test', roles: ['User'] },
  } }));
  await page.goto('/');
  await expect(page.getByRole('button', { name: 'Выйти', exact: true })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Админка', exact: true })).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'Панель администратора', exact: true })).toHaveCount(0);
  await page.goto('/#/admin');
  await expect(page.getByRole('heading', { name: 'Доступ ограничен', exact: true })).toBeVisible();
});
