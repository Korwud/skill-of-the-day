import test, { before, after } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { spawn, execFile } from 'node:child_process';
import { promisify } from 'node:util';
import { randomUUID } from 'node:crypto';
import { fileURLToPath } from 'node:url';

// Real API and isolated PostgreSQL; only the Auth HTTP boundary is stubbed.
const run = promisify(execFile), root = fileURLToPath(new URL('../../../../', import.meta.url));
const container = 'skill-day-review-test-' + randomUUID().slice(0, 8), password = randomUUID(), actor = randomUUID();
const database = 'skill_review_test';
let auth, service, base, env, started = false, authMode = 'ok', logs = '';
const sql = async statement => (await run('docker', ['exec', container, 'psql', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres', '-d', database, '-At', '-c', statement], { cwd: root })).stdout.trim();
const call = async (path = '', body, expected = 200, token = 'admin') => {
  const r = await fetch(base + '/skills/admin/unrecognized' + path, { method: body === undefined ? 'GET' : 'POST',
    headers: { ...(token ? { Authorization: 'Bearer ' + token } : {}), ...(body === undefined ? {} : { 'content-type': 'application/json' }) },
    ...(body === undefined ? {} : { body: JSON.stringify(body) }) });
  const text = await r.text(), value = text ? JSON.parse(text) : null;
  assert.equal(r.status, expected, JSON.stringify(value)); return value;
};
const catalog = () => fetch(base + '/skills/catalog').then(r => r.json());
const id = term => sql(`SELECT id FROM skill.unrecognized_terms WHERE normalized='${term}'`).then(Number);
const skill = (code, name = code) => ({ code, name, synonyms: [], directions: ['analyst'], basicFor: [] });
async function stop() {
  if (service?.exitCode === null) {
    const done = new Promise(resolve => service.once('exit', resolve)); service.kill('SIGTERM');
    const timer = setTimeout(() => service.kill('SIGKILL'), 5000); await done; clearTimeout(timer);
  }
}
async function start() {
  logs = '';
  service = spawn('dotnet', ['backend/Services/SkillService/SkillService.Api/bin/Release/net10.0/SkillService.Api.dll', '--urls', base], { cwd: root, env, stdio: ['ignore', 'pipe', 'pipe'] });
  service.stdout.on('data', chunk => { logs += chunk; }); service.stderr.on('data', chunk => { logs += chunk; });
  for (let attempt = 0; attempt < 150; attempt++) {
    if (service.exitCode !== null) throw Error(logs);
    try { if ((await fetch(base + '/health/ready')).ok) return; } catch {}
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  throw Error('Skill API not ready: ' + logs);
}
before(async () => {
  try {
    await run('docker', ['run', '-d', '--name', container, '-e', 'POSTGRES_PASSWORD=' + password, '-e', 'POSTGRES_DB=' + database,
      '-p', '127.0.0.1::5432', 'postgres:17-alpine'], { cwd: root }); started = true;
    for (let attempt = 0; ; attempt++) {
      try { await run('docker', ['exec', container, 'pg_isready', '-h', '127.0.0.1', '-U', 'postgres', '-d', database]); break; }
      catch (error) { if (attempt > 100) throw error; await new Promise(resolve => setTimeout(resolve, 100)); }
    }
    const port = (await run('docker', ['port', container, '5432/tcp'])).stdout.trim().split(':').at(-1);
    auth = createServer((request, response) => {
      response.setHeader('content-type', 'application/json');
      if (authMode === 'offline') { response.writeHead(503); return response.end('{}'); }
      const token = request.headers.authorization;
      if (!['Bearer admin', 'Bearer user'].includes(token) || authMode === 'revoked') { response.writeHead(401); return response.end('{}'); }
      response.end(JSON.stringify({ id: actor, roles: token === 'Bearer admin' ? ['User', 'Admin'] : ['User'] }));
    });
    await new Promise(resolve => auth.listen(0, '127.0.0.1', resolve));
    const reservation = createServer(); await new Promise(resolve => reservation.listen(0, '127.0.0.1', resolve));
    base = 'http://127.0.0.1:' + reservation.address().port; await new Promise(resolve => reservation.close(resolve));
    env = { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development', Skill__AutoMigrate: 'true', Skill__SeedDemoCatalog: 'true', Kafka__Enabled: 'false',
      ConnectionStrings__SkillDb: `Host=127.0.0.1;Port=${port};Database=${database};Username=postgres;Password=${password}`,
      Auth__Address: `http://127.0.0.1:${auth.address().port}/`, Logging__LogLevel__Default: 'Warning', OTEL_EXPORTER_OTLP_ENDPOINT: '' };
    await start();
    const first = randomUUID(), second = randomUUID();
    await sql(`INSERT INTO skill.vacancy_ingestions(snapshot,direction,vacancy_id,resolution) VALUES
      ('${first}','analyst','job-a','{}'),('${second}','analyst','job-a','{}'),('${second}','qa','job-a','{}'),
      ('${second}','analyst','job-b','{}'),('${second}','analyst','job-c','{}');
      INSERT INTO skill.unrecognized_terms(normalized,term) VALUES
      ('RAW SQL TAG','Raw SQL Tag'),('RAW NEW SKILL','Raw New Skill'),('REJECTED CANDIDATE','Rejected Candidate'),
      ('RACE CANDIDATE','Race Candidate'),('SQL','SQL'),('WIDTH TAG','Ｗｉｄｔｈ  tag');
      INSERT INTO skill.unrecognized_occurrences(ingestion_id,term_id)
        SELECT i.id,t.id FROM skill.vacancy_ingestions i CROSS JOIN skill.unrecognized_terms t
        WHERE (t.normalized='RAW SQL TAG' AND i.vacancy_id IN ('job-a','job-b')) OR (t.normalized<>'RAW SQL TAG' AND i.vacancy_id='job-c');`);
  } catch (error) {
    await stop(); if (started) { await run('docker', ['rm', '-f', '-v', container]); started = false; }
    if (auth) { auth.closeAllConnections(); await new Promise(resolve => auth.close(resolve)); } throw error;
  }
});
after(async () => {
  try { await stop(); } finally {
    if (started) await run('docker', ['rm', '-f', '-v', container]);
    if (auth) { auth.closeAllConnections(); await new Promise(resolve => auth.close(resolve)); }
  }
});

test('Every queue operation requires a live Admin session', async () => {
  for (const [path, body] of [['', undefined], ['/1/link', { revision: 0, catalogVersion: 1, skillCode: 'sql' }],
    ['/1/create', { revision: 0, catalogVersion: 1, skill: skill('not-created') }], ['/1/reject', { revision: 0 }]]) {
    await call(path, body, 401, null); await call(path, body, 403, 'user');
  }
  authMode = 'revoked'; await call('', undefined, 401); authMode = 'offline'; await call('', undefined, 503); authMode = 'ok';
});
test('Counters deduplicate snapshots/directions; known terms leave the queue; search and pagination work', async () => {
  const value = await call(); assert.equal(value.total, 5); assert.equal(value.pending, 5); assert.equal(value.known, 1);
  assert.equal(value.items[0].term, 'Raw SQL Tag'); assert.equal(value.items[0].count, 2); assert.deepEqual(value.items[0].directions, ['analyst', 'qa']);
  const one = await call('?pageSize=2'), two = await call('?pageSize=2&page=2');
  assert.equal(one.items.length, 2); assert.equal(two.items.length, 2); assert.ok(one.items.every(x => !two.items.some(y => x.id === y.id)));
  assert.equal((await call('?direction=qa')).total, 1);
  assert.equal((await call('?query=' + encodeURIComponent('Ｗｉｄｔｈ tag'))).items[0].term, 'Ｗｉｄｔｈ  tag');
  assert.equal((await call('?query=' + encodeURIComponent('% _'))).total, 0);
  const known = await call('?status=known'); assert.equal(known.items[0].skillCode, 'sql'); assert.equal(known.items[0].skillName, 'SQL');
});
test('Linking adds an alias atomically, preserves skill settings and audits the administrator', async () => {
  const termId = await id('RAW SQL TAG'), before = await catalog(), original = before.skills.find(x => x.code === 'sql');
  await call(`/${termId}/link`, { revision: 0, catalogVersion: before.version - 1, skillCode: 'sql' }, 409);
  const result = await call(`/${termId}/link`, { revision: 0, catalogVersion: before.version, skillCode: 'sql' });
  const current = await catalog(), updated = current.skills.find(x => x.code === 'sql');
  assert.equal(result.status, 'linked'); assert.equal(current.version, before.version + 1);
  assert.deepEqual(updated.directions, original.directions); assert.deepEqual(updated.basicFor, original.basicFor); assert.ok(updated.synonyms.includes('Raw SQL Tag'));
  await call(`/${termId}/link`, { revision: 0, catalogVersion: current.version, skillCode: 'sql' }, 409);
  assert.equal((await call('?status=linked')).items[0].id, termId);
  assert.equal(await sql(`SELECT actor_id::text||'|'||action||'|'||skill_code FROM skill.unrecognized_reviews WHERE term_id=${termId}`), actor + '|linked|sql');
});
test('Creating an edited canonical name retains the raw spelling for the next collection', async () => {
  const termId = await id('RAW NEW SKILL'), before = await catalog();
  const result = await call(`/${termId}/create`, { revision: 0, catalogVersion: before.version, skill: skill('new-canonical', 'Canonical name') }); assert.equal(result.status, 'created');
  const added = (await catalog()).skills.find(x => x.code === 'new-canonical'); assert.equal(added.name, 'Canonical name'); assert.deepEqual(added.synonyms, ['Raw New Skill']);
});
test('Rejection has a persisted reason without changing the catalogue', async () => {
  const termId = await id('REJECTED CANDIDATE'), before = await catalog(); await call(`/${termId}/reject`, { revision: 0, reason: 'Не относится к навыкам направления' });
  assert.deepEqual(await catalog(), before); assert.equal((await call('?status=rejected')).items[0].reason, 'Не относится к навыкам направления');
  await call(`/${termId}/reject`, { revision: 0 }, 409);
});
test('Competing decisions and code/name collisions cannot overwrite or partially create skills', async () => {
  const termId = await id('RACE CANDIDATE'), before = await catalog(), original = before.skills.find(x => x.code === 'sql');
  await call(`/${termId}/create`, { revision: 0, catalogVersion: before.version, skill: { ...original, directions: ['qa'], basicFor: [] } }, 409);
  assert.deepEqual((await catalog()).skills.find(x => x.code === 'sql'), original);
  const submit = code => fetch(base + `/skills/admin/unrecognized/${termId}/create`, { method: 'POST', headers: { Authorization: 'Bearer admin', 'content-type': 'application/json' },
    body: JSON.stringify({ revision: 0, catalogVersion: before.version, skill: skill(code) }) });
  const answers = await Promise.all(['race-a', 'race-b'].map(submit)); assert.deepEqual(answers.map(r => r.status).sort(), [200, 409]);
  assert.equal((await catalog()).skills.filter(x => x.code.startsWith('race-')).length, 1); assert.equal(await sql(`SELECT count(*) FROM skill.unrecognized_reviews WHERE term_id=${termId}`), '1');
  const width = await id('WIDTH TAG'), current = await catalog();
  await call(`/${width}/create`, { revision: 0, catalogVersion: current.version, skill: skill('colliding-name', 'SQL') }, 409); assert.deepEqual(await catalog(), current);
});
test('Audit failure rolls back the alias, catalogue version AND term decision', async () => {
  const termId = await id('WIDTH TAG'), before = await catalog();
  await sql(`CREATE FUNCTION skill.fail_test_review() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'test audit failure'; END $$;
    CREATE TRIGGER fail_test_review BEFORE INSERT ON skill.unrecognized_reviews FOR EACH ROW EXECUTE FUNCTION skill.fail_test_review();`);
  try { await call(`/${termId}/link`, { revision: 0, catalogVersion: before.version, skillCode: 'sql' }, 503); }
  finally { await sql('DROP TRIGGER fail_test_review ON skill.unrecognized_reviews; DROP FUNCTION skill.fail_test_review();'); }
  assert.deepEqual(await catalog(), before); assert.equal(await sql(`SELECT status||'|'||revision FROM skill.unrecognized_terms WHERE id=${termId}`), 'pending|0');
});
test('Invalid input, duplicate filters and missing records are rejected', async () => {
  for (const query of ['?page=0', '?pageSize=101', '?page=x', '?status=bad', '?direction=bad', '?page=1&page=2', '?unexpected=1', '?query=' + 'x'.repeat(121)]) await call(query, undefined, 400);
  const termId = await id('WIDTH TAG'), current = await catalog();
  await call(`/${termId}/link`, { revision: 0, catalogVersion: current.version, skillCode: 'missing' }, 400);
  await call(`/${termId}/create`, { revision: 0, catalogVersion: current.version, skill: skill('BAD') }, 400);
  await call(`/${termId}/reject`, { revision: 0, reason: '\n' }, 400); await call(`/${termId}/reject`, { revision: 0, unknown: true }, 400);
  await call('/999999999/reject', { revision: 0 }, 404);
});
test('JSON import still previews, transfers aliases atomically and rejects stale versions', async () => {
  const post = async (path, body, expected = 200) => {
    const r = await fetch(base + '/skills/admin/' + path, { method: 'POST', headers: { Authorization: 'Bearer admin', 'content-type': 'application/json' }, body: JSON.stringify(body) });
    const value = await r.json(); assert.equal(r.status, expected, JSON.stringify(value)); return value;
  };
  const before = await catalog();
  const first = { ...skill('import-a'), synonyms: ['Transfer alias'] }, second = skill('import-b');
  const document = { schemaVersion: 1, skills: [first, second] };
  const preview = await post('import/preview', document);
  assert.equal(preview.added, 2); assert.deepEqual(await catalog(), before);
  const saved = await post('import', { catalog: document, version: preview.version });
  const transfer = { schemaVersion: 1, skills: [{ ...first, synonyms: [] }, { ...second, synonyms: first.synonyms }] };
  const changed = await post('import', { catalog: transfer, version: saved.version });
  const after = await catalog();
  assert.deepEqual(after.skills.find(x => x.code === 'import-a').synonyms, []);
  assert.deepEqual(after.skills.find(x => x.code === 'import-b').synonyms, ['Transfer alias']);
  await post('import', { catalog: { schemaVersion: 1, skills: [skill('stale-import')] }, version: saved.version }, 409);
  const repeat = await post('import', { catalog: transfer, version: changed.version });
  assert.equal(repeat.version, changed.version); assert.deepEqual(await catalog(), after);
});
test('Restart preserves decisions; Swagger documents all three protected actions', async () => {
  const before = await call('?status=all'); await stop(); await start(); assert.deepEqual(await call('?status=all'), before);
  const doc = await fetch(base + '/skills/openapi/v1.json').then(r => r.json());
  for (const action of ['link', 'create', 'reject']) assert.ok(doc.paths[`/skills/admin/unrecognized/{id}/${action}`].post.security.length);
});
