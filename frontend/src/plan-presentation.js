// Both views use the same sequence. Server steps and per-skill metrics remain
// unchanged; the first card groups the foundations already assumed by the API.
export function planSequence(result, profile) {
  const sequence = [];
  if (result.basicSkills.length) {
    const known = new Set([...profile.skills, ...result.basicSkills]);
    const after = result.jobs.filter((job) =>
      job.required.every((skill) => known.has(skill)),
    ).length;
    sequence.push({
      id: "foundations",
      skills: result.basicSkills,
      metrics: result.basics,
      context: undefined,
      foundation: true,
      before: result.covered,
      after,
      gain: after - result.covered,
    });
  }
  for (const step of result.steps)
    sequence.push({
      id: `step-${step.index}`,
      skills: step.skills,
      metrics: step.metrics,
      context: step,
      foundation: false,
      before: step.beforeCoverage,
      after: step.afterCoverage,
      gain: step.gain,
    });
  return sequence.map((step, index) => ({
    ...step,
    number: index + 1,
    completed: step.skills.every((skill) => profile.skills.includes(skill)),
  }));
}

export function planProgress(result, profile) {
  const relevant = new Set([
    ...result.basicSkills,
    ...result.jobs.flatMap((job) => job.required),
  ]);
  return {
    learned: [...relevant].filter((skill) => profile.skills.includes(skill))
      .length,
    total: relevant.size,
  };
}

// Filter presentation only: never narrow a joint step's calculation context or
// renumber recommendations when some of its members are hidden.
export function filterPlanSequence(sequence, learnedSkills, query, status) {
  const search = query.trim().toLocaleLowerCase("ru");
  const known = new Set(learnedSkills);
  return sequence
    .map((step) => ({
      ...step,
      visibleSkills: step.skills.filter(
        (skill) =>
          skill.toLocaleLowerCase("ru").includes(search) &&
          (status === "learned"
            ? known.has(skill)
            : status === "pending"
              ? !known.has(skill)
              : true),
      ),
    }))
    .filter((step) => step.visibleSkills.length);
}

// Retain checked skills at their previous position, but always use the latest
// server order and metrics for unfinished steps. Completion is read only from
// the saved profile; layout history cannot grant a skill or restore old gains.
export function retainCompletedSteps(
  current,
  history,
  learnedSkills,
  relevantSkills,
) {
  const known = new Set(learnedSkills),
    relevant = new Set(relevantSkills);
  const output = current.map((step) => ({ ...step, skills: [...step.skills] }));
  const placed = new Set(output.flatMap((step) => step.skills));
  for (const [index, previous] of history.entries()) {
    const completed = previous.skills.filter(
      (skill) => known.has(skill) && relevant.has(skill) && !placed.has(skill),
    );
    if (!completed.length) continue;
    completed.forEach((skill) => placed.add(skill));
    const sibling = output.find((step) =>
      previous.foundation
        ? step.foundation
        : !step.foundation &&
          step.skills.some((skill) => previous.skills.includes(skill)),
    );
    if (sibling) {
      const members = new Set([...sibling.skills, ...completed]);
      sibling.skills = [
        ...previous.skills.filter((skill) => members.has(skill)),
        ...sibling.skills.filter((skill) => !previous.skills.includes(skill)),
      ];
      continue;
    }
    const following = history.slice(index + 1).flatMap((step) => step.skills);
    const anchor = following
      .map((skill) => output.findIndex((step) => step.skills.includes(skill)))
      .find((position) => position >= 0);
    const position = previous.foundation ? 0 : (anchor ?? output.length);
    output.splice(position, 0, {
      id: previous.foundation ? "foundations" : `completed-${completed[0]}`,
      skills: completed,
      foundation: previous.foundation,
      metrics: [],
      context: undefined,
    });
  }
  return output.map((step, index) => ({
    ...step,
    id: step.foundation
      ? "foundations"
      : "route:" + [...step.skills].sort().join("\u001f"),
    number: index + 1,
    completed: step.skills.every((skill) => known.has(skill)),
    ...(step.skills.every((skill) => known.has(skill))
      ? { metrics: [], after: undefined, before: undefined, gain: undefined }
      : {}),
  }));
}
