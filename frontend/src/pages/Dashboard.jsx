import LearningProgress from "../components/LearningProgress";
import Term from "../components/Term";
import React, { useEffect, useMemo, useRef, useState } from "react";
import { directions, percent, formatNumber, vacancyText } from "../data";
import { Link, RequirementLegend, LevelSelect } from "../components/UI";
import SkillDialog from "../components/SkillDialog";
import RoadmapGraph from "../components/RoadmapGraph";
import PlanIcon from "../components/PlanIcon";
import SkillLabels from "../components/SkillLabels";
import usePlanSequence from "../components/usePlanSequence";
import { useRegions } from "../components/RegionCatalogProvider";
import { planProgress, filterPlanSequence } from "../plan-presentation";
import "../journey.css";

const quantity = (n, forms) =>
  `${n} ${forms[new Intl.PluralRules("ru").select(n)] || forms.many}`;
const stepCount = (n) =>
  quantity(n, { one: "шаг", few: "шага", many: "шагов" });
const skillCount = (n) =>
  quantity(n, { one: "навык", few: "навыка", many: "навыков" });

export default function Dashboard({
  profile,
  update,
  result,
  processing,
  blocked,
  error,
  recalculate,
  chooseLayer,
  reloadProfile,
  focusSkill,
}) {
  const { label: regionLabel } = useRegions();
  const [mode, setMode] = useState("graph"),
    [selected, setSelected] = useState(null),
    [query, setQuery] = useState("");
  const [visibleCount, setVisibleCount] = useState(8);
  const [routeQuery, setRouteQuery] = useState("");
  const [routeStatus, setRouteStatus] = useState("all");
  const [feedback, setFeedback] = useState(null);
  const tabs = useRef(null),
    routeHeading = useRef(null);
  const { jobs, noSkills, covered, selectedLayer: activeLayer } = result;
  const sequence = usePlanSequence(result, profile, processing);
  const pendingSequence = sequence.filter((step) => !step.completed);
  const filteredSequence = useMemo(
    () => filterPlanSequence(sequence, profile.skills, routeQuery, routeStatus),
    [sequence, profile.skills, routeQuery, routeStatus],
  );
  const routeFiltered = Boolean(routeQuery.trim()) || routeStatus !== "all";
  const matchedCount = filteredSequence.reduce(
    (count, step) => count + step.visibleSkills.length,
    0,
  );
  const routeCount = sequence.reduce(
    (count, step) => count + step.skills.length,
    0,
  );
  useEffect(() => {
    setVisibleCount(8);
  }, [routeQuery, routeStatus]);
  function resetRouteFilters() {
    setRouteQuery("");
    setRouteStatus("all");
  }
  const requested = useMemo(
    () => new Set(jobs.flatMap((job) => job.required)),
    [jobs],
  );
  const progress = useMemo(
    () => planProgress(result, profile),
    [result, profile.skills],
  );
  const remainingCount = sequence.reduce(
    (count, step) =>
      count +
      step.skills.filter((skill) => !profile.skills.includes(skill)).length,
    0,
  );
  const regionKey = JSON.stringify(profile.regions);
  useEffect(() => {
    setSelected(null);
    setVisibleCount(8);
    setFeedback(null);
  }, [
    profile.direction,
    regionKey,
    profile.level,
    activeLayer,
    result.snapshotId,
  ]);
  const metric = (skill, step) =>
    (step ? step.metrics : result.basics).find((item) => item.skill === skill);
  const focusStep =
    focusSkill &&
    result.steps.find((step) => step.skills.includes(focusSkill.name));
  const focusMetric = focusSkill && metric(focusSkill.name, focusStep);
  async function toggle(skill) {
    const learned = !profile.skills.includes(skill);
    const saved = await update({
      ...profile,
      skills: profile.skills.includes(skill)
        ? profile.skills.filter((value) => value !== skill)
        : [...profile.skills, skill],
    });
    if (saved) setFeedback({ skill, learned });
  }
  function open(skill, step) {
    if (profile.skills.includes(skill)) {
      setSelected({
        skill,
        studied: true,
        basic: result.basicSkills.includes(skill),
        requested: requested.has(skill),
      });
      return;
    }
    const item = sequence.find((item) => item.skills.includes(skill));
    setSelected({
      skill,
      step,
      metric: metric(skill, step),
      stepNumber: item?.number,
      jobs,
      source: result.source,
    });
  }
  function selectLayer(value) {
    setSelected(null);
    chooseLayer(value);
  }
  function tabKeys(event) {
    if (!["ArrowLeft", "ArrowRight", "Home", "End"].includes(event.key)) return;
    event.preventDefault();
    const next =
      event.key === "Home"
        ? "graph"
        : event.key === "End"
          ? "table"
          : mode === "graph"
            ? "table"
            : "graph";
    setMode(next);
    tabs.current.querySelector("#plan-tab-" + next).focus();
  }
  function goToRoute() {
    routeHeading.current?.scrollIntoView({
      behavior: matchMedia("(prefers-reduced-motion: reduce)").matches
        ? "instant"
        : "smooth",
      block: "start",
    });
    routeHeading.current?.focus({ preventScroll: true });
  }
  return (
    <section className="container page dashboard journey-page">
      <header className="page-heading journey-heading">
        <div>
          <p className="journey-eyebrow">НАВЫК ДНЯ / ЛИЧНЫЙ ПЛАН</p>
          <h1 aria-label="Ваш roadmap">
            Ваш <span>roadmap</span>
            <span className="journey-heading-help">
              <Term name="roadmap">план развития</Term>
            </span>
          </h1>
          <p className="journey-subtitle">
            Один маршрут. Понятный следующий шаг. Ваш темп.
          </p>
        </div>
        <Link to="profile" className="button secondary">
          Настроить профиль <PlanIcon name="arrow" />
        </Link>
      </header>
      <div className="scope-settings journey-scope">
        <p className="scope-line">
          <strong>{directions[profile.direction].name}</strong>
          <span className="scope-location">
            {profile.regions.map(regionLabel).join(" + ") ||
              "Все регионы в собранных данных"}
          </span>
          <span>
            <Term name="updated" />:{" "}
            {new Date(result.snapshotDate).toLocaleDateString("ru-RU", {
              timeZone: "UTC",
            })}
          </span>
        </p>
        <LevelSelect
          value={profile.level || "all"}
          disabled={blocked}
          onChange={(level) => update({ ...profile, level })}
        />
      </div>
      {focusSkill && (
        <section className="notice" aria-label="Навык из публичной статистики">
          <h2>Выбранный навык: {focusSkill.name}</h2>
          <p>
            {profile.skills.includes(focusSkill.name)
              ? "Навык отмечен изученным и учитывается в расчёте."
              : focusMetric
                ? "Навык есть в вашем плане. Откройте карточку, чтобы посмотреть его вклад и вакансии."
                : "Для этого навыка нет отдельного шага в текущем плане. Рекомендации зависят от ваших знаний и выбранных вакансий."}
          </p>
          {focusMetric && (
            <button
              className="button secondary compact"
              disabled={blocked}
              onClick={() => open(focusSkill.name, focusStep)}
            >
              Показать карточку навыка
            </button>
          )}
        </section>
      )}
      <section className="journey-overview" aria-label="Обзор вашего плана">
        <div className="journey-next">
          <span className="journey-kicker">
            <PlanIcon name="spark" />
            {!jobs.length
              ? "НАСТРОИМ ВАШ МАРШРУТ"
              : noSkills
                ? "НАЧАЛО ВАШЕГО ПУТИ"
                : pendingSequence.length
                  ? "ВАШ СЛЕДУЮЩИЙ ШАГ"
                  : "ОТЛИЧНАЯ РАБОТА"}
          </span>
          <h2>
            {!jobs.length
              ? "Найдём вакансии для вашего плана"
              : noSkills
                ? "Вы уже что-то знаете. Начнём с этого."
                : pendingSequence.length
                  ? pendingSequence[0].skills
                      .filter((skill) => !profile.skills.includes(skill))
                      .slice(0, 2)
                      .join(" + ")
                  : "Все ключевые навыки изучены"}
          </h2>
          <p>
            {!jobs.length
              ? "Попробуйте другой уровень или измените регионы в профиле. Изученные навыки сохранены."
              : noSkills
                ? "Отметьте знакомые навыки, и мы построим персональную последовательность изучения."
                : pendingSequence.length
                  ? "Начните с ближайшего шага. Знакомые навыки можно сразу отмечать изученными — маршрут подстроится под ваши знания."
                  : "Для выбранных вакансий новых рекомендаций нет. Можно расширить параметры поиска."}
          </p>
          {jobs.length > 0 && (
            <button className="journey-start" onClick={goToRoute}>
              {noSkills ? "Отметить знакомые навыки" : "К следующему шагу"}
              <span aria-hidden="true">↓</span>
            </button>
          )}
        </div>
        <div className="metrics journey-metrics">
          <section className="metric metric-primary journey-coverage">
            <div
              className="coverage-ring"
              style={{
                "--coverage": `${jobs.length ? (covered / jobs.length) * 100 : 0}%`,
              }}
              aria-hidden="true"
            >
              <span>{percent(covered, jobs.length)}</span>
            </div>
            <div>
              <h2>
                <Term name="coverage" /> · {covered} из {jobs.length}
              </h2>
              <p>Все ключевые навыки этих вакансий уже изучены</p>
            </div>
          </section>
          <section className="metric journey-progress">
            <LearningProgress
              learned={progress.learned}
              total={progress.total}
              label="Изучение навыков плана"
            />
          </section>
          <section className="metric journey-opportunities">
            <span>
              <Term name="minimum" />
            </span>
            <strong>
              {!jobs.length
                ? "—"
                : result.minimumDeficit === null
                  ? "Всё изучено"
                  : skillCount(result.minimumDeficit)}
            </strong>
            <p>
              {!jobs.length
                ? "Для расчёта нужны вакансии"
                : result.minimumDeficit === null
                  ? "Ключевые навыки выбранных вакансий изучены"
                  : "до ближайших ещё не охваченных вакансий"}
            </p>
          </section>
        </div>
      </section>
      <LayerPanel
        total={result.scopeCount}
        values={result.layers.map((item) => [item.layer, item.count])}
        selected={activeLayer}
        choose={selectLayer}
        processing={blocked}
      />
      <details className="journey-method">
        <summary>
          Как рассчитан план
          {result.excludedVacancies > 0 && (
            <span>Не учтено: {vacancyText(result.excludedVacancies)}</span>
          )}
          <span className="method-chevron" aria-hidden="true">
            ⌄
          </span>
        </summary>
        <div>
          <RequirementLegend />
          <p>
            <Term name="trends" />: интервал обновления —{" "}
            {result.updateIntervalDays} дней.
            {result.source === "demo"
              ? " Показаны демонстрационные данные."
              : " Используется последний завершённый сбор вакансий."}
          </p>
          {result.excludedVacancies > 0 && (
            <p>
              Исключено из расчёта: {vacancyText(result.excludedVacancies)}.
              Причины: другое направление, пустой или не полностью распознанный
              список ключевых навыков, ручное исключение.
            </p>
          )}
          <p>
            Охват показывает соответствие списку ключевых навыков HH. Другие
            требования в описании вакансии не учитываются.
          </p>
        </div>
      </details>
      <section
        className="journey-workspace panel"
        aria-label="Ваш маршрут изучения"
      >
        <div className="journey-workspace-header">
          <div>
            <p className="journey-eyebrow">ШАГ ЗА ШАГОМ</p>
            <h2 ref={routeHeading} tabIndex={-1} id="learning-route">
              Ваш маршрут
            </h2>
            <p>
              {!jobs.length
                ? "Измените параметры, чтобы построить маршрут"
                : noSkills
                  ? "Начните с того, что уже знакомо"
                  : remainingCount
                    ? `${stepCount(sequence.length)} · ${skillCount(remainingCount)} к изучению`
                    : "Все навыки маршрута изучены"}
            </p>
          </div>
          {!noSkills && (
            <div className="plan-navigation">
              <div
                ref={tabs}
                className="segments plan-tabs"
                role="tablist"
                aria-label="Представление плана"
                onKeyDown={tabKeys}
              >
                {[
                  ["graph", "Граф", "route"],
                  ["table", "Таблица", "table"],
                ].map(([value, name, icon]) => (
                  <button
                    type="button"
                    role="tab"
                    id={`plan-tab-${value}`}
                    key={value}
                    aria-selected={mode === value}
                    aria-controls="plan-view"
                    tabIndex={mode === value ? 0 : -1}
                    disabled={blocked}
                    onClick={() => setMode(value)}
                  >
                    <PlanIcon name={icon} />
                    {name}
                  </button>
                ))}
              </div>
              <button
                className="button secondary recalculate"
                aria-label="Пересчитать план"
                onClick={recalculate}
                disabled={blocked || !jobs.length}
              >
                <PlanIcon name="refresh" />
                <span>
                  {processing ? "Пересчёт выполняется…" : "Пересчитать план"}
                </span>
              </button>
            </div>
          )}
        </div>
        <div className="journey-skill-legend" aria-label="Обозначения навыков">
          <span>
            <span className="skill-origin origin-basic">
              <Term name="basic">Базовый</Term>
            </span>{" "}
            — основа направления.
          </span>
          <span>
            <span className="skill-origin origin-key">
              <Term name="required">Ключевой</Term>
            </span>{" "}
            — указан в вакансиях.
          </span>
          <p>
            Один навык может иметь обе метки. Изученные навыки остаются в
            маршруте с галочкой.
          </p>
        </div>
        {jobs.length > 0 && !noSkills && (
          <div className="journey-filters" aria-label="Фильтры навыков плана">
            <label>
              Найти в маршруте
              <input
                type="search"
                aria-label="Поиск навыка в плане"
                placeholder="Например, SQL или Git"
                maxLength={255}
                value={routeQuery}
                onChange={(event) => setRouteQuery(event.target.value)}
              />
            </label>
            <fieldset className="journey-status-filter">
              <legend>Состояние навыка</legend>
              <div className="segments">
                {[
                  ["all", "Все"],
                  ["pending", "К изучению"],
                  ["learned", "Изученные"],
                ].map(([value, name]) => (
                  <button
                    type="button"
                    key={value}
                    aria-pressed={routeStatus === value}
                    onClick={() => setRouteStatus(value)}
                  >
                    {name}
                  </button>
                ))}
              </div>
            </fieldset>
            <div className="journey-filter-summary">
              <span aria-live="polite">
                Найдено навыков: {matchedCount} из {routeCount}
              </span>
              {routeFiltered && (
                <button
                  type="button"
                  className="text-link"
                  onClick={resetRouteFilters}
                >
                  Сбросить фильтры плана
                </button>
              )}
            </div>
            {routeFiltered && (
              <p className="small muted">
                Фильтры меняют только отображение. Номера шагов, порядок
                изучения и прогнозы рассчитаны для полного маршрута.
              </p>
            )}
          </div>
        )}
        {feedback && !processing && (
          <div className="journey-save-feedback" role="status">
            <span>
              <strong>{feedback.skill}</strong>
              {feedback.learned
                ? " — изучен. Отметка сохранена."
                : " — снова к изучению. Отметка снята."}
            </span>
            <button
              type="button"
              className="text-link"
              disabled={blocked}
              onClick={() => toggle(feedback.skill)}
            >
              Отменить
            </button>
            <button
              type="button"
              className="feedback-close"
              aria-label="Закрыть уведомление"
              onClick={() => setFeedback(null)}
            >
              ×
            </button>
          </div>
        )}
        {processing && (
          <p role="status" className="notice">
            Пересчёт выполняется… Показан предыдущий результат.
          </p>
        )}
        {error && (
          <p className="notice" role="alert">
            {error.message} Показан предыдущий результат.
            <button
              className="button secondary"
              onClick={error.status === 409 ? reloadProfile : recalculate}
            >
              {error.status === 409
                ? "Загрузить актуальный профиль"
                : "Повторить расчёт"}
            </button>
          </p>
        )}
        <div
          id="plan-view"
          role={noSkills ? undefined : "tabpanel"}
          aria-labelledby={noSkills ? undefined : `plan-tab-${mode}`}
        >
          <fieldset
            className={`plan-content${processing ? " processing" : ""}`}
            disabled={blocked}
            aria-busy={processing}
          >
            {!jobs.length ? (
              <>
                <div className="journey-empty">
                  <PlanIcon name="route" width="40" height="40" />
                  <h3>Вакансий нет</h3>
                  <p>
                    Персональные рекомендации появятся после изменения
                    параметров среза.
                  </p>
                  <Link to="profile" className="button">
                    Изменить параметры среза
                  </Link>
                </div>
                {result.remainingBasics.length > 0 && (
                  <StartingSkills
                    remaining={result.remainingBasics}
                    toggle={toggle}
                    open={open}
                    requested={requested}
                  />
                )}
              </>
            ) : noSkills ? (
              <StartingSkills
                remaining={result.remainingBasics}
                toggle={toggle}
                requested={requested}
                open={open}
              />
            ) : !filteredSequence.length ? (
              <div className="journey-empty">
                <h3>
                  {routeFiltered
                    ? "Навыки не найдены"
                    : "Для этих вакансий всё изучено"}
                </h3>
                <p>
                  {routeFiltered
                    ? "Измените запрос или состояние навыка."
                    : "Нет дополнительных рекомендаций для этого среза."}
                </p>
                {routeFiltered && (
                  <button
                    type="button"
                    className="button secondary"
                    onClick={resetRouteFilters}
                  >
                    Показать весь маршрут
                  </button>
                )}
              </div>
            ) : mode === "graph" ? (
              <RoadmapGraph
                sequence={filteredSequence}
                nextNumber={pendingSequence[0]?.number}
                filtered={routeFiltered}
                profile={profile}
                jobs={jobs}
                open={open}
                toggle={toggle}
                basicSkills={result.basicSkills}
                requested={requested}
                processing={blocked}
                visibleCount={visibleCount}
                showMore={() => setVisibleCount((count) => count + 8)}
              />
            ) : (
              <PlanTable
                sequence={filteredSequence}
                nextNumber={pendingSequence[0]?.number}
                profile={profile}
                toggle={toggle}
                open={open}
                basicSkills={result.basicSkills}
                requested={requested}
              />
            )}
          </fieldset>
        </div>
      </section>
      {profile.skills.length > 0 && (
        <details className="panel learned journey-learned">
          <summary>
            <span className="learned-icon">
              <PlanIcon name="check" />
            </span>
            <strong>Уже изучено</strong>
            <span className="learned-count">{profile.skills.length}</span>
            <span className="method-chevron" aria-hidden="true">
              ⌄
            </span>
          </summary>
          <p>
            Ваши знания учитываются при каждом пересчёте. Если отметили что-то
            случайно, снимите отметку.
          </p>
          <input
            type="search"
            aria-label="Поиск изученного навыка"
            placeholder="Найти изученный навык…"
            value={query}
            onChange={(event) => setQuery(event.target.value)}
          />
          <div className="chips">
            {profile.skills
              .filter((skill) =>
                skill
                  .toLocaleLowerCase("ru")
                  .includes(query.trim().toLocaleLowerCase("ru")),
              )
              .map((skill) => (
                <button
                  key={skill}
                  disabled={blocked}
                  onClick={() => toggle(skill)}
                  aria-label={`Снять отметку ${skill}`}
                >
                  ✓ {skill} ×
                </button>
              ))}
          </div>
          {!profile.skills.some((skill) =>
            skill
              .toLocaleLowerCase("ru")
              .includes(query.trim().toLocaleLowerCase("ru")),
          ) && (
            <p className="small muted">
              Изученный навык не найден. Попробуйте другое название.
            </p>
          )}
        </details>
      )}
      {selected && (
        <SkillDialog
          selection={selected}
          profile={profile}
          jobs={selected.jobs}
          toggle={toggle}
          close={() => setSelected(null)}
        />
      )}
    </section>
  );
}

