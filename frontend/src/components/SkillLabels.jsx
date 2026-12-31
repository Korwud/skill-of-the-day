import React from "react";
import Term from "./Term";

export default function SkillLabels({ basic, requested, studied = false }) {
  return (
    <span className="journey-skill-labels">
      {basic && (
        <span className="skill-origin origin-basic">
          <Term name="basic">Базовый</Term>
        </span>
      )}
      {requested && (
        <span className="skill-origin origin-key">
          <Term name="required">Ключевой</Term>
        </span>
      )}
      {studied && <span className="skill-origin origin-studied">✓ Изучен</span>}
    </span>
  );
}
