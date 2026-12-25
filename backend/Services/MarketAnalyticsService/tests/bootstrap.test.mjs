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

const root = fileURLToPath(new URL('../../../../', import.meta.url));
const exec = promisify(execFile);
const run = args => exec('docker', args, { cwd: root, timeout: 240000, maxBuffer: 4_000_000 });
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));
async function eventually(check, message) {
  let lastError;
  for (let attempt = 0; attempt < 150; attempt++) {
    try { if (await check()) return; } catch (error) { lastError = error; }
    await pause(100);
  }
  throw new Error(message, { cause: lastError });
}

test('Empty dictionaries bootstrap independently, retry HH failures, preserve existing data and coordinate replicas', { timeout: 300000 }, async () => {
  const project = 'skill-day-bootstrap-test-' + randomUUID().slice(0, 8);
  const folder = await mkdtemp(join(tmpdir(), project)), file = join(folder, 'compose.json');
  const requests = { areas: 0, roles: 0 };
  let regionMode = 'offline', roleMode = 'empty', version = 1, created = false;
  const source = createServer(async (request, response) => {
    response.setHeader('content-type', 'application/json');
    if (request.url === '/areas') {
      requests.areas++;
      if (regionMode === 'offline') { response.writeHead(503); return response.end('{}'); }
      await pause(200); // Both replicas can attempt initialization during this fetch.
      return response.end(JSON.stringify([{ id: '113', name: 'Россия', areas: [
        { id: '1', name: version === 1 ? 'Москва' : 'Москва обновлена', areas: [] },
        { id: '66', name: 'Область', areas: [{ id: regionMode === 'invalid' ? 'bad' : '67', name: 'Город', areas: [] }] }
      ] }]));
    }
    if (request.url === '/professional_roles') {
      requests.roles++;
      if (roleMode === 'offline') { response.writeHead(503); return response.end('{}'); }
      return response.end(JSON.stringify({ categories: roleMode === 'empty' ? [] : [
        { roles: [{ id: '148', name: 'Системный аналитик' }, { id: '96', name: 'Программист' }] }
      ] }));
    }
    response.writeHead(404); response.end('{}');
  });
  const compose = (...args) => run(['compose', '-p', project, '-f', file, ...args]);
  try {
    await new Promise(resolve => source.listen(0, '0.0.0.0', resolve));
    const config = JSON.parse((await run(['compose', 'config', '--format', 'json'])).stdout);
    const { networks, restart, ports, ...market } = config.services['market-analytics-service'];
    const password = randomUUID();
    market.image = 'skill-day-market-bootstrap:test';
    market.environment = {
      ASPNETCORE_ENVIRONMENT: 'Development', MarketAnalytics__AutoMigrate: 'true',
      MarketAnalytics__Dictionaries__RetryDelaySeconds: '1',
      ConnectionStrings__DefaultConnection: 'Host=test-db;Database=dictionary_test;Username=postgres',
      Database__Password: password, Hh__BaseUrl: `http://host.docker.internal:${source.address().port}/`,
      Hh__UserAgent: 'dictionary-bootstrap-test/1.0'
    }; // Enabled is deliberately omitted: automatic initialization is the default.
    market.extra_hosts = ['host.docker.internal:host-gateway'];
    market.depends_on = { 'test-db': { condition: 'service_healthy' } };
    market.ports = [{ target: 8080, published: '0', host_ip: '127.0.0.1' }];
    const { build, ...replica } = structuredClone(market);
    replica.environment.MarketAnalytics__AutoMigrate = 'false';
    replica.profiles = ['replica'];
    await writeFile(file, JSON.stringify({ services: {
      'market-analytics-service': market, 'market-replica': replica,
      'test-db': { image: 'postgres:17-alpine', environment: { POSTGRES_PASSWORD: password, POSTGRES_DB: 'dictionary_test' },
        healthcheck: { test: ['CMD-SHELL', 'pg_isready -h 127.0.0.1 -U postgres -d dictionary_test'], interval: '1s', timeout: '3s', retries: 30 } }
    } }));
    created = true;
    await compose('up', '-d', '--build', '--wait', '--wait-timeout', '120');
    const address = async () => 'http://' + (await compose('port', 'market-analytics-service', '8080')).stdout.trim();
    let base = await address();
    const call = endpoint => fetch(base + endpoint);
    const sql = async statement => (await compose('exec', '-T', 'test-db', 'psql', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres', '-d', 'dictionary_test', '-At', '-c', statement)).stdout.trim();

    await eventually(() => requests.areas >= 2 && requests.roles >= 2, 'HH failures must be retried without a restart');
    assert.equal((await call('/health/live')).status, 200);
    assert.equal((await call('/health/ready')).status, 200, 'HH outage must not prevent the HTTP server from starting');
    assert.equal((await call('/health/dictionaries')).status, 503);
    assert.equal(await sql('SELECT count(*) FROM dictionary.directions'), '0', 'an empty HH role document is not a successful load');
    assert.equal((await call('/market/regions')).status, 503);

    roleMode = 'ok'; regionMode = 'invalid';
    await eventually(async () => await sql('SELECT count(*) FROM dictionary.directions') === '2', 'one failed dictionary must not block the other');
    assert.equal(await sql('SELECT count(*) FROM dictionary.regions'), '0', 'malformed hierarchy must not leave partial rows');
    assert.equal(await sql('SELECT version FROM dictionary.region_catalog_state WHERE id=1'), '0');
    const roleRequests = requests.roles;
    await pause(1300);
    assert.equal(requests.roles, roleRequests, 'a successful dictionary is not downloaded again while the other retries');

    regionMode = 'ok';
    await eventually(async () => (await call('/health/dictionaries')).status === 200, 'source recovery must finish initialization automatically');
    const ready = await (await call('/health/dictionaries')).json();
    assert.deepEqual(ready, { status: 'ready', regions: 4, directions: 2, regionHierarchyReady: true });
    assert.equal(await sql('SELECT version FROM dictionary.region_catalog_state WHERE id=1'), '1');
    const catalog = await (await call('/market/regions')).json();
    assert.deepEqual(catalog.regions.find(region => region.id === '67').ancestors, ['113', '66']);
    const counts = { ...requests };
    await pause(1300);
    assert.deepEqual(requests, counts, 'the initializer stops after both dictionaries are ready');

    version = 2; regionMode = 'offline'; roleMode = 'offline';
    await compose('restart', 'market-analytics-service'); base = await address();
    await eventually(async () => (await call('/health/dictionaries')).status === 200, 'populated database must remain usable while HH is offline');
    await pause(1300);
    assert.deepEqual(requests, counts, 'restarting a populated database must not call HH');
    assert.equal(await sql('SELECT name FROM dictionary.regions WHERE id=1'), 'Москва');

    await compose('stop', 'market-analytics-service');
    await sql('DELETE FROM dictionary.directions');
    roleMode = 'ok';
    await compose('start', 'market-analytics-service'); base = await address();
    await eventually(async () => (await call('/health/dictionaries')).status === 200, 'a partially populated database must load only the missing dictionary');
    assert.equal(requests.areas, counts.areas);
    assert.equal(requests.roles, counts.roles + 1);

    // Simulate an existing flat catalogue after the hierarchy migration, then
    // start two replicas. A shared PG lock must produce exactly one HH fetch.
    await compose('stop', 'market-analytics-service');
    await sql("UPDATE dictionary.regions SET parent_id=NULL,ancestors='{}',path='{}'; UPDATE dictionary.region_catalog_state SET hierarchy_ready=false WHERE id=1");
    regionMode = 'ok';
    const beforeReplicas = { ...requests };
    await compose('--profile', 'replica', 'up', '-d', '--no-build', '--wait', '--wait-timeout', '90'); base = await address();
    await eventually(async () => (await call('/health/dictionaries')).status === 200, 'legacy hierarchy must bootstrap too');
    await pause(1500);
    assert.equal(requests.areas, beforeReplicas.areas + 1, 'replicas must not download or commit the same bootstrap twice');
    assert.equal(requests.roles, beforeReplicas.roles);
    assert.equal(await sql('SELECT version FROM dictionary.region_catalog_state WHERE id=1'), '2');
    assert.equal(await sql('SELECT name FROM dictionary.regions WHERE id=1'), 'Москва обновлена');
    assert.equal((await (await call('/market/regions')).json()).regions.length, 4);
    const logs = (await compose('--profile', 'replica', 'logs', '--no-color', 'market-analytics-service', 'market-replica')).stdout;
    assert.match(logs, /will retry/);
    assert.match(logs, /automatic initialization finished/);
    assert.ok(!logs.includes(password), 'bootstrap logs must not contain database secrets');
  } finally {
    try { if (created) await compose('--profile', 'replica', 'down', '--volumes', '--remove-orphans'); }
    finally {
      source.closeAllConnections(); await new Promise(resolve => source.close(resolve));
      await rm(folder, { recursive: true, force: true });
    }
  }
});