function StartingSkills({ remaining, toggle, open, requested }) {
  return (
    <div className="journey-zero zero-basics">
      <div className="zero-intro">
        <span className="journey-zero-icon">
          <PlanIcon name="spark" width="28" height="28" />
        </span>
        <h3>Неизученные базовые навыки</h3>
        <p>
          Отметьте знакомые навыки. Остальные останутся в начале вашего
          маршрута.
        </p>
      </div>
      <div className="journey-zero-skills">
        {remaining.map((skill) => (
          <div className="zero-skill" key={skill}>
            <div className="starting-skill-copy">
              <label className="checkbox-row">
                <input
                  type="checkbox"
                  aria-label={skill}
                  checked={false}
                  onChange={() => toggle(skill)}
                />
                <span>{skill}</span>
              </label>
              <SkillLabels basic requested={requested.has(skill)} />
            </div>
            <button
              className="text-link"
              onClick={() => open(skill)}
              aria-label={`Подробнее: ${skill}`}
            >
              <PlanIcon name="arrow" />
            </button>
          </div>
        ))}
      </div>
      <p className="journey-footnote">
        Можно начать с одного навыка и дополнить знания позже в профиле.
      </p>
    </div>
  );
}

function PlanTable({
  sequence,
  nextNumber,
  profile,
  toggle,
  open,
  basicSkills,
  requested,
}) {
  const next = nextNumber;
  return (
    <section
      className="table-plan journey-table"
      aria-label="Табличный список рекомендаций"
    >
      <h2 className="sr-only">Табличный список рекомендаций</h2>
      <div className="journey-table-wrap">
        <table className="plan-table">
          <caption className="sr-only">
            Все навыки одного маршрута. Одинаковый номер означает навыки одного
            шага; их показатели нельзя складывать.
          </caption>
          <thead>
            <tr className="plan-table-head">
              <th scope="col">Шаг</th>
              <th scope="col">Навык</th>
              <th scope="col">
                <Term name="contribution" />
              </th>
              <th scope="col">
                <Term name="gain" />
              </th>
              <th scope="col">Изучен</th>
            </tr>
          </thead>
          <tbody>
            {sequence.flatMap((step) =>
              (step.visibleSkills || step.skills).map((skill, index) => {
                const info = step.metrics.find((item) => item.skill === skill);
                const studied = profile.skills.includes(skill);
                return (
                  <tr
                    className={`plan-table-row${index === 0 ? " is-step-start" : ""}${step.number === next && !studied ? " is-next" : ""}${studied ? " is-complete" : ""}`}
                    key={skill}
                    data-kind={
                      step.foundation ? "foundation" : "recommendation"
                    }
                  >
                    <td className="table-order" data-label="Шаг">
                      <span>{String(step.number).padStart(2, "0")}</span>
                    </td>
                    <th scope="row" className="journey-table-skill">
                      {studied ? (
                        <button
                          type="button"
                          className="skill-link studied-skill-name"
                          title={skill}
                          onClick={() => open(skill)}
                        >
                          {skill}
                        </button>
                      ) : (
                        <button
                          className="skill-link"
                          title={skill}
                          onClick={() => open(skill, step.context)}
                        >
                          <span className="skill-name-text">{skill}</span>
                          <PlanIcon name="arrow" />
                        </button>
                      )}
                      <SkillLabels
                        basic={basicSkills.includes(skill)}
                        requested={requested.has(skill)}
                        studied={studied}
                      />
                      <span className="journey-table-context">
                        {studied
                          ? "Учтён в ваших знаниях. Снимите галочку, чтобы вернуть к изучению."
                          : step.foundation
                            ? "Начальный шаг · от текущих знаний"
                            : step.skills.length > 1
                              ? "Вместе с другими навыками шага"
                              : "С учётом предыдущих шагов"}
                      </span>
                    </th>
                    <td data-label="Вклад навыка">
                      {studied ? (
                        <span className="studied-metric">Уже учтён</span>
                      ) : (
                        <button
                          className="journey-table-gain"
                          onClick={() => open(skill, step.context)}
                          aria-label={`Вакансии-основания: ${skill}, ${info.gain}`}
                        >
                          <strong>+{info.gain}</strong>
                          <span>
                            {vacancyText(info.gain)
                              .split(" ")
                              .slice(1)
                              .join(" ")}{" "}
                            ↗
                          </span>
                        </button>
                      )}
                    </td>
                    <td data-label="Прирост охвата">
                      {studied ? (
                        <span className="studied-metric">—</span>
                      ) : (
                        <span className="journey-table-points">
                          +{formatNumber(info.points)}{" "}
                          <Term name="point">п.п.</Term>
                        </span>
                      )}
                    </td>
                    <td className="journey-table-check">
                      <label>
                        <input
                          aria-label={`Изучен ${skill}`}
                          type="checkbox"
                          checked={profile.skills.includes(skill)}
                          onChange={() => toggle(skill)}
                        />
                        <span>Изучен</span>
                      </label>
                    </td>
                  </tr>
                );
              }),
            )}
          </tbody>
        </table>
      </div>
      {!sequence.length && (
        <div className="journey-empty">
          <h3>Для этих вакансий всё изучено</h3>
          <p>Нет дополнительных рекомендаций для этого среза.</p>
        </div>
      )}
      <p className="journey-footnote">
        Одинаковый номер — один шаг. На графе показан результат всего шага,
        здесь — вклад каждого навыка отдельно. Эти значения не складываются.
        Нажмите на вклад, чтобы посмотреть вакансии-основания.
      </p>
    </section>
  );
}

