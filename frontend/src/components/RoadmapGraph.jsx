import React from "react";
import Term from "./Term";
import SkillNode from "./SkillNode";
import SkillLabels from "./SkillLabels";
import PlanIcon from "./PlanIcon";
import { percent, vacancyText } from "../data";

export default function RoadmapGraph({
  sequence,
  profile,
  jobs,
  open,
  toggle,
  processing,
  visibleCount,
  showMore,
  basicSkills,
  requested,
  nextNumber,
  filtered,
}) {
  const next = sequence.findIndex(
    (step) =>
      step.number === nextNumber &&
      (step.visibleSkills || step.skills).some(
        (skill) => !profile.skills.includes(skill),
      ),
  );
  return (
    <section
      className="graph-plan journey-graph"
      aria-label="Графический roadmap"
    >
      <h2 className="sr-only">Графический roadmap</h2>
      <ol className="journey-track" aria-label="Последовательность изучения">
        {sequence.slice(0, visibleCount).map((step, index) => (
          <li
            className={`roadmap-step journey-step${index === next ? " is-next" : ""}${step.completed ? " is-complete" : ""}`}
            key={step.id}
            aria-label={`Шаг ${step.number}${step.completed ? " — завершён" : ""}`}
            data-kind={step.foundation ? "foundation" : "recommendation"}
          >
            <div className="journey-rail" aria-hidden="true">
              <span className="journey-number">
                {step.completed ? (
                  <PlanIcon name="check" />
                ) : (
                  String(step.number).padStart(2, "0")
                )}
              </span>
              {index < sequence.length - 1 && (
                <span className="journey-line">
                  <span>↓</span>
                </span>
              )}
            </div>
            <article className="journey-card">
              <div className="journey-card-main">
                <div className="journey-step-meta">
                  <span className="roadmap-step-number">Шаг {step.number}</span>
                  {step.completed ? (
                    <span className="completed-step-label">✓ Завершён</span>
                  ) : (
                    index === next && (
                      <span className="next-step-label">
                        <span />
                        Начните здесь
                      </span>
                    )
                  )}
                  {step.skills.length > 1 && !step.completed && (
                    <span className="journey-bundle">
                      {step.foundation
                        ? "Основа направления"
                        : "Изучайте вместе"}
                    </span>
                  )}
                </div>
                <div className="journey-skills">
                  {(step.visibleSkills || step.skills).map((skill) => {
                    const studied = profile.skills.includes(skill);
                    return (
                      <div
                        className={`journey-skill-item${studied ? " is-studied" : ""}`}
                        key={skill}
                      >
                        <div className="journey-skill-control">
                          {studied ? (
                            <button
                              type="button"
                              className="skill-node studied-skill-name"
                              title={skill}
                              disabled={processing}
                              onClick={() => open(skill)}
                            >
                              {skill}
                            </button>
                          ) : (
                            <SkillNode
                              skill={skill}
                              metric={step.metrics.find(
                                (item) => item.skill === skill,
                              )}
                              step={step.context}
                              profile={profile}
                              jobs={jobs}
                              open={open}
                              disabled={processing}
                            />
                          )}
                          <label className="journey-skill-done">
                            <input
                              type="checkbox"
                              aria-label={`Изучен ${skill}`}
                              checked={studied}
                              disabled={processing}
                              onChange={() => toggle(skill)}
                            />
                            <span className="sr-only">Отметить изученным</span>
                          </label>
                        </div>
                        <SkillLabels
                          basic={basicSkills.includes(skill)}
                          requested={requested.has(skill)}
                          studied={studied}
                        />
                      </div>
                    );
                  })}
                </div>
                {step.visibleSkills?.length < step.skills.length && (
                  <p className="small muted">
                    Показана часть шага. Прогноз учитывает все{" "}
                    {step.skills.length} навыков шага, включая скрытые фильтром.
                  </p>
                )}
                <p className="journey-card-caption">
                  {step.completed
                    ? "Навыки сохранены в ваших знаниях. Чтобы вернуть навык к изучению, снимите галочку."
                    : step.visibleSkills?.every((skill) =>
                          profile.skills.includes(skill),
                        )
                      ? "Показаны изученные навыки шага. Остальные навыки скрыты фильтром."
                      : step.foundation
                        ? "Основа для следующих шагов. Отметьте знакомое — навык останется здесь с галочкой."
                        : step.skills.filter(
                              (skill) => !profile.skills.includes(skill),
                            ).length > 1
                          ? "Эти навыки нужны в сочетании. Откройте любой, чтобы посмотреть вакансии."
                          : step.gain > 0
                            ? "Посмотрите вакансии, для которых пригодится этот навык."
                            : "Этот шаг уменьшает число недостающих навыков."}
                </p>
              </div>
              {step.completed ? (
                <div className="journey-outcome completed-outcome">
                  <PlanIcon name="check" width="28" height="28" />
                  <strong>Шаг завершён</strong>
                  <span>Учтён в текущем охвате</span>
                </div>
              ) : (
                <div className="journey-outcome">
                  <span className="outcome-label">
                    <Term name="coverage">
                      {step.visibleSkills?.length < step.skills.length
                        ? "Охват после полного шага"
                        : "Охват после шага"}
                    </Term>
                  </span>
                  <strong>{percent(step.after, jobs.length)}</strong>
                  <span>
                    {step.after} из {vacancyText(jobs.length)}
                  </span>
                  <span
                    className={`outcome-gain${step.gain ? " has-gain" : ""}`}
                  >
                    {step.gain ? (
                      <>
                        <PlanIcon name="arrow" /> +{vacancyText(step.gain)}
                      </>
                    ) : (
                      "Шаг к следующей цели"
                    )}
                  </span>
                </div>
              )}
            </article>
          </li>
        ))}
      </ol>
      {visibleCount < sequence.length ? (
        <button
          className="journey-more"
          onClick={showMore}
          disabled={processing}
        >
          Показать ещё {Math.min(8, sequence.length - visibleCount)} шагов{" "}
          <span>Осталось {sequence.length - visibleCount}</span>
          <span aria-hidden="true">↓</span>
        </button>
      ) : (
        sequence.length > 0 &&
        !filtered && (
          <div className="journey-finish">
            <span>
              <PlanIcon name="check" />
            </span>
            <div>
              <strong>
                {next < 0 ? "Маршрут пройден" : "Маршрут построен"}
              </strong>
              <p>
                {next < 0
                  ? "Все навыки этого маршрута отмечены изученными."
                  : "Отмечайте изученное — ваш прогресс останется на виду."}
              </p>
            </div>
          </div>
        )
      )}
      {!sequence.length && (
        <div className="journey-empty">
          <PlanIcon name="check" width="32" height="32" />
          <h3>Для этих вакансий всё изучено</h3>
          <p>Можно посмотреть другой уровень или изменить регионы в профиле.</p>
        </div>
      )}
      <p className="journey-footnote">
        Галочка сохраняет навык как изученный; её всегда можно снять. Нажмите на
        название неизученного навыка, чтобы увидеть{" "}
        <Term name="contribution">вклад</Term>,{" "}
        <Term name="gain">прирост охвата</Term> и{" "}
        <Term name="basis">вакансии-основания</Term>. Каждый следующий шаг
        учитывает предыдущие.
      </p>
    </section>
  );
}
