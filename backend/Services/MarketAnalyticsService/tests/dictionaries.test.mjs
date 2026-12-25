import test from 'node:test';
import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { promisify } from 'node:util';
import { createServer } from 'node:http';
import { mkdtemp, writeFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { randomUUID } from 'node:crypto';
import { fileURLToPath } from 'node:url';

const exec = promisify(execFile);
const root = fileURLToPath(new URL('../../../../', import.meta.url));
const run = args => exec('docker', args, { cwd: root, timeout: 240000, maxBuffer: 4_000_000 });

test('Dictionary container migrates, syncs HH dictionaries atomically, survives restarts and reports upstream/database failures', { timeout: 300000 }, async () => {
  const project = 'skill-day-dictionary-test-' + randomUUID().slice(0, 8);
  const folder = await mkdtemp(join(tmpdir(), project)), file = join(folder, 'compose.json');
  let requests = 0, version = 1, mode = 'ok', created = false;
  const source = createServer((request, response) => {
    requests++;
    response.setHeader('content-type', 'application/json');
    if (mode === 'offline') { response.writeHead(503); return response.end('{}'); }
    if (mode === 'null') return response.end('null');
    if (request.url === '/skills/catalog') return response.end(JSON.stringify({ schemaVersion: 1, version: 1, skills: [
      { code: 'sql', name: 'SQL', synonyms: [], directions: ['analyst'] }
    ] }));
    if (request.url.startsWith('/vacancies/snapshots/history?')) return response.end(JSON.stringify([{
      schemaVersion: 1, snapshotId: 'geography-test', collectedAt: '2026-12-25T00:00:00Z', vacancies: [
        ['local', '67', 'Одинаковый город'], ['foreign', '41', 'Одинаковый город'], ['ambiguous', null, 'Одинаковый город'], ['legacy', null, 'Москва']
      ].map(([id, areaId, region]) => ({ id, areaId, region, direction: 'analyst', level: 'junior', remote: false,
        required: ['sql'], desired: [], mentioned: [], structureRecognized: true, excluded: false }))
    }]));
    if (request.url === '/areas') return response.end(JSON.stringify([
      { id: '113', name: 'Россия', areas: [
        { id: '1', name: version === 1 ? 'Москва' : 'Москва обновлена', areas: [] },
        { id: '3', name: 'Екатеринбург', areas: [] },
        ...(mode === 'invalid' ? [{ id: 'bad', name: 'Invalid', areas: [] }] : []),
        ...(mode === 'db-failure' ? [{ id: '150', name: 'New', areas: [] }, { id: '151', name: 'Fail', areas: [] }] : []),
        { id: '66', name: 'Тестовая область', areas: [{ id: '67', name: 'Одинаковый город', areas: [] }] }
      ] },
      { id: '40', name: 'Другая страна', areas: [{ id: '41', name: 'Одинаковый город', areas: [] }] }
    ]));
    if (request.url === '/professional_roles') return response.end(JSON.stringify({ categories: [
      { roles: [{ id: '1', name: version === 1 ? 'Аналитик' : 'Аналитик обновлён' }, { id: '2', name: 'Разработчик' }] }
    ] }));
    response.writeHead(404); response.end('{}');
  });
  const compose = (...args) => run(['compose', '-p', project, '-f', file, ...args]);
  try {
    await new Promise(resolve => source.listen(0, '0.0.0.0', resolve));
    const config = JSON.parse((await run(['compose', 'config', '--format', 'json'])).stdout);
    const { networks, restart, ports, ...market } = config.services['market-analytics-service'];
    const password = randomUUID();
    market.image = 'skill-day-market-analytics-service:test';
    market.environment = { ASPNETCORE_ENVIRONMENT: 'Development', MarketAnalytics__AutoMigrate: 'true',
      MarketAnalytics__Dictionaries__Enabled: 'false',
      ConnectionStrings__DefaultConnection: 'Host=test-db;Database=dictionary_test;Username=postgres',
      Database__Password: password, Hh__BaseUrl: `http://host.docker.internal:${source.address().port}/`, Hh__UserAgent: 'dictionary-integration-test/1.0',
      Skills__Address: `http://host.docker.internal:${source.address().port}/`, Vacancies__Address: `http://host.docker.internal:${source.address().port}/` };
    market.extra_hosts = ['host.docker.internal:host-gateway'];
    market.depends_on = { 'test-db': { condition: 'service_healthy' } };
    market.ports = [{ target: 8080, published: '0', host_ip: '127.0.0.1' }];
    await writeFile(file, JSON.stringify({ services: {
      'market-analytics-service': market,
      'test-db': { image: 'postgres:17-alpine', environment: { POSTGRES_PASSWORD: password, POSTGRES_DB: 'dictionary_test' },
        healthcheck: { test: ['CMD-SHELL', 'pg_isready -h 127.0.0.1 -U postgres -d dictionary_test'], interval: '1s', timeout: '3s', retries: 30 } }
    } }));
    created = true;
    await compose('up', '-d', '--build', '--wait', '--wait-timeout', '120');
    const address = async () => 'http://' + (await compose('port', 'market-analytics-service', '8080')).stdout.trim();
    let base = await address();
    const call = (path, method = 'GET', headers = {}) => fetch(base + path, { method, headers });
    const sql = async statement => (await compose('exec', '-T', 'test-db', 'psql', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres', '-d', 'dictionary_test', '-At', '-c', statement)).stdout.trim();
    assert.equal(requests, 0, 'container startup must not fetch HH data');
    assert.equal(await sql('SELECT count(*) FROM dictionary.regions'), '0');
    assert.equal((await call('/api/v1/regions?id=1')).status, 404);
    assert.equal((await call('/market/regions')).status, 503, 'flat/missing dictionaries cannot pretend to support hierarchy');
    const doc = await (await call('/swagger/v1/swagger.json')).json();
    assert.ok(doc.paths['/api/v1/regions'] && doc.paths['/api/v1/directions']);
    assert.equal((await call('/swagger/index.html')).status, 200);
    for (const endpoint of ['regions', 'directions']) {
      const responses = await Promise.all([call('/api/v1/' + endpoint, 'POST'), call('/api/v1/' + endpoint, 'POST')]);
      assert.ok(responses.every(response => response.status === 200), 'concurrent repeated synchronization succeeds');
    }
    assert.equal(await sql('SELECT count(*) FROM dictionary.regions'), '7');
    const catalog = await (await call('/market/regions')).json();
    assert.equal(catalog.schemaVersion, 1); assert.equal(catalog.version, 2);
    assert.deepEqual(catalog.regions.find(item => item.id === '67'), {
      id: '67', name: 'Одинаковый город', parentId: '66', ancestors: ['113', '66'], path: ['Россия', 'Тестовая область', 'Одинаковый город']
    });
    const resolve = async regions => {
      const response = await fetch(base + '/internal/regions/resolve', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ regions }) });
      assert.equal(response.status, 200); return response.json();
    };
    const country = await resolve(['hh:113']);
    assert.deepEqual(country.areaIds.sort(), ['1', '113', '3', '66', '67'].sort());
    assert.ok(!country.names.includes('Одинаковый город'), 'ambiguous ID-less city names cannot widen country scope');
    const oblast = await resolve(['hh:66']);
    assert.deepEqual(oblast.areaIds.sort(), ['66', '67']);
    assert.deepEqual((await resolve(['Москва', 'Удалённая работа'])).invalid, []);
    assert.deepEqual((await resolve(['hh:99999', 'Unknown'])).invalid, ['hh:99999', 'Unknown']);
    for (const [region, total] of [['all', 4], ['hh:113', 2], ['hh:66', 1], ['hh:40', 1]]) {
      const response = await call('/market/statistics?direction=analyst&region=' + encodeURIComponent(region));
      assert.equal(response.status, 200); assert.equal((await response.json()).total, total, 'statistics share hierarchy and safe-name matching');
    }
    assert.equal((await call('/market/statistics?region=hh:99999')).status, 400);
    for (const regions of [['hh:01'], ['hh:0'], [null], Array(51).fill('hh:1')]) {
      assert.equal((await fetch(base + '/internal/regions/resolve', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ regions }) })).status, 400);
    }
    assert.equal(await sql('SELECT count(*) FROM dictionary.directions'), '2');
    version = 2;
    assert.equal((await call('/api/v1/regions', 'POST')).status, 200);
    assert.equal((await call('/api/v1/directions', 'POST')).status, 200);
    assert.equal(await sql('SELECT name FROM dictionary.regions WHERE id=1'), 'Москва обновлена');
    assert.equal(await sql('SELECT name FROM dictionary.directions WHERE id=1'), 'Аналитик обновлён');
    const trace = '0123456789abcdef0123456789abcdef';
    const region = await call('/api/v1/regions?id=1', 'GET', { traceparent: `00-${trace}-0123456789abcdef-01` });
    assert.equal(region.status, 200); assert.equal(region.headers.get('x-trace-id'), trace);
    assert.equal(region.headers.get('cache-control'), 'no-store');
    assert.match((await region.json()).message, /Москва обновлена/);
    for (mode of ['invalid', 'offline', 'null']) {
      assert.equal((await call('/api/v1/regions', 'POST')).status, 502);
      assert.equal(await sql('SELECT count(*) FROM dictionary.regions'), '7');
    }
    // Fail after earlier rows in the batch; the transaction must undo their writes too.
    await sql(`CREATE FUNCTION dictionary.reject_test_region() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
      IF NEW.id=151 THEN RAISE EXCEPTION 'test insert failure' USING ERRCODE='23514'; END IF; RETURN NEW; END $$;
      CREATE TRIGGER reject_test_region BEFORE INSERT ON dictionary.regions FOR EACH ROW EXECUTE FUNCTION dictionary.reject_test_region();`);
    mode = 'db-failure'; version = 1;
    assert.equal((await call('/api/v1/regions', 'POST')).status, 503);
    assert.equal(await sql('SELECT count(*) FROM dictionary.regions'), '7');
    assert.equal(await sql('SELECT name FROM dictionary.regions WHERE id=1'), 'Москва обновлена');
    mode = 'ok';
    await compose('restart', 'market-analytics-service');
    base = await address();
    for (let attempt = 0; ; attempt++) {
      try { if ((await call('/health/ready')).ok) break; } catch { /* Process restarting. */ }
      if (attempt > 100) throw new Error('API did not restart');
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    assert.equal(await sql('SELECT count(*) FROM dictionary.regions'), '7');
    assert.equal((await resolve(['hh:113'])).version, 3, 'failed syncs do not change the hierarchy version');
    assert.equal(await sql('SELECT count(*) FROM "VersionInfo" WHERE "Version"=20261017214100'), '1');
    await compose('stop', 'test-db');
    assert.equal((await call('/health/live')).status, 200);
    assert.equal((await call('/health/ready')).status, 503);
    assert.equal((await call('/api/v1/regions?id=1')).status, 503);
  } catch (error) {
    if (created) {
      const logs = await compose('logs', '--tail', '30', 'market-analytics-service').catch(() => null);
      if (logs) console.error(logs.stdout.split('\n').map(line => {
        const separator = line.indexOf('| ');
        try { return line.slice(0, separator + 2) + JSON.parse(line.slice(separator + 2)).Message; }
        catch { return line; }
      }).join('\n'));
    }
    throw error;
  } finally {
    try { if (created) await compose('down', '--volumes', '--remove-orphans'); }
    finally {
      source.closeAllConnections(); await new Promise(resolve => source.close(resolve));
      await rm(folder, { recursive: true, force: true });
    }
  }
});