function LayerPanel({ total, values, selected, choose, processing }) {
  return (
    <section
      className="panel layers plan-layer-filter"
      aria-label="Слои дефицита"
    >
      <h2>
        <Term name="layers" />
      </h2>
      <p className="small">
        <Term name="layer" /> — число недостающих ключевых навыков. Например,
        слой 2: для каждой вакансии не хватает двух навыков.
      </p>
      {!values.length ? (
        <>
          <p className="empty-layer">Слоёв нет</p>
          <p className="small">Вакансий нет. Измените параметры среза.</p>
        </>
      ) : (
        <>
          <div
            className="layer-controls"
            role="group"
            aria-label="Фильтр по дефициту"
          >
            <button
              type="button"
              aria-pressed={selected === null}
              disabled={processing}
              onClick={() => choose(null)}
            >
              Все · {total}
            </button>
            {values.map(([value, count]) => (
              <button
                type="button"
                key={value}
                aria-pressed={selected === value}
                disabled={processing}
                onClick={() => choose(value)}
              >
                Слой {value} · {count}
              </button>
            ))}
          </div>
          <p className="small" aria-live="polite">
            {selected === null
              ? `Все ${vacancyText(total)}. Показано слоёв: ${values.length}; число слоёв зависит от среза.`
              : `Выбран слой ${selected}: ${vacancyText(values.find(([value]) => value === selected)[1])}. План и показатели пересчитаны по этим вакансиям.`}
          </p>
        </>
      )}
    </section>
  );
}
