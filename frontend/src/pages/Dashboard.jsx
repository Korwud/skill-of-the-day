import LearningProgress from "../components/LearningProgress";
import Term, { TermHelp } from "../components/Term";
import React, { useEffect, useRef, useState } from "react";
import {
  directions,
  percent,
  formatNumber,
  vacancyText,
} from "../data";
import {
  Link,
  TypeTag,
  RequirementLegend,
  LevelSelect,
} from "../components/UI";
import SkillDialog from "../components/SkillDialog";
import RoadmapGraph from "../components/RoadmapGraph";
import { useRegions } from "../components/RegionCatalogProvider";

export default function Dashboard({ profile, update, result, processing, blocked, error, recalculate, chooseLayer, reloadProfile, focusSkill }) {
  const { label: regionLabel } = useRegions();
  const [mode, setMode] = useState("graph"), [selected, setSelected] = useState(null), [query, setQuery] = useState("");
  const tabs = useRef(null);
  const { jobs, steps, basicSkills: bases, remainingBasics: remaining, noSkills, covered,
    minimumDeficit: minimum, selectedLayer: activeLayer } = result;
  const regionKey = JSON.stringify(profile.regions);
  useEffect(() => { setSelected(null); }, [profile.direction, regionKey, profile.level]);
  const metric = (skill, step) => (step ? step.metrics : result.basics).find(item => item.skill === skill);
  const focusStep = focusSkill && steps.find(step => step.skills.includes(focusSkill.name));
  const focusMetric = focusSkill && metric(focusSkill.name, focusStep);
  function toggle(skill) {
    update({
      ...profile,
      skills: profile.skills.includes(skill)
        ? profile.skills.filter((s) => s !== skill)
        : [...profile.skills, skill],
    });
  }
  const open = (skill, step) => setSelected({ skill, step, metric: metric(skill, step), jobs, source: result.source });
  function selectLayer(value) { setSelected(null); chooseLayer(value); }
  function switchTab(value) {
    setMode(value);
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
  return (
    <section className="container page dashboard">
      <div className="page-heading">
        <h1 aria-label="Ваш roadmap"><Term name="roadmap">Ваш roadmap</Term></h1>
        <Link to="profile" className="button secondary">
          Настроить профиль
        </Link>
      </div>
      {focusSkill && <section className="notice" aria-label="Навык из публичной статистики">
        <h2>Выбранный навык: {focusSkill.name}</h2>
        <p>{profile.skills.includes(focusSkill.name) ? "Навык отмечен изученным и учитывается в расчёте." : focusMetric
          ? "Навык есть в вашем плане. В карточке показаны его вклад и вакансии-основания."
          : "В текущем плане для этого навыка нет отдельного шага. Состав рекомендаций зависит от ваших знаний и выбранных вакансий."}</p>
        {focusMetric && <button className="button secondary compact" disabled={blocked} onClick={() => open(focusSkill.name, focusStep)}>Показать карточку навыка</button>}
      </section>}
      <div className="scope-settings">
        <p className="scope-line">
          {directions[profile.direction].name} ·{" "}
          {profile.regions.map(regionLabel).join(" + ") || "Все регионы в собранных данных"}
          <span><Term name="updated" />: {new Date(result.snapshotDate).toLocaleDateString("ru-RU", { timeZone: "UTC" })}</span>
        </p>
        <LevelSelect
          value={profile.level || "all"}
          disabled={blocked}
          onChange={(level) => update({ ...profile, level })}
        />
      </div>
      <section className="notice trends-notice">
        <strong><Term name="trends" /></strong>
        <p>
          {result.source === "demo" ? "Рекомендации рассчитаны по демонстрационному срезу вакансий. " : "Рекомендации рассчитаны по срезу вакансий. "}
          Интервал обновления срезов — {result.updateIntervalDays} дней.
        </p>
      </section>
      {result.excludedVacancies > 0 && <p className="notice">Исключено из расчёта: {vacancyText(result.excludedVacancies)} — вакансия не соответствует направлению, список ключевых навыков пуст или содержит неизвестные навыки либо вакансия исключена вручную.</p>}
      {!noSkills && (
        <div className="metrics">
          <section className="metric metric-primary">
            <h2>
              <Term name="coverage" /> · {covered} из {jobs.length}
            </h2>
            <p>{percent(covered, jobs.length)} · ключевые навыки изучены</p>
          </section>
          <section className="metric metric-dark">
            <h2><Term name="minimum" /></h2>
            <p>
              {!jobs.length
                ? "Нет данных"
                : minimum === null
                  ? "Все ключевые навыки изучены"
                  : `Недостающих ключевых навыков: ${minimum}`}
            </p>
          </section>
          <section className="metric">
            <h2>
              <Term name="basic" />
            </h2>
            <LearningProgress learned={bases.length - remaining.length} total={bases.length} />
          </section>
        </div>
      )}
      {noSkills && <div className="panel"><LearningProgress learned={0} total={bases.length} /></div>}
      <RequirementLegend />
      {(!noSkills || !result.scopeCount) && (
        <LayerPanel
          total={result.scopeCount}
          values={result.layers.map(item => [item.layer, item.count])}
          selected={activeLayer}
          choose={selectLayer}
          processing={blocked}
        />
      )}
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
              ["graph", "Граф"],
              ["table", "Таблица"],
            ].map(([value, name]) => (
              <button
                type="button"
                role="tab"
                id={"plan-tab-" + value}
                key={value}
                aria-selected={mode === value}
                aria-controls="plan-view"
                tabIndex={mode === value ? 0 : -1}
                disabled={blocked}
                onClick={() => switchTab(value)}
              >
                {name}
              </button>
            ))}
          </div>
          <button
            className="button recalculate"
            onClick={recalculate}
            disabled={blocked || !jobs.length}
          >
            {processing ? "Пересчёт выполняется…" : "Пересчитать план"}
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
          <button className="button secondary" onClick={error.status === 409 ? reloadProfile : recalculate}>{error.status === 409 ? "Загрузить актуальный профиль" : "Повторить расчёт"}</button>
        </p>
      )}
      <div
        id="plan-view"
        role={noSkills ? undefined : "tabpanel"}
        aria-labelledby={noSkills ? undefined : "plan-tab-" + mode}
      >
        <fieldset
          className={`plan-content${processing ? " processing" : ""}`}
          disabled={blocked}
          aria-busy={processing}
        >
          {!jobs.length ? (
            <>
              <div className="notice">
                <h2>Вакансий нет</h2>
                <p>
                  Персональные рекомендации появятся после изменения параметров
                  среза.
                </p>
              </div>
              <Basics
                remaining={remaining}
                profile={profile}
                jobs={jobs}
                metrics={result.basics}
                toggle={toggle}
                open={open}
              />
              <Link to="profile" className="button secondary">
                Изменить параметры среза
              </Link>
            </>
          ) : noSkills ? (
            <>
              <p className="zero-intro">
                Начнём с основ. Отметьте знакомые навыки — затем появится
                персональный план.
              </p>
              <div className="plan-layout">
                <section className="panel zero-basics">
                  <h2><Term name="basic">Неизученные базовые навыки</Term></h2>
                  {remaining.map((skill) => (
                    <div className="zero-skill" key={skill}>
                      <label className="checkbox-row">
                        <input
                          type="checkbox"
                          checked={false}
                          onChange={() => toggle(skill)}
                        />
                        {skill}
                      </label>
                      <TypeTag type={metric(skill)?.category} />
                      <button className="text-link" onClick={() => open(skill)}>
                        Подробнее
                      </button>
                    </div>
                  ))}
                </section>
                <aside className="panel">
                  <p>
                    Каждый базовый навык остаётся в списке до отметки «изучен».
                  </p>
                  <Link to="profile" className="button secondary">
                    Выбрать навыки в профиле
                  </Link>
                </aside>
              </div>
            </>
          ) : mode === "graph" ? (
            <div className="plan-layout compact-plan-layout">
              <RoadmapGraph
                remaining={remaining}
                steps={steps}
                profile={profile}
                jobs={jobs}
                metrics={result.basics}
                open={open}
                processing={blocked}
              />
              <aside className="plan-aside">
                <section className="panel">
                  <h2>Как читать план</h2>
                  <p>
                    На узле — название навыка. Остальные показатели появляются в
                    подсказке.
                  </p>
                  <p className="small">
                    <Term name="contribution" /> равен числу <Term name="basis">вакансий-оснований</Term>. <Term name="point" /> — разница между процентами <Term name="coverage">охвата</Term>.
                  </p>
                  <p className="small">
                    Расчёт по {vacancyText(jobs.length)}
                    {activeLayer === null
                      ? " выбранного среза"
                      : " слоя " + activeLayer}
                    .
                  </p>
                </section>
              </aside>
            </div>
          ) : (
            <>
              <Basics
                remaining={remaining}
                profile={profile}
                jobs={jobs}
                metrics={result.basics}
                toggle={toggle}
                open={open}
              />
              <PlanTable
                steps={steps}
                profile={profile}
                jobs={jobs}
                metrics={result.basics}
                toggle={toggle}
                open={open}
              />
              <p className="notice">
                Граф и таблица показывают один план для{" "}
                {vacancyText(jobs.length)}
                {activeLayer === null
                  ? " выбранного среза"
                  : " слоя " + activeLayer}
                . Каждый шаг учитывает предыдущие.
              </p>
            </>
          )}
        </fieldset>
      </div>
      {!noSkills && (
        <section className="panel learned">
          <h2>Изученные навыки</h2>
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
                skill.toLowerCase().includes(query.toLowerCase()),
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
        </section>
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
function Basics({ remaining, profile, jobs, metrics, toggle, open }) {
  return (
    <section className="basics">
      <h3><Term name="basic" /> · пока не изучены</h3>
      {remaining.length ? (
        <div className="basic-grid">
          {remaining.map((skill) => (
            <article className="basic-node" key={skill}>
              <label className="checkbox-row">
                <input
                  type="checkbox"
                  checked={profile.skills.includes(skill)}
                  onChange={() => toggle(skill)}
                />
                {skill}
              </label>
              <div className="node-tags">
                <TypeTag type={metrics.find(item => item.skill === skill)?.category} />
                <span className="small">
                  <Term name="contribution" />: +{metrics.find(item => item.skill === skill)?.gain || 0}
                </span>
              </div>
              <span className="term-action"><button className="text-link" onClick={() => open(skill)}>
                Вакансии-основания
              </button><TermHelp name="basis" /></span>
            </article>
          ))}
        </div>
      ) : (
        <p className="small">Все <Term name="basic">базовые навыки</Term> изучены ✓</p>
      )}
    </section>
  );
}
function PlanTable({ steps, profile, jobs, toggle, open }) {
  return (
    <section className="panel table-plan">
      <h2>Табличный список рекомендаций</h2>
      <div className="plan-table">
        <div className="plan-table-head">
          <span>Порядок</span>
          <span>Навык</span>
          <span><Term name="classification">Тип требования</Term></span>
          <span><Term name="contribution" /></span>
          <span><Term name="gain" />, <Term name="point">п.п.</Term></span>
          <span>Изучен</span>
          <span><Term name="basis">Основания</Term></span>
        </div>
        {steps.map((step) => (
          <article className="plan-table-row" key={step.index}>
            <span className="table-order">{step.index + 1}</span>
            <div>
              {step.skills.map((skill) => (
                <button
                  className="skill-link"
                  key={skill}
                  onClick={() => open(skill, step)}
                >
                  {skill}
                </button>
              ))}
            </div>
            <div className="table-types">
              {step.skills.map((skill) => (
                <TypeTag key={skill} type={step.metrics.find(item => item.skill === skill)?.category} />
              ))}
            </div>
            <div>{step.metrics.map(item => <p key={item.skill}><span className="mobile-field"><Term name="contribution" />: </span>+{item.gain}</p>)}</div>
            <div>{step.metrics.map(item => <p key={item.skill}><span className="mobile-field"><Term name="gain" />: </span>+{formatNumber(item.points)} <Term name="point">п.п.</Term></p>)}</div>
            <div>
              {step.skills.map((skill) => (
                <label className="checkbox-only" key={skill}>
                  <input
                    aria-label={`Изучен ${skill}`}
                    type="checkbox"
                    checked={profile.skills.includes(skill)}
                    onChange={() => toggle(skill)}
                  />
                </label>
              ))}
            </div>
            <div>
              {step.skills.map((skill) => (
                <button
                  className="text-link"
                  key={skill}
                  onClick={() => open(skill, step)}
                >
                  {vacancyText(step.metrics.find(item => item.skill === skill)?.gain || 0)}{" "}
                  ↗
                </button>
              ))}
            </div>
          </article>
        ))}
        {!steps.length && (
          <p className="empty-message">
            Нет дополнительных рекомендаций для этого среза.
          </p>
        )}
      </div>
    </section>
  );
}

function LayerPanel({ total, values, selected, choose, processing }) {
  return (
    <section
      className="panel layers plan-layer-filter"
      aria-label="Слои дефицита"
    >
      <h2><Term name="layers" /></h2>
      <p className="small">
        <Term name="layer" /> — число недостающих ключевых навыков. Например, слой 2: для
        каждой вакансии не хватает двух навыков.
      </p>
      {!values.length ? (
        <>
          <p className="empty-layer">Слоёв нет</p>
          <p className="small">
            Вакансий нет. Измените параметры среза.
          </p>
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
