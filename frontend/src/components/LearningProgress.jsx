import React, { useId } from "react";

export default function LearningProgress({ learned, total, label = "Изучение базовых навыков" }) {
  const id = useId();
  const percentage = total ? Math.round(learned / total * 100) : 0;
  return <div className="learning-progress">
    <label htmlFor={id}>{label}: <strong>{percentage}%</strong></label>
    <progress id={id} value={learned} max={total || 1}
      aria-valuetext={total ? `${learned} из ${total} · ${percentage}%` : "Навыков нет"} />
    <span className="small">{learned} из {total} изучено</span>
  </div>;
}
