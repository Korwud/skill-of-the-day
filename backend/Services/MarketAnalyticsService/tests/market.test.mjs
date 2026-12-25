import test, { before, after } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../../../../', import.meta.url));
let source, service, base, mode = 'ok', logs = '';
const catalog = { schemaVersion: 1, version: 7, skills: [
  { code: 'sql', name: 'SQL', synonyms: ['Structured Query Language'], directions: ['analyst'] },
  { code: 'git', name: 'Git', synonyms: [], directions: ['analyst'] },
] };
const job = (id, changes = {}) => ({ id, direction: 'analyst', level: 'junior', region: 'Москва', remote: false,
  required: ['sql'], desired: [], mentioned: [], structureRecognized: true, excluded: false, ...changes });
const snapshots = [
  { schemaVersion: 1, snapshotId: 'new', collectedAt: '2026-12-21T08:00:00Z', vacancies: [
    job('1', { required: ['sql', 'Structured Query Language'], desired: ['SQL'], mentioned: ['Git'] }),
    job('2', { level: 'unspecified', region: 'Казань', remote: true, required: ['SQL'], desired: ['git'] }),
    job('3', { level: 'senior', required: [], mentioned: ['git'] }),
    job('4', { structureRecognized: false }), job('5', { required: ['unknown'] }), job('6', { excluded: true })
  ] },
  { schemaVersion: 1, snapshotId: 'old', collectedAt: '2026-12-16T08:00:00Z', vacancies: [job('1')] }
];
const get = (query = '') => fetch(base + '/market/statistics' + query);

before(async () => {
  source = createServer((request, response) => {
    response.setHeader('content-type', 'application/json');
    if (mode === 'offline') { response.writeHead(503); return response.end('{}'); }
    if (request.url === '/skills/catalog') return response.end(JSON.stringify(catalog));
    if (!request.url.startsWith('/vacancies/snapshots/history?')) { response.writeHead(404); return response.end('{}'); }
    const direction = new URL(request.url, 'http://localhost').searchParams.get('direction');
    const data = structuredClone(snapshots);
    if (mode === 'invalid') data[0].vacancies[0].required = null;
    if (mode === 'wrong-direction') data[0].vacancies[0].direction = 'qa';
    if (mode === 'new-classifier') data[0].classifierVersion = 'hh-key-skills-v1';
    if (mode === 'new-catalog') data[0].catalogVersion = 8;
    if (mode === 'new-level-classifier') data[0].levelClassifierVersion = 'hh-title-level-v1';
    if (mode === 'role-mismatch') data[0].vacancies[0].directionRelevant = false;
    if (mode === 'grade-options') { data[0].vacancies[0].level = 'unspecified'; data[0].vacancies[0].levels = ['middle', 'senior']; }
    if (mode === 'invalid-levels') data[0].vacancies[0].levels = ['executive'];
    if (mode === 'new-direction-classifier') data[0].directionClassifierVersion = 'hh-direction-v1';
    if (mode === 'excluded-unspecified') data[0].vacancies[3].level = 'unspecified';
    response.end(JSON.stringify(direction !== 'analyst' || mode === 'absent' ? [] :
      mode === 'empty' ? [{ ...data[0], vacancies: [] }] : mode === 'single' ? data.slice(0, 1) : data));
  });
  await new Promise(resolve => source.listen(0, '127.0.0.1', resolve));
  const reservation = createServer(); await new Promise(resolve => reservation.listen(0, '127.0.0.1', resolve));
  base = `http://127.0.0.1:${reservation.address().port}`; await new Promise(resolve => reservation.close(resolve));
  const upstream = `http://127.0.0.1:${source.address().port}/`;
  service = spawn('dotnet', ['backend/Services/MarketAnalyticsService/MarketAnalyticsService.Api/bin/Release/net10.0/MarketAnalyticsService.Api.dll', '--urls', base], {
    cwd: root, env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development', MarketAnalytics__AutoMigrate: 'false',
      MarketAnalytics__Dictionaries__Enabled: 'false',
      ConnectionStrings__DefaultConnection: 'Host=127.0.0.1;Database=unused;Username=unused',
      Vacancies__Address: upstream, Skills__Address: upstream, Logging__LogLevel__Default: 'Warning' }, stdio: ['ignore', 'pipe', 'pipe']
  });
  service.stdout.on('data', chunk => { logs += chunk; }); service.stderr.on('data', chunk => { logs += chunk; });
  for (let attempt = 0; attempt < 150; attempt++) {
    if (service.exitCode !== null) throw new Error(logs);
    try { if ((await fetch(base + '/health/live')).ok) return; } catch {}
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  throw new Error('Market API did not start: ' + logs);
});
after(async () => {
  try {
    if (service?.exitCode === null) {
      const stopped = new Promise(resolve => service.once('exit', resolve)); service.kill('SIGTERM');
      const timer = setTimeout(() => service.kill('SIGKILL'), 5000); await stopped; clearTimeout(timer);
    }
  } finally { if (source) { source.closeAllConnections(); await new Promise(resolve => source.close(resolve)); } }
});

