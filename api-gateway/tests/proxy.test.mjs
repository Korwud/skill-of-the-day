import test, { before, after } from "node:test";
import assert from "node:assert/strict";
import { createServer } from "node:http";
import { spawn } from "node:child_process";
import { fileURLToPath } from "node:url";

const project = fileURLToPath(new URL("../src/ApiGateway/", import.meta.url));
let backend, gateway, base, port, logs = "", lastRequest;
const healthBackends = [], healthModes = {}, healthRequests = [];

async function listen(server, selectedPort = 0) {
  await new Promise((resolve, reject) => {
    server.once("error", reject);
    server.listen(selectedPort, "127.0.0.1", resolve);
  });
  return server.address().port;
}
async function close(server) {
  server.closeAllConnections();
  await new Promise((resolve, reject) => server.close(error => error ? reject(error) : resolve()));
}

before(async () => {
  backend = createServer(async (request, response) => {
    let body = "";
    for await (const chunk of request) body += chunk;
    lastRequest = { method: request.method, url: request.url, headers: request.headers, body };
    if (request.url === "/health/ready") {
      healthRequests.push({ name: "auth", headers: request.headers });
      response.writeHead(200, { "Content-Type": "application/json" });
      return response.end('{"status":"ready"}');
    }
    if (request.url === "/auth/slow") return;
    if (request.url === "/auth/refresh") {
      response.writeHead(200, {
        "Content-Type": "application/json",
        "Cache-Control": "no-store",
        "Set-Cookie": "skill-day.refresh=rotated; Path=/api/auth; HttpOnly; SameSite=Strict",
      });
      return response.end('{"accessToken":"upstream-token"}');
    }
    if (request.url === "/auth/me") {
      response.writeHead(401, { "Content-Type": "application/problem+json", "WWW-Authenticate": "Bearer" });
      return response.end('{"status":401,"title":"Upstream authentication required"}');
    }
    response.writeHead(request.method === "DELETE" ? 204 : 200, { "Content-Type": "application/json" });
    response.end(request.method === "DELETE" ? undefined : JSON.stringify(lastRequest));
  });
  port = await listen(backend);
  const addresses = {};
  for (const name of ["profile", "skills", "recommendations", "market", "vacancies"]) {
    const server = createServer((request, response) => {
      if (request.url !== "/health/ready") return backend.listeners("request")[0](request, response);
      healthRequests.push({ name, headers: request.headers });
      const mode = healthModes[name] || 200;
      if (mode === "slow") return;
      response.writeHead(mode, { "Content-Type": "application/json", ...(mode === 302 ? { Location: "/redirected-health" } : {}) });
      response.end('{"status":"ready","internal":"PRIVATE_HEALTH_RESPONSE"}');
    });
    healthBackends.push(server);
    addresses[name] = `http://127.0.0.1:${await listen(server)}/`;
  }
  const reservation = createServer();
  const gatewayPort = await listen(reservation);
  await close(reservation);
  base = `http://127.0.0.1:${gatewayPort}`;
  gateway = spawn("dotnet", ["bin/Release/net10.0/ApiGateway.dll", "--urls", base], {
    cwd: project,
    env: {
      ...process.env,
      ASPNETCORE_ENVIRONMENT: "Development",
      ReverseProxy__Clusters__auth__Destinations__primary__Address: `http://127.0.0.1:${port}/`,
      ReverseProxy__Clusters__profile__Destinations__primary__Address: addresses.profile,
      ReverseProxy__Clusters__skills__Destinations__primary__Address: addresses.skills,
      ReverseProxy__Clusters__recommendations__Destinations__primary__Address: addresses.recommendations,
      ReverseProxy__Clusters__market__Destinations__primary__Address: addresses.market,
      ReverseProxy__Clusters__vacancies__Destinations__primary__Address: addresses.vacancies,
      ReverseProxy__Clusters__collection__Destinations__primary__Address: `http://127.0.0.1:${port}/`,
      ReverseProxy__Clusters__auth__HttpRequest__ActivityTimeout: "00:00:01",
    },
    stdio: ["ignore", "pipe", "pipe"],
  });
  gateway.stdout.on("data", chunk => { logs += chunk; });
  gateway.stderr.on("data", chunk => { logs += chunk; });
  const deadline = Date.now() + 20000;
  while (Date.now() < deadline) {
    if (gateway.exitCode !== null) throw new Error("Gateway failed to start: " + logs);
    try {
      if ((await fetch(base + "/health/live")).ok) return;
    } catch { /* Wait for Kestrel to bind the port. */ }
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  throw new Error("Gateway startup timed out: " + logs);
});

after(async () => {
  if (gateway && gateway.exitCode === null) {
    const stopped = new Promise(resolve => gateway.once("exit", resolve));
    gateway.kill("SIGTERM");
    const timer = setTimeout(() => gateway.kill("SIGKILL"), 5000);
    await stopped;
    clearTimeout(timer);
  }
  if (backend?.listening) await close(backend);
  for (const server of healthBackends) if (server.listening) await close(server);
});

test("Gateway preserves the method, query, JSON body, Bearer, cookie and Origin while removing /api once", async () => {
  const response = await fetch(base + "/api/auth/confirm-email?marker=example%2Bvalue", {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      Authorization: "Bearer transport-test",
      Cookie: "skill-day.refresh=transport-cookie",
      Origin: "http://127.0.0.1:8080",
      Forwarded: "for=203.0.113.77;proto=https",
      "X-Request-ID": "client-controlled",
    },
    body: JSON.stringify({ code: "query-and-body-secret", userId: "sample" }),
  });
  assert.equal(response.status, 200);
  const received = await response.json();
  assert.equal(received.url, "/auth/confirm-email?marker=example%2Bvalue");
  assert.equal(received.method, "POST");
  assert.deepEqual(JSON.parse(received.body), { code: "query-and-body-secret", userId: "sample" });
  assert.equal(received.headers.authorization, "Bearer transport-test");
  assert.equal(received.headers.cookie, "skill-day.refresh=transport-cookie");
  assert.equal(received.headers.origin, "http://127.0.0.1:8080");
  assert.equal(received.headers.forwarded, undefined);
  assert.match(response.headers.get("x-request-id"), /^[a-f0-9]{32}$/);
  assert.equal(received.headers["x-request-id"], response.headers.get("x-request-id"));
  assert.equal(response.headers.get("x-trace-id"), response.headers.get("x-request-id"));
  assert.match(received.headers.traceparent, new RegExp(`^00-${response.headers.get("x-trace-id")}-[a-f0-9]{16}-[a-f0-9]{2}$`));
  assert.equal(parseInt(received.headers.traceparent.split("-")[3], 16) & 1, 1);
});

