import test, { before, after } from 'node:test';
import assert from 'node:assert/strict';
import { execFile, spawn } from 'node:child_process';
import { promisify } from 'node:util';
import { createServer } from 'node:net';
import { randomUUID } from 'node:crypto';
import { fileURLToPath } from 'node:url';

const exec = promisify(execFile);
const root = fileURLToPath(new URL('../../../../', import.meta.url));
const suffix = randomUUID().replaceAll('-', '');
const container = `skill-day-vacancy-test-${suffix}`;
const database = `skill_day_vacancy_test_${suffix}`;
const password = randomUUID();
let service, base, env, started = false, logs = '';
const run = (file, args, extra = {}) => exec(file, args, { cwd: root, timeout: 90000, maxBuffer: 2_000_000, ...extra });
async function stop() {
  if (service?.exitCode === null) {
    const exited = new Promise(resolve => service.once('exit', resolve)); service.kill('SIGTERM');
    const timer = setTimeout(() => service.kill('SIGKILL'), 5000); await exited; clearTimeout(timer);
  }
}
async function start() {
  const reservation = createServer(); await new Promise(resolve => reservation.listen(0, '127.0.0.1', resolve));
  const port = reservation.address().port; await new Promise(resolve => reservation.close(resolve));
  base = `http://127.0.0.1:${port}`;
  service = spawn('dotnet', ['backend/Services/VacancyService/VacancyService.Api/bin/Release/net10.0/VacancyService.Api.dll', '--urls', base],
    { cwd: root, env, stdio: ['ignore', 'pipe', 'pipe'] });
  service.stdout.on('data', chunk => { logs += chunk; }); service.stderr.on('data', chunk => { logs += chunk; });
  for (let count = 0; count < 150; count++) {
    if (service.exitCode !== null) throw new Error(logs);
    try { if ((await fetch(base + '/health/ready')).ok) return; } catch { /* Binding pending. */ }
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  throw new Error('API did not start: ' + logs);
}
before(async () => {
  try {
    await run('docker', ['run', '-d', '--name', container, '-e', `POSTGRES_DB=${database}`, '-e', `POSTGRES_PASSWORD=${password}`,
      '-p', '127.0.0.1::5432', 'postgres:17-alpine']); started = true;
    for (let count = 0; ; count++) {
      try { await run('docker', ['exec', container, 'pg_isready', '-h', '127.0.0.1', '-U', 'postgres', '-d', database]); break; }
      catch { if (count > 100) throw new Error('Test PostgreSQL did not start'); await new Promise(resolve => setTimeout(resolve, 100)); }
    }
    const inspection = JSON.parse((await run('docker', ['inspect', container])).stdout)[0];
    const port = inspection.NetworkSettings.Ports['5432/tcp'][0].HostPort;
    const connection = `Host=127.0.0.1;Port=${port};Database=${database};Username=postgres;Password=${password};Timeout=2;Command Timeout=3`;
    env = { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development', ConnectionStrings__DefaultConnection: connection,
      Kafka__Enabled: 'false', VACANCY_TEST_CONNECTION: connection, Logging__LogLevel__Default: 'Warning' };
    const skillChecks = await run('dotnet', ['backend/Services/SkillService/tests/Ingestion/bin/Release/net10.0/Ingestion.dll'], { env });
    console.log(skillChecks.stdout.trim());
    const output = await run('dotnet', ['backend/Services/VacancyService/tests/Integration/bin/Release/net10.0/Integration.dll'], { env });
    console.log(output.stdout.trim());
    await start();
  } catch (error) { await stop(); if (started) { await run('docker', ['rm', '-f', '-v', container]); started = false; } throw error; }
});
after(async () => { await stop(); if (started) await run('docker', ['rm', '-f', '-v', container]); });

test('HTTP returns the durable snapshot expected by RecommendationService, without vacancy text', async () => {
  const response = await fetch(base + '/vacancies/snapshots/latest?direction=analyst');
  assert.equal(response.status, 200); assert.equal(response.headers.get('cache-control'), 'no-store');
  const json = await response.json();
  assert.equal(json.schemaVersion, 1); assert.equal(json.vacancies.length, 2);
  assert.deepEqual(json.vacancies.find(job => job.id === 'recognized').required, ['SQL']);
  assert.ok(json.vacancies.every(job => job.areaId === '1'), 'HTTP retains the original HH territory ID');
  assert.equal(json.vacancies.find(job => job.id === 'unrecognized').url, null);
  assert.ok(json.vacancies.every(job => !('description' in job) && !('requirementQuote' in job)));
  assert.match(response.headers.get('x-trace-id'), /^[0-9a-f]{32}$/);
});
test('Collector progress exposes counts and completion independently from public vacancy contents', async () => {
  const snapshot = await fetch(base + '/vacancies/snapshots/latest?direction=analyst').then(r => r.json());
  const progress = await fetch(base + '/vacancies/snapshots/progress?snapshotId=' + snapshot.snapshotId).then(r => r.json());
  const analyst = progress.find(item => item.direction === 'analyst');
  assert.equal(analyst.received, snapshot.vacancies.length); assert.equal(analyst.expected, analyst.received); assert.equal(analyst.complete, true);
  assert.ok(!JSON.stringify(progress).includes('required'));
  for (const query of ['?snapshotId=bad', '?unknown=1']) assert.equal((await fetch(base + '/vacancies/snapshots/progress' + query)).status, 400);
});
test('Absent directions fail explicitly and invalid parameters are rejected', async () => {
  assert.equal((await fetch(base + '/vacancies/snapshots/latest?direction=csharp')).status, 503);
  for (const query of ['', '?direction=bad', '?direction=qa&direction=analyst', '?direction=qa&userId=other'])
    assert.equal((await fetch(base + '/vacancies/snapshots/latest' + query)).status, 400);
});
test('An API process restart preserves the snapshot exactly', async () => {
  const previous = await fetch(base + '/vacancies/snapshots/latest?direction=analyst').then(response => response.json());
  await stop(); await start();
  assert.deepEqual(await fetch(base + '/vacancies/snapshots/latest?direction=analyst').then(response => response.json()), previous);
});
test('History contains only completed snapshots, newest first, and validates its limit', async () => {
  const latest = await fetch(base + '/vacancies/snapshots/latest?direction=analyst').then(r => r.json());
  const response = await fetch(base + '/vacancies/snapshots/history?direction=analyst&limit=3');
  assert.equal(response.status, 200);
  const history = await response.json();
  assert.deepEqual(history[0], latest); assert.ok(history.length > 0 && history.length <= 3);
  assert.deepEqual(history.map(value => value.collectedAt), history.map(value => value.collectedAt).sort().reverse());
  assert.ok(history.every(snapshot => snapshot.vacancies.every(job => !('description' in job))));
  const missing = await fetch(base + '/vacancies/snapshots/history?direction=csharp').then(r => r.json());
  assert.deepEqual(missing, []);
  for (const query of ['?direction=analyst&limit=0', '?direction=analyst&limit=4', '?direction=bad', '?direction=analyst&limit=1&limit=2', '?direction=analyst&limit=invalid'])
    assert.equal((await fetch(base + '/vacancies/snapshots/history' + query)).status, 400, query);
});
test('Swagger documents the snapshot route and health is separate', async () => {
  const document = await fetch(base + '/vacancies/openapi/v1.json').then(response => response.json());
  assert.ok(document.paths['/vacancies/snapshots/latest']); assert.ok(!document.paths['/health/ready']);
  assert.equal((await fetch(base + '/vacancies/swagger/index.html')).status, 200);
});
test('Trace context follows the caller and database failures return 503 without pretending to be empty data', async () => {
  const trace = '0123456789abcdef0123456789abcdef';
  const traced = await fetch(base + '/vacancies/snapshots/latest?direction=analyst', {
    headers: { traceparent: `00-${trace}-0123456789abcdef-01` } });
  assert.equal(traced.status, 200); assert.equal(traced.headers.get('x-trace-id'), trace);
  await run('docker', ['stop', container]);
  assert.equal((await fetch(base + '/health/live')).status, 200);
  assert.equal((await fetch(base + '/health/ready')).status, 503);
  const response = await fetch(base + '/vacancies/snapshots/latest?direction=analyst');
  assert.equal(response.status, 503); assert.match(response.headers.get('content-type'), /problem\+json/);
  assert.ok(!('vacancies' in await response.json()));
});