test('Public statistics count unique canonical skills and exclude unreliable requirements', async () => {
  const r = await get(); assert.equal(r.status, 200); assert.equal(r.headers.get('cache-control'), 'no-store');
  const value = await r.json();
  assert.equal(value.source, 'vacancy-service'); assert.equal(value.catalogVersion, 7);
  assert.equal(value.total, 3); assert.equal(value.excludedVacancies, 3); assert.equal(value.unspecifiedLevelCount, 1);
  assert.deepEqual(value.ranking, [
    { skill: 'Git', category: 'mentioned', count: 2, delta: 2 },
    { skill: 'SQL', category: 'required', count: 2, delta: 1 }
  ]);
  assert.deepEqual(value.trends.map(item => item.snapshotId), ['old', 'new']);
  assert.deepEqual(value.trends[0].values.map(item => item.count), [0, 1]);
  assert.deepEqual(value.trends[1].values.map(item => item.count), [2, 2]);
  assert.deepEqual(value.regions, ['Казань', 'Москва', 'Удалённая работа']);
  assert.ok(!JSON.stringify(value).includes('unknown'));
});
test('Level, region, requirement type and search filters apply on the server', async () => {
  const junior = await (await get('?level=junior&type=required&q=sql')).json();
  assert.equal(junior.total, 1); assert.equal(junior.ranking[0].count, 1);
  assert.deepEqual(junior.ranking.map(item => item.skill), ['SQL']);
  const remote = await (await get('?region=' + encodeURIComponent('Удалённая работа') + '&type=desired')).json();
  assert.equal(remote.total, 1); assert.deepEqual(remote.ranking, [{ skill: 'Git', category: 'desired', count: 1, delta: 1 }]);
  const mentioned = await (await get('?type=mentioned')).json(); assert.equal(mentioned.ranking[0].category, 'mentioned');
  const empty = await (await get('?region=' + encodeURIComponent('Владивосток'))).json();
  assert.equal(empty.total, 0); assert.deepEqual(empty.ranking, []);
});
test('The unspecified-grade notice counts only eligible vacancies in the current geography', async () => {
  mode = 'excluded-unspecified';
  try {
    const all = await (await get()).json();
    assert.equal(all.total, 3); assert.equal(all.unspecifiedLevelCount, 1);
    const city = await (await get('?region=' + encodeURIComponent('Москва'))).json();
    assert.equal(city.unspecifiedLevelCount, 0);
  } finally { mode = 'ok'; }
});

test('Non-IT roles do not contribute to market totals, rankings or unknown-grade counts', async () => {
  mode = 'role-mismatch';
  try {
    const value = await (await get()).json();
    assert.equal(value.total, 2); assert.equal(value.excludedVacancies, 4);
    assert.equal(value.ranking.find(item => item.skill === 'SQL').count, 1);
  } finally { mode = 'ok'; }
});
test('Explicit grade alternatives match both levels while the unknown filter excludes known alternatives', async () => {
  mode = 'grade-options';
  try {
    const middle = await (await get('?level=middle')).json();
    const senior = await (await get('?level=senior')).json();
    const unknown = await (await get('?level=unspecified')).json();
    const all = await (await get()).json();
    assert.equal(middle.total, 1); assert.equal(senior.total, 2);
    assert.equal(unknown.total, 1); assert.equal(all.total, 3);
    assert.equal(all.unspecifiedLevelCount, 1);
  } finally { mode = 'ok'; }
});