test("Refresh preserves Set-Cookie attributes and response cache policy", async () => {
  const response = await fetch(base + "/api/auth/refresh", { method: "POST", headers: { Origin: base } });
  assert.equal(response.status, 200);
  assert.equal((await response.json()).accessToken, "upstream-token");
  assert.equal(response.headers.get("set-cookie"), "skill-day.refresh=rotated; Path=/api/auth; HttpOnly; SameSite=Strict");
  assert.equal(response.headers.get("cache-control"), "no-store");
});

test("Profile routes preserve the version and Bearer token while removing /api once", async () => {
  const response = await fetch(base + "/api/profile/me", {
    method: "PUT", headers: { "Content-Type": "application/json", Authorization: "Bearer profile-transport" },
    body: JSON.stringify({ direction: "analyst", version: 3, skills: ["SQL"] }),
  });
  assert.equal(response.status, 200);
  const received = await response.json();
  assert.equal(received.url, "/profile/me");
  assert.equal(received.headers.authorization, "Bearer profile-transport");
  assert.equal(JSON.parse(received.body).version, 3);
  assert.equal(received.headers["x-request-id"], response.headers.get("x-trace-id"));
});

test("Service status codes, authentication challenges and DELETE responses survive proxying", async () => {
  const denied = await fetch(base + "/api/auth/me");
  assert.equal(denied.status, 401);
  assert.equal(denied.headers.get("www-authenticate"), "Bearer");
  assert.equal((await denied.json()).title, "Upstream authentication required");
  const deleted = await fetch(base + "/api/auth/account", { method: "DELETE", body: '{"currentPassword":"test"}' });
  assert.equal(deleted.status, 204);
  assert.equal(lastRequest.method, "DELETE");
  assert.equal(await deleted.text(), "");
});

