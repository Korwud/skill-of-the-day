import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { randomBytes } from "node:crypto";
import { fileURLToPath } from "node:url";

// A fresh, uniquely named database inside the existing local PostgreSQL container.
// No application databases or volumes are removed or restored.
const project = fileURLToPath(new URL("../../", import.meta.url));
const database = "skill_day_migration_test_" + randomBytes(6).toString("hex");
function sql(statement, db = "postgres") {
  return execFileSync("docker", ["compose", "exec", "-T", "auth-db", "psql", "-v", "ON_ERROR_STOP=1", "-U", "auth", "-d", db, "-tA"],
    { cwd: project, input: statement, encoding: "utf8" }).trim();
}
function migrate(service, key) {
  const container = `${database}_${service}`;
  try {
    execFileSync("docker", ["compose", "run", "--rm", "--name", container, "--no-deps", "-T", "-e",
      `ConnectionStrings__${key}=Host=auth-db;Database=${database};Username=auth${key === "AuthDb" ? ";GSS Encryption Mode=Disable" : ""}`, service, "--migrate"],
    { cwd: project, encoding: "utf8", timeout: 90000, maxBuffer: 2 * 1024 * 1024 });
  } catch (error) {
    console.error(String(error.stdout || "").slice(-3000));
    throw error;
  } finally {
    // A timed-out Docker client may leave its one-off container running.
    try { execFileSync("docker", ["rm", "-f", container], { stdio: "ignore", timeout: 10000 }); } catch { /* Already removed by --rm. */ }
  }
}
let created = false;
try {
  sql(`CREATE DATABASE "${database}";`);
  created = true;
  for (let pass = 1; pass <= 2; pass++) {
    migrate("auth-service", "AuthDb");
    migrate("profile-service", "ProfileDb");
    migrate("skill-service", "SkillDb");
    assert.equal(sql('SELECT count(*) FROM auth."__EFMigrationsHistory";', database), "2");
    assert.equal(sql("SELECT data_type FROM information_schema.columns WHERE table_schema='profile' AND table_name='user_profiles' AND column_name='user_id';", database), "uuid");
    assert.equal(sql("SELECT count(*) FROM skill.skills;", database), "18");
    assert.ok(Number(sql("SELECT count(*) FROM skill.skill_directions WHERE NOT is_basic;", database)) > 0);
    console.log(`PASS: Auth/Profile/Skill migrations and demo catalogue bootstrap, pass ${pass}`);
  }
} finally {
  if (created) sql(`DROP DATABASE "${database}" WITH (FORCE);`);
}
