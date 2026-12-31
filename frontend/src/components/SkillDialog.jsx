import Term from "./Term";
import React, { useEffect, useRef, useState } from "react";
import { Modal, TypeTag } from "./UI";
import SkillLabels from "./SkillLabels";
import { percent, safeExternalUrl, vacancyText } from "../data";

export default function SkillDialog({
  selection,
  profile,
  jobs,
  toggle,
  close,
}) {
  const [query, setQuery] = useState("");
  const [limit, setLimit] = useState(25);
  const list = useRef(null);
  useEffect(() => {
    setQuery("");
    setLimit(25);
  }, [selection.skill]);
  useEffect(() => {
    setLimit(25);
    if (list.current) list.current.scrollTop = 0;
  }, [query]);
  if (selection.studied)
    return (
      <Modal title="Изученный навык" close={close} className="skill-dialog">
        <h3 className="selected-skill-name">{selection.skill}</h3>
        <SkillLabels
          basic={selection.basic}
          requested={selection.requested}
          studied={profile.skills.includes(selection.skill)}
        />
        <p className="context-note">
          {profile.skills.includes(selection.skill)
            ? "Навык сохранён в ваших знаниях и учитывается при расчёте охвата. Чтобы вернуть его к изучению, снимите галочку."
            : "Отметка снята. После закрытия карточки навык снова будет доступен для изучения в плане."}
        </p>
        <label className="checkbox-row">
          <input
            type="checkbox"
            checked={profile.skills.includes(selection.skill)}
            onChange={() => toggle(selection.skill)}
          />
          Отметить навык изученным
        </label>
      </Modal>
    );
  const { skill, step, metric } = selection;
  const { before, after } = metric;
  const ids = new Set(metric.basisIds);
  const basis = jobs.filter((job) => ids.has(job.id));
  const search = query.trim().toLocaleLowerCase("ru");
  const matches = basis.filter((job) =>
    [job.title, ...job.required].some((value) =>
      value.toLocaleLowerCase("ru").includes(search),
    ),
  );
  return (
    <Modal title="Навык в вашем плане" close={close} className="skill-dialog">
      <h3 className="selected-skill-name">{skill}</h3>
      <div className="skill-classification">
        <TypeTag type={metric.category} />
        <span>
          <Term name="contribution" />: +{basis.length}{" "}
          {vacancyText(basis.length).split(" ").slice(1).join(" ")}
        </span>
      </div>
      <section className="coverage-comparison" aria-label="Охват до и после">
        <h3>
          <Term name="coverage" /> до → после
        </h3>
        <p>
          {before} из {jobs.length} ({percent(before, jobs.length)}){" "}
          <span aria-hidden="true">→</span> {after} из {jobs.length} (
          {percent(after, jobs.length)})
        </p>
      </section>
      <p className="context-note">
        {step
          ? `Прогноз шага ${selection.stepNumber ?? step.index + 1}: предыдущие шаги${step.skills.length > 1 ? " и остальные навыки этого совместного шага" : ""} учитываются.`
          : "Прогноз относительно ваших текущих изученных навыков."}
      </p>
      <label className="checkbox-row">
        <input
          type="checkbox"
          checked={profile.skills.includes(skill)}
          onChange={() => toggle(skill)}
        />
        Отметить навык изученным
      </label>
      <h3>
        <Term name="basis" /> · {basis.length}
      </h3>
      <section className="vacancy-examples panel">
        <h4>Примеры вакансий</h4>
        {basis.length > 0 && (
          <div className="basis-search">
            <label>
              Найти вакансию-основание
              <input
                type="search"
                aria-label="Поиск вакансий-оснований"
                placeholder="Название вакансии или ключевой навык"
                maxLength={255}
                value={query}
                onChange={(event) => setQuery(event.target.value)}
              />
            </label>
            <p className="small muted" aria-live="polite">
              Найдено: {matches.length} из {basis.length} · показано:{" "}
              {Math.min(limit, matches.length)}. Поиск не меняет вклад навыка и
              охват.
            </p>
          </div>
        )}
        <div className="vacancy-scroll" ref={list}>
          {matches.slice(0, limit).map((job) => {
            const url = safeExternalUrl(job.url);
            return (
              <article className="vacancy-example" key={job.id}>
                <div className="vacancy-title">
                  <strong>{job.title}</strong>
                  {url ? (
                    <a href={url} target="_blank" rel="noopener noreferrer">
                      Открыть ↗
                    </a>
                  ) : (
                    <span className="small muted">
                      {job.id}
                      {selection.source === "demo"
                        ? " · демо"
                        : " · ссылка недоступна"}
                    </span>
                  )}
                </div>
                <p className="small">Ключевые навыки вакансии</p>
                <ul className="required-skills">
                  {job.required.map((required) => (
                    <li
                      className={
                        profile.skills.includes(required) ? "studied" : ""
                      }
                      key={required}
                    >
                      <span className="skill-check" aria-hidden="true">
                        {profile.skills.includes(required) ? "✓" : "○"}
                      </span>
                      <span>
                        {required}
                        <span className="sr-only">
                          {" "}
                          —{" "}
                          {profile.skills.includes(required)
                            ? "изучен"
                            : "не изучен"}
                        </span>
                      </span>
                    </li>
                  ))}
                </ul>
              </article>
            );
          })}
          {!basis.length && (
            <p>
              Этот навык отдельно пока не открывает новых вакансий. Для части
              вакансий нужно изучить несколько связанных навыков.
            </p>
          )}
          {basis.length > 0 && !matches.length && (
            <div className="basis-empty">
              <p>Вакансии по запросу не найдены.</p>
              <button
                type="button"
                className="button secondary compact"
                onClick={() => setQuery("")}
              >
                Сбросить поиск вакансий
              </button>
            </div>
          )}
        </div>
        {matches.length > limit && (
          <button
            type="button"
            className="button secondary compact"
            onClick={() => setLimit((value) => value + 25)}
          >
            Показать ещё вакансии ({Math.min(25, matches.length - limit)})
          </button>
        )}
        <p className="small muted">
          {vacancyText(basis.length)}.
          {selection.source === "demo"
            ? " В демонстрационных данных внешних ссылок нет."
            : ""}
        </p>
      </section>
    </Modal>
  );
}