test("Unknown API routes return JSON 404 and cannot reach internal Auth health endpoints", async () => {
  for (const path of ["/api/not-connected", "/auth/me", "/api/health/not-exposed", "/api/other/openapi.json"]) {
    const response = await fetch(base + path);
    assert.equal(response.status, 404, path);
    assert.match(response.headers.get("content-type"), /application\/problem\+json/);
    const body = await response.json();
    assert.equal(body.status, 404);
    assert.equal(body.requestId, response.headers.get("x-request-id"));
  }
});

test("JWKS and OpenAPI paths are forwarded without being consumed as static files", async () => {
  for (const suffix of ["/.well-known/jwks.json", "/openapi/v1.json"]) {
    const response = await fetch(base + "/api/auth" + suffix);
    assert.equal(response.status, 200);
    assert.equal((await response.json()).url, "/auth" + suffix);
  }
});

test("An unresponsive service returns JSON 504 instead of an HTML error page", async () => {
  const response = await fetch(base + "/api/auth/slow");
  assert.equal(response.status, 504);
  assert.match(response.headers.get("content-type"), /application\/problem\+json/);
  assert.equal((await response.json()).requestId, response.headers.get("x-request-id"));
});

test("Health report checks all six services without forwarding credentials or exposing origins and bodies", async () => {
  healthRequests.length = 0;
  const response = await fetch(base + "/api/health/services", {
    headers: { Authorization: "Bearer health-visitor-secret", Cookie: "private=health-cookie" },
  });
  assert.equal(response.status, 200);
  assert.equal(response.headers.get("cache-control"), "no-store");
  assert.match(response.headers.get("x-request-id"), /^[a-f0-9]{32}$/);
  const body = await response.text(), report = JSON.parse(body);
  assert.equal(report.status, "ready");
  assert.ok(Number.isFinite(Date.parse(report.checkedAt)));
  assert.deepEqual(report.services.map(service => service.name), ["auth", "profile", "skills", "recommendations", "market", "vacancies"]);
  for (const service of report.services) {
    assert.equal(service.status, "ready"); assert.equal(service.statusCode, 200);
    assert.ok(service.durationMs >= 0);
  }
  assert.equal(healthRequests.length, 6);
  for (const { headers } of healthRequests) {
    assert.equal(headers.authorization, undefined); assert.equal(headers.cookie, undefined);
  }
  for (const secret of ["127.0.0.1", "PRIVATE_HEALTH_RESPONSE", "health-visitor-secret", "health-cookie"])
    assert.ok(!body.includes(secret));
});

test("Failure of any non-Auth service fails readiness; liveness stays independent and recovery is detected", async () => {
  for (const name of ["profile", "skills", "recommendations", "market", "vacancies"]) {
    try {
      healthModes[name] = 503;
      assert.equal((await fetch(base + "/api/health/ready")).status, 503);
      assert.equal((await fetch(base + "/health/ready")).status, 503);
      assert.equal((await fetch(base + "/api/health/live")).status, 200);
      const response = await fetch(base + "/api/health/services");
      assert.equal(response.status, 503);
      const report = await response.json();
      assert.equal(report.status, "unavailable");
      assert.deepEqual(report.services.filter(service => service.status !== "ready").map(service => service.name), [name]);
    } finally { delete healthModes[name]; }
    assert.equal((await fetch(base + "/api/health/ready")).status, 200);
  }
});

