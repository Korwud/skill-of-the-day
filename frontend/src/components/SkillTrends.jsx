import React from "react";
import { requirementTypes } from "../data";
import { marketDate } from "./MarketData";
import Term from "./Term";

export default function SkillTrends({ snapshots, intervalDays }) {
  const skills = snapshots.at(-1)?.values || [];
  const available = snapshots.length >= 2 && skills.length > 0;
  const maximum = Math.max(1, ...snapshots.flatMap(snapshot => snapshot.values.map(value => value.count)));
  return <section className="panel trends">
    <h2><Term name="trends">Тренды навыков по срезам</Term></h2>
    {!available ? <p className="empty-message">{snapshots.length < 2
      ? "Для сравнения нужны хотя бы два завершённых среза. История появится после следующего успешного сбора."
      : "Нет навыков для сравнения по выбранным фильтрам."}</p> : <div className="trend-layout">
      <div className="chart-legend" aria-label="Легенда диаграммы">
        {skills.map(({ skill, category }, series) => <p key={skill}>
          <span className={`chart-key series-${series}`} aria-hidden="true" />{skill} · {requirementTypes[category]}
        </p>)}
      </div>
      <figure className="trend-chart" aria-label="Динамика числа вакансий с навыком">
        <figcaption>Количество вакансий · тип требования указан в легенде</figcaption>
        <div className="chart-groups">
          {snapshots.map(({ snapshotId, date, values }) => <div className="chart-group" key={snapshotId}>
            <div className="chart-bars">
              {values.map(({ skill, count }, series) => <div className="chart-bar-column" key={skill}>
                <span className="chart-value" aria-hidden="true" style={{ bottom: `calc(${count / maximum * 100}% + 4px)` }}>{count}</span>
                <div className={`chart-bar series-${series}`} role="img" aria-label={`${skill}, ${marketDate(date)}: ${count}`}
                  data-count={count} style={{ height: `${count / maximum * 100}%` }} />
              </div>)}
            </div>
            <span className="small">{marketDate(date)}</span>
          </div>)}
        </div>
      </figure>
    </div>}
    <p className="small muted">Показаны только сохранённые срезы. Плановый интервал обновления — {intervalDays} дней.</p>
  </section>;
}
