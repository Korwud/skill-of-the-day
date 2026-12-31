import test from "node:test";
import assert from "node:assert/strict";
import {
  planSequence,
  planProgress,
  filterPlanSequence,
} from "../../src/plan-presentation.js";

const profile = { skills: ["Known"] };
const metrics = [
  { skill: "SQL", gain: 0, basisIds: [] },
  { skill: "REST", gain: 0, basisIds: [] },
];
const result = {
  basicSkills: ["Known", "SQL", "REST"],
  remainingBasics: ["SQL", "REST"],
  basics: metrics,
  covered: 1,
  jobs: [
    { required: ["Known"] },
    { required: ["SQL", "REST"] },
    { required: ["SQL", "REST", "Git"] },
  ],
  steps: [
    {
      index: 0,
      skills: ["Git"],
      metrics: [{ skill: "Git", gain: 1, basisIds: ["last"] }],
      beforeCoverage: 2,
      afterCoverage: 3,
      gain: 1,
    },
  ],
};

test("Plan search hides members without changing joint forecasts, evidence context or original step numbers", () => {
  const sequence = planSequence(result, profile);
  const filtered = filterPlanSequence(
    sequence,
    profile.skills,
    "  sql  ",
    "pending",
  );
  assert.equal(filtered.length, 1);
  assert.deepEqual(filtered[0].visibleSkills, ["SQL"]);
  assert.deepEqual(filtered[0].skills, ["Known", "SQL", "REST"]);
  assert.equal(filtered[0].after, 2);
  assert.equal(filtered[0].metrics, metrics);
  assert.deepEqual(
    filterPlanSequence(sequence, profile.skills, "", "learned")[0]
      .visibleSkills,
    ["Known"],
  );
  assert.equal(
    filterPlanSequence(sequence, profile.skills, "git", "all")[0].number,
    2,
  );
  assert.equal(
    filterPlanSequence(sequence, profile.skills, "missing", "all").length,
    0,
  );
});

test("A joint foundation can increase coverage even when individual foundation gains are zero", () => {
  const sequence = planSequence(result, profile);
  assert.equal(sequence.length, 2);
  assert.equal(sequence[0].before, 1);
  assert.equal(sequence[0].after, 2);
  assert.equal(sequence[0].gain, 1);
  assert.equal(
    sequence[0].metrics,
    metrics,
    "per-skill evidence must stay exactly as supplied by the server",
  );
  assert.equal(
    sequence[1].context,
    result.steps[0],
    "do not change the specialist forecast context",
  );
  assert.equal(sequence[1].number, 2);
  assert.equal(
    result.steps[0].index,
    0,
    "display numbering must not mutate server results",
  );
});

test("Completed foundations remain visible and do not duplicate recommendations", () => {
  const updated = { ...result, remainingBasics: [], basics: [] };
  const sequence = planSequence(updated, { skills: ["Known", "SQL", "REST"] });
  assert.deepEqual(
    sequence.map((step) => step.skills),
    [["Known", "SQL", "REST"], ["Git"]],
  );
  assert.equal(sequence[0].number, 1);
  assert.equal(sequence[0].completed, true);
  assert.equal(sequence[1].number, 2);
  assert.equal(sequence[1].after, 3);
});

test("Progress counts each relevant skill once and ignores unrelated profile skills", () => {
  assert.deepEqual(
    planProgress(result, { skills: ["Known", "SQL", "unrelated"] }),
    { learned: 2, total: 4 },
  );
  assert.deepEqual(
    planProgress({ ...result, jobs: [], basicSkills: [] }, profile),
    { learned: 0, total: 0 },
  );
  assert.equal(
    planSequence(
      { ...result, basicSkills: [], remainingBasics: [], steps: [] },
      profile,
    ).length,
    0,
  );
});

test("Completed foundations stay in place without retaining their old forecasts", async () => {
  const { retainCompletedSteps } = await import(
    "../../src/plan-presentation.js"
  );
  const old = planSequence(result, profile);
  const updated = {
    ...result,
    remainingBasics: ["REST"],
    basics: [metrics[1]],
    covered: 1,
  };
  const current = planSequence(updated, { skills: ["Known", "SQL"] });
  const sequence = retainCompletedSteps(
    current,
    old,
    ["Known", "SQL"],
    ["Known", "SQL", "REST", "Git"],
  );
  assert.deepEqual(sequence[0].skills, ["Known", "SQL", "REST"]);
  assert.equal(sequence[0].completed, false);
  assert.deepEqual(
    sequence[0].metrics,
    [metrics[1]],
    "only fresh metrics may be displayed",
  );
  const allFoundations = retainCompletedSteps(
    planSequence({ ...result, remainingBasics: [], basics: [] }, profile),
    sequence,
    ["Known", "SQL", "REST"],
    ["Known", "SQL", "REST", "Git"],
  );
  assert.equal(allFoundations[0].completed, true);
  assert.equal(allFoundations[0].id, sequence[0].id);
  assert.equal(
    allFoundations[0].after,
    undefined,
    "completed steps must not advertise an obsolete coverage forecast",
  );
  assert.equal(allFoundations[1].number, 2);
});

test("Completed specialist steps preserve their anchor and keep the latest pending server context", async () => {
  const { retainCompletedSteps } = await import(
    "../../src/plan-presentation.js"
  );
  const history = [
    { skills: ["Git"], foundation: false },
    { skills: ["Docker"], foundation: false },
  ];
  const docker = {
    id: "step-0",
    skills: ["Docker"],
    metrics: [{ skill: "Docker", gain: 3 }],
    context: { index: 0 },
    foundation: false,
    after: 7,
  };
  const sequence = retainCompletedSteps(
    [docker],
    history,
    ["Git"],
    ["Git", "Docker"],
  );
  assert.deepEqual(
    sequence.map((step) => step.skills),
    [["Git"], ["Docker"]],
  );
  assert.equal(sequence[0].completed, true);
  assert.equal(sequence[1].context, docker.context);
  assert.equal(sequence[1].metrics, docker.metrics);
  assert.equal(sequence[1].after, 7);
  assert.equal(sequence[1].number, 2);
  const undone = retainCompletedSteps(
    [{ ...docker, skills: ["Git"], metrics: [] }, docker],
    sequence,
    [],
    ["Git", "Docker"],
  );
  assert.deepEqual(
    undone.map((step) => step.skills),
    [["Git"], ["Docker"]],
  );
  assert.ok(undone.every((step) => !step.completed));
});

test("A partly completed bundle stays together, while unlearned or out-of-scope history cannot add skills", async () => {
  const { retainCompletedSteps } = await import(
    "../../src/plan-presentation.js"
  );
  const current = [
    { id: "s0", skills: ["Docker"], metrics: [], foundation: false },
  ];
  const history = [
    { skills: ["Git", "Docker"], foundation: false },
    { skills: ["untrusted"], foundation: false },
  ];
  const sequence = retainCompletedSteps(
    current,
    history,
    ["Git", "untrusted"],
    ["Git", "Docker"],
  );
  assert.deepEqual(sequence[0].skills, ["Git", "Docker"]);
  assert.equal(sequence.length, 1);
  assert.equal(sequence[0].completed, false);
  assert.deepEqual(
    retainCompletedSteps(current, history, [], ["Git", "Docker"])[0].skills,
    ["Docker"],
  );
});
