import { useEffect, useMemo, useRef } from "react";
import { planSequence, retainCompletedSteps } from "../plan-presentation";

function readHistory(key) {
  try {
    const value = JSON.parse(sessionStorage.getItem(key));
    if (
      !Array.isArray(value) ||
      value.length > 2049 ||
      value.some(
        (step) =>
          !step ||
          typeof step.foundation !== "boolean" ||
          !Array.isArray(step.skills) ||
          step.skills.length > 2048 ||
          step.skills.some(
            (skill) =>
              typeof skill !== "string" || !skill.length || skill.length > 255,
          ),
      ) ||
      value.reduce((count, step) => count + step.skills.length, 0) > 4096
    )
      return [];
    return value;
  } catch {
    return [];
  }
}

export default function usePlanSequence(result, profile, processing) {
  const key =
    "skill-day-route:" +
    JSON.stringify([
      profile.userId,
      profile.direction,
      profile.level,
      [...profile.regions].sort(),
      result.snapshotId,
      result.selectedLayer,
    ]);
  const history = useRef(null);
  if (history.current?.key !== key)
    history.current = { key, steps: readHistory(key) };
  const sequence = useMemo(
    () =>
      retainCompletedSteps(
        planSequence(result, profile),
        history.current.steps,
        profile.skills,
        [...result.basicSkills, ...result.jobs.flatMap((job) => job.required)],
      ),
    [result, profile.skills, key],
  );
  useEffect(() => {
    if (processing || result.profileVersion !== profile.version) return;
    const steps = sequence.map((step) => ({
      skills: step.skills,
      foundation: step.foundation,
    }));
    history.current = { key, steps };
    // Only layout names are kept in this tab, never forecasts, vacancy payloads,
    // credentials or authoritative learned status. The key isolates users/scopes.
    try {
      sessionStorage.setItem(key, JSON.stringify(steps));
    } catch {
      /* Layout still works when storage is disabled. */
    }
  }, [sequence, key, processing, result.profileVersion, profile.version]);
  return sequence;
}
