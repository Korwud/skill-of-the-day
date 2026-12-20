import assert from "node:assert/strict";
import { execFile } from "node:child_process";
import { promisify } from "node:util";
import { fileURLToPath } from "node:url";
import { account, password } from "./helpers.mjs";
const { client } = await account();
const before = await client.call("/.well-known/jwks.json", undefined, {
  method: "GET",
  expected: 200,
});
const upgrade = process.argv.includes("--upgrade");
await promisify(execFile)("docker", upgrade
  ? ["compose", "up", "-d", "--no-deps", "--wait", "auth-service"]
  : ["compose", "restart", "auth-service"], {
  cwd: fileURLToPath(new URL("../../../../", import.meta.url)),
});
let ready = false;
for (let i = 0; i < 60; i++) {
  try {
    const response = await client.call("/me", undefined, {
      method: "GET",
      auth: true,
    });
    if (response.status === 200) {
      ready = true;
      break;
    }
  } catch {}
  await new Promise((resolve) => setTimeout(resolve, 500));
}
assert.ok(ready, "Existing access token must survive a container restart");
const after = await client.call("/.well-known/jwks.json", undefined, {
  method: "GET",
  expected: 200,
});
assert.deepEqual(after.json, before.json);
await client.call("/refresh", undefined, { expected: 200 });
await client.call(
  "/account",
  { currentPassword: password },
  { method: "DELETE", auth: true, expected: 204 },
);
console.log(
  `PASS: users, sessions, signing keys and refresh tokens survive ${upgrade ? "a container upgrade" : "a restart"}`,
);