test('Observed demand is counted even when catalogue directions have not been curated yet', async () => {
  const git = catalog.skills.find(skill => skill.code === 'git');
  const previous = git.directions;
  git.directions = ['qa'];
  try {
    const value = await (await get('?q=git')).json();
    assert.deepEqual(value.ranking, [{ skill: 'Git', category: 'mentioned', count: 2, delta: 2 }]);
    assert.deepEqual(value.trends.map(item => item.values[0].count), [0, 2]);
    const empty = await (await get('?q=git&region=' + encodeURIComponent('Владивосток'))).json();
    assert.deepEqual(empty.ranking, [], 'catalogue presence alone must not invent demand');
  } finally { git.directions = previous; }
});
test('A single completed snapshot has no invented comparison', async () => {
  mode = 'single';
  const value = await (await get()).json();
  assert.equal(value.previousSnapshotDate, null); assert.equal(value.trends.length, 1);
  assert.ok(value.ranking.every(item => item.delta === null)); mode = 'ok';
});
test('Changing the extraction policy or catalogue starts a new trend series', async () => {
  for (mode of ['new-classifier', 'new-catalog', 'new-direction-classifier']) {
    const value = await (await get()).json();
    assert.equal(value.total, 3);
    assert.equal(value.previousSnapshotDate, null);
    assert.deepEqual(value.trends.map(item => item.snapshotId), ['new']);
    assert.ok(value.ranking.every(item => item.delta === null));
  }
  mode = 'ok';
});
test('Changing the grade policy resets filtered trends but preserves the all-level series', async () => {
  mode = 'new-level-classifier';
  try {
    const filtered = await (await get('?level=junior')).json();
    assert.equal(filtered.previousSnapshotDate, null);
    assert.equal(filtered.levelClassifierVersion, 'hh-title-level-v1');
    assert.ok(filtered.ranking.every(item => item.delta === null));
    const all = await (await get('?level=all')).json();
    assert.equal(all.trends.length, 2);
    assert.equal(all.previousSnapshotDate, '2026-12-16T08:00:00+00:00');
  } finally { mode = 'ok'; }
});
test('Missing snapshots are unavailable; a completed empty snapshot is valid', async () => {
  mode = 'absent'; assert.equal((await get()).status, 503);
  mode = 'empty'; const r = await get(); assert.equal(r.status, 200);
  const value = await r.json(); assert.equal(value.total, 0); assert.deepEqual(value.ranking, []);
  mode = 'ok'; assert.equal((await get('?direction=qa')).status, 503);
});
test('Upstream failures and malformed data never become a demo or zero result', async () => {
  for (mode of ['offline', 'invalid', 'wrong-direction', 'invalid-levels']) {
    const r = await get(); assert.equal(r.status, 503, mode); assert.ok((await r.json()).title);
  }
  mode = 'ok';
});
test('Invalid, repeated and unexpected filters are rejected', async () => {
  for (const query of ['?direction=bad', '?level=bad', '?type=bad', '?region=', '?direction=qa&direction=analyst', '?userId=1', '?q=' + 'a'.repeat(121)])
    assert.equal((await get(query)).status, 400, query);
});
test('Public API needs no session, exposes no raw vacancies and preserves trace context', async () => {
  const trace = '0123456789abcdef0123456789abcdef';
  const r = await fetch(base + '/market/statistics', { headers: { traceparent: `00-${trace}-0123456789abcdef-01` } });
  assert.equal(r.status, 200); assert.equal(r.headers.get('x-trace-id'), trace);
  const value = await r.json(); assert.ok(!('vacancies' in value));
  const swagger = await fetch(base + '/swagger/v1/swagger.json').then(r => r.json());
  assert.ok(swagger.paths['/market/statistics']);
});
