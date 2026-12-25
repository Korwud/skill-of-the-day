import { test } from "node:test";
import assert from "node:assert/strict";
import { authDestination, authPath, skillPath, skillIntent } from "../../src/navigation.js";

const catalog = { skills: [{ code: "csharp", name: "C#" }, { code: "sql", name: "SQL" }] };

test("Skill selection uses stable codes and survives registration and login links", () => {
  const target = "/" + skillPath("csharp", "csharp");
  const register = authPath("register", "#" + target);
  const login = authPath("login", "#/" + register);
  assert.equal(authDestination("#/" + login), target);
  assert.deepEqual(skillIntent("#" + target, catalog), { direction: "csharp", skill: catalog.skills[0] });
});

test("Authentication resumes only internal private pages, never external or script URLs", () => {
  for (const returnTo of ["https://example.com", "//example.com", "/market", "javascript:alert(1)", "/plan#external", "/plan\r\nexternal", "/profile/extra", "/plan?" + "x".repeat(2048)]) {
    assert.equal(authDestination("#/login?" + new URLSearchParams({ returnTo })), "/plan");
  }
  assert.equal(authDestination("#/plan?direction=qa&skill=sql"), "/plan?direction=qa&skill=sql");
  assert.equal(authPath("login", "#/register"), "login");
});

test("Untrusted, repeated or removed catalogue selections cannot change a profile", () => {
  for (const hash of ["#/profile?direction=other&skill=sql", "#/profile?direction=qa&skill=removed",
    "#/profile?direction=qa&skill=sql&skill=csharp", "#/profile?direction=qa&direction=analyst&skill=sql", "#/profile?direction=qa"]) {
    assert.equal(skillIntent(hash, catalog), null);
  }
  assert.equal(skillIntent("#/profile?direction=qa&skill=sql", catalog).skill.name, "SQL");
});
