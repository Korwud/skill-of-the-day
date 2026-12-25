import React, { useEffect, useRef } from "react";
import { requirementTypes, levels } from "../data";
import Term from "./Term";

export function LevelSelect({ value = "all", onChange, disabled = false }) {
  return (
    <label className="level-filter">
      <Term name="level" />
      <select
        aria-label="Уровень"
        value={value}
        disabled={disabled}
        onChange={(event) => onChange(event.target.value)}
      >
        {Object.entries(levels).map(([key, name]) => (
          <option key={key} value={key}>
            {name}
          </option>
        ))}
      </select>
    </label>
  );
}

export const Link = ({ to, children, className = "", ...props }) => (
  <a href={`#/${to}`} className={className} {...props}>
    {children}
  </a>
);
export const TypeTag = ({ type = "required" }) => (
  <span className={`tag tag-${type}`}><Term name={type}>{requirementTypes[type]}</Term></span>
);
export function RequirementLegend({ keySkillsOnly = true }) {
  return (
    <section
      className="panel requirement-legend"
      aria-label="Классификация требований вакансии"
    >
      <h2><Term name="classification" /></h2>
      <div className="legend-tags">
        {(keySkillsOnly ? ["required"] : Object.keys(requirementTypes)).map((type) => (
          <TypeTag key={type} type={type} />
        ))}
      </div>
      {keySkillsOnly && <p className="small">Расчёт по списку ключевых навыков HH. Для охвата нужно изучить все навыки из этого списка. HH не разделяет их на обязательные и желательные; требования из описания здесь не учитываются.</p>}
    </section>
  );
}
export function Modal({ title, close, children, className = "" }) {
  const ref = useRef(null);
  useEffect(() => {
    const previous = document.activeElement;
    ref.current.showModal();
    const original = document.body.style.overflow;
    document.body.style.overflow = "hidden";
    return () => {
      document.body.style.overflow = original;
      if (previous?.isConnected) previous.focus();
    };
  }, []);
  return (
    <dialog
      ref={ref}
      className={`modal ${className}`}
      onCancel={(event) => {
        event.preventDefault();
        close();
      }}
      onClick={(event) => {
        if (event.target !== ref.current) return;
        const bounds = ref.current.getBoundingClientRect();
        if (
          event.clientX < bounds.left ||
          event.clientX > bounds.right ||
          event.clientY < bounds.top ||
          event.clientY > bounds.bottom
        )
          close();
      }}
      aria-labelledby="modal-title"
    >
      <div className="modal-heading">
        <h2 id="modal-title">{title}</h2>
        <button className="button secondary compact" onClick={close} autoFocus>
          Закрыть
        </button>
      </div>
      {children}
    </dialog>
  );
}
export const Notice = ({ children, role = "status", className = "" }) => (
  <div role={role} className={`notice ${className}`}>
    {children}
  </div>
);
export function RouteExample() {
  return (
    <section
      className="route-example panel"
      aria-label="Пример графического roadmap"
    >
      <h2>От основ — к возможностям</h2>
      <ol className="example-route" aria-label="Последовательность изучения">
        {[["SQL", "35%"], ["REST API", "60%"], ["Git", "80%"]].map(([skill, value], index) => (
          <li key={skill}>
            <div className="example-node">
              <span className="example-step">Шаг {index + 1}</span>
              <strong>{skill}</strong>
              <span className="example-coverage"><Term name="coverage" /> {value}</span>
            </div>
            {index < 2 && <div className="flow-arrow" aria-hidden="true">↓</div>}
          </li>
        ))}
      </ol>
      <p className="small">
        Пример: SQL → REST API → Git. Все показатели демонстрационные.
      </p>
    </section>
  );
}
