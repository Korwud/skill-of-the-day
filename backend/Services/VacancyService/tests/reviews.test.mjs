import test, { before, after } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { spawn, execFile } from 'node:child_process';
import { promisify } from 'node:util';
import { randomUUID } from 'node:crypto';
import { fileURLToPath } from 'node:url';

// Real Vacancy/Recommendation/Market APIs and an isolated PostgreSQL.
// Only the Auth/Profile/catalog HTTP boundaries are fixtures; no main-stack data is changed.
const run = promisify(execFile), root = fileURLToPath(new URL('../../../../', import.meta.url));
const container = 'skill-day-vacancy-reviews-' + randomUUID().slice(0, 8), password = randomUUID(), actor = randomUUID();
const database = 'vacancy_reviews_test', children = [];
let source, base, planBase, marketBase, vacancy, env, started = false, authMode = 'ok', logs = '';
const sql = async statement => (await run('docker', ['exec', container, 'psql', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres', '-d', database, '-At', '-c', statement], { cwd: root })).stdout.trim();
const call = async (path = '', body, expected = 200, token = 'admin') => {
  const response = await fetch(base + '/vacancies/admin/reviews' + path, { method: body === undefined ? 'GET' : 'PUT',
    headers: { ...(token ? { Authorization: 'Bearer ' + token } : {}), ...(body === undefined ? {} : { 'content-type': 'application/json' }) },
    ...(body === undefined ? {} : { body: JSON.stringify(body) }) });
  const text = await response.text(), data = text ? JSON.parse(text) : null;
  assert.equal(response.status, expected, JSON.stringify(data)); return data;
};
const flags = (needsReview, excluded, revision = 0) => ({ needsReview, excluded, revision });
async function port() {
  const server = createServer(); await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const value = server.address().port; await new Promise(resolve => server.close(resolve)); return value;
}
async function stop(child) {
  if (child?.exitCode === null) {
    const done = new Promise(resolve => child.once('exit', resolve)); child.kill('SIGTERM');
    const timer = setTimeout(() => child.kill('SIGKILL'), 5000); await done; clearTimeout(timer);
  }
}
async function start(project, address, settings = {}) {
  const child = spawn('dotnet', [`backend/Services/${project}/${project}.Api/bin/Release/net10.0/${project}.Api.dll`, '--urls', address],
    { cwd: root, env: { ...env, ...settings }, stdio: ['ignore', 'pipe', 'pipe'] });
  children.push(child); child.stdout.on('data', data => { logs += data; }); child.stderr.on('data', data => { logs += data; });
  for (let attempt = 0; attempt < 150; attempt++) {
    if (child.exitCode !== null) throw Error(logs);
    try { if ((await fetch(address + (project === 'MarketAnalyticsService' ? '/health/live' : '/health/ready'))).ok) return child; } catch {}
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  throw Error(project + ' not ready: ' + logs);
}
async function snapshot(id, direction, date, records, expected = records.length) {
  assert.match(id, /^[a-f0-9-]{36}$/);
  await sql(`INSERT INTO vacancy.vacancy_snapshots(external_id,direction,collected_at,expected_count)
    VALUES ('${id}','${direction}','${date}',${expected});`);
  for (const [jobId, recognized, url = 'https://hh.ru/vacancy/1'] of records) {
    const payload = JSON.stringify({ vacancyId: jobId, title: 'Вакансия ' + jobId, level: 'junior', region: 'Москва', remote: false,
      required: ['sql'], desired: [], mentioned: [], structureRecognized: recognized, url,
      description: 'PRIVATE_DESCRIPTION', employer: 'PRIVATE_EMPLOYER', classifierVersion: 'hh-key-skills-v1', catalogVersion: 1 });
    await sql(`INSERT INTO vacancy.vacancies(external_id,snapshot_id,title,url,payload,skills_resolved)
      SELECT '${jobId}',id,'Вакансия ${jobId}','https://hh.ru/vacancy/1','${payload}'::jsonb,true
      FROM vacancy.vacancy_snapshots WHERE external_id='${id}';`);
  }
}
const latest = direction => fetch(base + '/vacancies/snapshots/latest?direction=' + direction).then(response => response.json());
async function calculations() {
  const plan = await fetch(planBase + '/recommendations/plan', { headers: { Authorization: 'Bearer admin' } });
  const market = await fetch(marketBase + '/market/statistics?direction=analyst');
  assert.equal(plan.status, 200); assert.equal(market.status, 200);
  return { plan: await plan.json(), market: await market.json() };
}
before(async () => {
  try {
    await run('docker', ['run', '-d', '--name', container, '-e', 'POSTGRES_PASSWORD=' + password, '-e', 'POSTGRES_DB=' + database,
      '-p', '127.0.0.1::5432', 'postgres:17-alpine'], { cwd: root }); started = true;
    for (let attempt = 0; ; attempt++) {
      try { await run('docker', ['exec', container, 'pg_isready', '-h', '127.0.0.1', '-U', 'postgres', '-d', database]); break; }
      catch (error) { if (attempt > 100) throw error; await new Promise(resolve => setTimeout(resolve, 100)); }
    }
    const dbPort = (await run('docker', ['port', container, '5432/tcp'])).stdout.trim().split(':').at(-1);
    source = createServer((request, response) => {
      response.setHeader('content-type', 'application/json');
      if (request.url === '/auth/me') {
        if (authMode === 'offline') { response.writeHead(503); return response.end('{}'); }
        if (authMode === 'revoked' || !['Bearer admin', 'Bearer user'].includes(request.headers.authorization)) { response.writeHead(401); return response.end('{}'); }
        return response.end(JSON.stringify({ id: actor, roles: request.headers.authorization === 'Bearer admin' ? ['User', 'Admin'] : ['User'] }));
      }
      if (request.url === '/skills/catalog') return response.end(JSON.stringify({ schemaVersion: 1, version: 1,
        skills: [{ code: 'sql', name: 'SQL', directions: ['analyst','qa'], basicFor: [], synonyms: [] }] }));
      if (request.url === '/profile/me') return response.end(JSON.stringify({ userId: actor, direction: 'analyst', level: 'all', regions: [], skills: ['SQL'], version: 1 }));
      response.writeHead(404); response.end('{}');
    });
    await new Promise(resolve => source.listen(0, '127.0.0.1', resolve));
    const upstream = 'http://127.0.0.1:' + source.address().port + '/';
    env = { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development', Vacancy__AutoMigrate: 'true', Kafka__Enabled: 'false', MarketAnalytics__AutoMigrate: 'false',
      ConnectionStrings__DefaultConnection: `Host=127.0.0.1;Port=${dbPort};Database=${database};Username=postgres;Password=${password}`,
      Auth__Address: upstream, Profile__Address: upstream, Skills__Address: upstream, Logging__LogLevel__Default: 'Warning', OTEL_EXPORTER_OTLP_ENDPOINT: '' };
    base = 'http://127.0.0.1:' + await port(); vacancy = await start('VacancyService', base);
    await snapshot(randomUUID(), 'analyst', '2026-12-16T08:00:00Z', [['shared',true],['archived-only',true]]);
    await snapshot(randomUUID(), 'analyst', '2026-12-21T08:00:00Z', [['shared',true],['second',true],['unknown',false,'javascript:alert(1)']]);
    await snapshot(randomUUID(), 'qa', '2026-12-22T08:00:00Z', [['shared',true],['qa-only',true]]);
    await snapshot(randomUUID(), 'csharp', '2026-12-23T08:00:00Z', [['partial',true]], 2);
    planBase = 'http://127.0.0.1:' + await port(); marketBase = 'http://127.0.0.1:' + await port();
    const settings = { Vacancies__Provider: 'Http', Vacancies__Address: base + '/' };
    await start('RecommendationService', planBase, settings); await start('MarketAnalyticsService', marketBase, settings);
  } catch (error) {
    for (const child of children) await stop(child);
    if (started) { await run('docker', ['rm', '-f', '-v', container]); started = false; }
    if (source) { source.closeAllConnections(); await new Promise(resolve => source.close(resolve)); } throw error;
  }
});
after(async () => {
  try { for (const child of children) await stop(child); }
  finally {
    if (started) await run('docker', ['rm', '-f', '-v', container]);
    if (source) { source.closeAllConnections(); await new Promise(resolve => source.close(resolve)); }
  }
});

test('Both operations require a live Admin; forged actor fields cannot be supplied', async () => {
  for (const [path, body] of [['',undefined],['/shared',flags(true,false)]]) {
    await call(path, body, 401, null); await call(path, body, 403, 'user');
  }
  authMode = 'revoked'; await call('', undefined, 401); authMode = 'offline'; await call('/shared', flags(true,false), 503); authMode = 'ok';
  await call('/shared', { ...flags(true,false), actorId: actor }, 400);
  assert.equal(await sql('SELECT count(*) FROM vacancy.review_events'), '0');
});
test('Only latest complete slices are listed, HH IDs deduplicate, counters and filters agree, text is never returned', async () => {
  const result = await call(); assert.equal(result.total, 4); assert.equal(result.vacancies, 4); assert.equal(result.unrecognized, 1); assert.equal(result.snapshotCount, 2);
  assert.deepEqual(result.items.find(job => job.id === 'shared').directions, ['analyst','qa']);
  assert.equal(result.items.find(job => job.id === 'unknown').url, null);
  assert.ok(!JSON.stringify(result).includes('PRIVATE_'));
  assert.equal((await call('?direction=analyst')).total, 3);
  assert.equal((await call('?status=unrecognized')).total, 1);
  assert.equal((await call('?direction=csharp')).snapshotCount, 0);
  assert.equal((await call('?query=%25_')).total, 0);
  const one = await call('?pageSize=2'), two = await call('?pageSize=2&page=2');
  assert.equal(one.items.length, 2); assert.equal(two.items.length, 2); assert.ok(one.items.every(job => !two.items.some(other => other.id === job.id)));
});
test('Review-only is persisted and audited, but does not change calculation eligibility', async () => {
  const before = await calculations(); assert.equal(before.plan.total, 2); assert.equal(before.plan.covered, 2); assert.equal(before.market.total, 2);
  const saved = await call('/shared', flags(true,false)); assert.equal(saved.revision, 1); assert.ok(saved.updatedAt);
  assert.deepEqual(await calculations(), before);
  assert.equal((await call('?status=review')).items[0].id, 'shared');
  assert.equal(await sql("SELECT actor_id::text||'|'||revision FROM vacancy.review_events WHERE external_id='shared'"), actor + '|1');
  assert.deepEqual(await call('/shared', flags(true,false,1)), saved);
  assert.equal(await sql("SELECT count(*) FROM vacancy.review_events WHERE external_id='shared'"), '1');
});
test('Exclusion affects actual plan, coverage, statistics and every historical direction without modifying raw payloads', async () => {
  const payloads = await sql("SELECT jsonb_agg(payload ORDER BY id)::text FROM vacancy.vacancies WHERE external_id='shared'");
  await call('/shared', flags(true,true,1));
  const result = await calculations(); assert.equal(result.plan.total, 1); assert.equal(result.plan.covered, 1); assert.equal(result.market.total, 1);
  assert.equal(result.market.ranking[0].count, 1); assert.ok(!result.plan.jobs.some(job => job.id === 'shared'));
  for (const direction of ['analyst','qa']) assert.equal((await latest(direction)).vacancies.find(job => job.id === 'shared').excluded, true);
  const history = await fetch(base + '/vacancies/snapshots/history?direction=analyst').then(r => r.json());
  assert.ok(history.every(slice => slice.vacancies.find(job => job.id === 'shared').excluded));
  assert.equal(await sql("SELECT jsonb_agg(payload ORDER BY id)::text FROM vacancy.vacancies WHERE external_id='shared'"), payloads);
  await call('/shared', flags(false,false,2));
  assert.equal((await calculations()).plan.covered, 2); assert.equal((await calculations()).market.total, 2);
});
test('Concurrent first writes conflict instead of overwriting one another', async () => {
  const submit = body => fetch(base + '/vacancies/admin/reviews/second', { method: 'PUT', headers: { Authorization: 'Bearer admin', 'content-type': 'application/json' }, body: JSON.stringify(body) });
  const results = await Promise.all([submit(flags(true,false)),submit(flags(false,true))]);
  assert.deepEqual(results.map(r => r.status).sort(), [200,409]);
  assert.equal(await sql("SELECT count(*) FROM vacancy.review_events WHERE external_id='second'"), '1');
  await call('/second', flags(false,false,1));
});
test('An audit failure rolls back flags and revision in the same transaction', async () => {
  await sql("CREATE FUNCTION vacancy.fail_review_test() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'test audit failure'; END $$; CREATE TRIGGER fail_review_test BEFORE INSERT ON vacancy.review_events FOR EACH ROW EXECUTE FUNCTION vacancy.fail_review_test();");
  try { await call('/qa-only', flags(true,true), 503); }
  finally { await sql('DROP TRIGGER fail_review_test ON vacancy.review_events; DROP FUNCTION vacancy.fail_review_test();'); }
  assert.equal(await sql("SELECT count(*) FROM vacancy.review_state WHERE external_id='qa-only'"), '0');
  assert.equal((await latest('qa')).vacancies.find(job => job.id === 'qa-only').excluded, false);
});
test('New collection and process restart preserve global flags; unrecognized jobs cannot be admitted with a manual flag', async () => {
  await call('/shared', flags(true,true,3));
  await snapshot(randomUUID(), 'qa', '2026-12-23T10:00:00Z', [['shared',true],['unknown',false]]);
  assert.equal((await latest('qa')).vacancies.find(job => job.id === 'shared').excluded, true);
  const before = await call(); await stop(vacancy); vacancy = await start('VacancyService', base); assert.deepEqual(await call(), before);
  await call('/unknown', flags(true,true)); await call('/unknown', flags(false,false,1));
  assert.equal((await latest('analyst')).vacancies.find(job => job.id === 'unknown').structureRecognized, false);
  assert.equal((await calculations()).plan.total, 1);
});
test('Invalid and stale requests never change state; Swagger marks only administrative methods protected', async () => {
  for (const query of ['?page=0','?page=x','?pageSize=101','?status=bad','?direction=bad','?query='+'a'.repeat(121),'?page=1&page=2','?other=1']) await call(query, undefined, 400);
  for (const body of [{ revision: 4 },flags(null,false,4),flags(true,true,-1),{ ...flags(true,true,4), userId: actor }]) await call('/shared', body, 400);
  await call('/shared', flags(false,false,0), 409); await call('/does-not-exist', flags(true,false), 404);
  const doc = await fetch(base + '/vacancies/openapi/v1.json').then(r => r.json());
  assert.ok(doc.paths['/vacancies/admin/reviews'].get.security.length); assert.ok(doc.paths['/vacancies/admin/reviews/{id}'].put.security.length);
  assert.ok(!doc.paths['/vacancies/snapshots/latest'].get.security?.length);
});