test("Readiness does not follow redirects and parallel stalled probes finish within one timeout", async () => {
  try {
    healthModes.profile = 302;
    const redirected = await fetch(base + "/api/health/services");
    assert.equal(redirected.status, 503);
    assert.equal((await redirected.json()).services.find(service => service.name === "profile").statusCode, 302);
    for (const name of ["profile", "skills", "recommendations", "market", "vacancies"]) healthModes[name] = "slow";
    const started = Date.now();
    const stalled = await fetch(base + "/api/health/services");
    assert.equal(stalled.status, 503);
    assert.ok(Date.now() - started < 6500, "Probes must run in parallel, not take three sequential timeouts");
    const report = await stalled.json();
    for (const service of report.services.filter(service => service.name !== "auth")) {
      assert.equal(service.status, "unavailable"); assert.equal(service.statusCode, null);
    }
  } finally { for (const name of ["profile", "skills", "recommendations", "market", "vacancies"]) delete healthModes[name]; }
});

test("Collection admin routes preserve sessions without exposing the internal collector or snapshot progress", async () => {
  const response = await fetch(base + '/api/collection/admin/status', { headers: { Authorization: 'Bearer collection-test' } });
  const result = await response.json();
  assert.equal(response.status, 200); assert.equal(result.url, '/collection/admin/status');
  assert.equal(result.headers.authorization, 'Bearer collection-test');
  const queued = await fetch(base + '/api/collection/admin/runs', { method: 'POST' });
  assert.equal((await queued.json()).url, '/collection/admin/runs');
  for (const route of ['/api/vacancies/snapshots/progress', '/api/v1/collector/collect', '/api/collection/health/ready'])
    assert.equal((await fetch(base + route)).status, 404);
});

test("Public market statistics pass through the gateway without exposing dictionary writes", async () => {
  const response = await fetch(base + '/api/market/statistics?direction=analyst&level=junior');
  assert.equal(response.status, 200);
  assert.equal((await response.json()).url, '/market/statistics?direction=analyst&level=junior');
  const regions = await fetch(base + '/api/market/regions');
  assert.equal(regions.status, 200); assert.equal((await regions.json()).url, '/market/regions');
  for (const [path, method] of [['/api/market/statistics', 'POST'], ['/api/market/regions', 'POST'], ['/api/internal/regions/resolve', 'POST'], ['/api/v1/regions', 'DELETE'], ['/api/market/api/v1/regions', 'DELETE']])
    assert.ok([404, 405].includes((await fetch(base + path, { method })).status));
});

test("Vacancy review routes forward updates but snapshots and private health remain internal", async () => {
  const response = await fetch(base + '/api/vacancies/admin/reviews/123', { method: 'PUT',
    headers: { Authorization: 'Bearer vacancy-transport', 'content-type': 'application/json' },
    body: JSON.stringify({ needsReview: true, excluded: false, revision: 3 }) });
  assert.equal(response.status, 200);
  const received = await response.json();
  assert.equal(received.url, '/vacancies/admin/reviews/123');
  assert.equal(received.headers.authorization, 'Bearer vacancy-transport');
  assert.equal(JSON.parse(received.body).revision, 3);
  assert.equal((await fetch(base + '/api/vacancies/openapi/v1.json')).status, 200);
  for (const path of ['/api/vacancies/snapshots/latest?direction=analyst','/api/vacancies/health/ready','/api/internal/vacancies'])
    assert.equal((await fetch(base + path)).status, 404);
});

test("Backend failure gives JSON 502, failed readiness and an independent live endpoint", async () => {
  assert.equal((await fetch(base + "/api/health/ready")).status, 200);
  await close(backend);
  const response = await fetch(base + "/api/auth/me");
  assert.equal(response.status, 502);
  assert.match(response.headers.get("content-type"), /application\/problem\+json/);
  const problem = await response.json();
  assert.equal(problem.status, 502);
  assert.equal(problem.requestId, response.headers.get("x-request-id"));
  assert.equal(response.headers.get("cache-control"), "no-store");
  assert.equal((await fetch(base + "/health/ready")).status, 503);
  assert.equal((await fetch(base + "/health/live")).status, 200);
  assert.ok(!logs.includes("query-and-body-secret"));
  assert.ok(!logs.includes("transport-cookie"));
  assert.ok(!logs.includes("Bearer transport-test"));
  assert.ok(!logs.includes("marker=example"));
});
