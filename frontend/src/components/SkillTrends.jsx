import React from "react";
import { UPDATE_INTERVAL_DAYS } from "../data";
import Term from "./Term";

export default function SkillTrends({ jobs }) {
  const skills = ["SQL", "REST API"];
  const snapshots = ["10.10", "15.10", "20.10"].map((date, index) => ({
    date,
    values: skills.map(skill => ({
      skill, count: Math.max(0, jobs.filter(job => job.required.includes(skill)).length - (2 - index) * 3),
    })),
  }));
  // Общая линейная шкала: одинаковому числу вакансий соответствует одинаковая высота.
  const maximum = Math.max(1, ...snapshots.flatMap(snapshot => snapshot.values.map(value => value.count)));
  return <section className="panel trends">
    <h2><Term name="trends">Тренды навыков по срезам</Term></h2>
    <div className="trend-layout">
      <div className="chart-legend" aria-label="Легенда диаграммы">
        {skills.map((skill, series) => <p key={skill}><span className={`chart-key series-${series}`} aria-hidden="true" />{skill}</p>)}
      </div>
      <figure className="trend-chart" aria-label="Динамика числа вакансий с требованием">
        <figcaption>SQL и REST API · <Term name="requirement">вакансий с требованием</Term></figcaption>
        <div className="chart-groups">
          {snapshots.map(({ date, values }) => <div className="chart-group" key={date}>
            <div className="chart-bars">
              {values.map(({ skill, count }, series) => <div className="chart-bar-column" key={skill}>
                <span className="chart-value" aria-hidden="true" style={{ bottom: `calc(${count / maximum * 100}% + 4px)` }}>{count}</span>
                <div className={`chart-bar series-${series}`} role="img" aria-label={`${skill}, ${date}: ${count}`}
                  data-count={count} style={{ height: `${count / maximum * 100}%` }} />
              </div>)}
            </div>
            <span className="small">{date}</span>
          </div>)}
        </div>
      </figure>
    </div>
    <p className="small muted">Демонстрационные срезы. Обновление данных — каждые {UPDATE_INTERVAL_DAYS} дней. Высота столбика пропорциональна числу вакансий; нулю соответствует нулевая высота.</p>
  </section>;
}
