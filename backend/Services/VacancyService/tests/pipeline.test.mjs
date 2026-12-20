import test from 'node:test';
import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { promisify } from 'node:util';
import { createServer } from 'node:http';
import { mkdtemp, writeFile, rm, readFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { randomUUID } from 'node:crypto';
import { fileURLToPath } from 'node:url';

const exec = promisify(execFile);
const root = fileURLToPath(new URL('../../../../', import.meta.url));
const run = (args, timeout = 180000) => exec('docker', args, { cwd: root, timeout, maxBuffer: 4_000_000 });

test('Collector -> real Kafka -> processor -> PostgreSQL -> snapshot API; Kafka replay is idempotent', { timeout: 300000 }, async () => {
  const project = 'skill-day-vacancy-pipeline-test-' + randomUUID().slice(0, 8);
  const folder = await mkdtemp(join(tmpdir(), project));
  const file = join(folder, 'compose.json');
  const password = randomUUID();
  const catalog = JSON.parse(await readFile(new URL('../../SkillService/catalog.example.json', import.meta.url), 'utf8'));
  catalog.version = 42; catalog.skills.find(skill => skill.code === 'sql').synonyms = ['Structured Query Language'];
  let catalogAvailable = false, catalogRequests = 0;
  const hh = createServer((request, response) => {
    response.setHeader('content-type', 'application/json');
    const url = new URL(request.url, 'http://localhost');
    if (url.pathname === '/skills/catalog') {
      catalogRequests++;
      assert.equal(request.headers.authorization, undefined);
      if (!catalogAvailable) { response.writeHead(503); return response.end('{}'); }
      return response.end(JSON.stringify(catalog));
    }
    if (url.pathname === '/vacancies') return response.end(JSON.stringify({ found: 2, items: ['123', '124'].map(id => ({ id,
      name: url.searchParams.get('text'), area: { id: '1', name: 'Москва' },
      alternate_url: 'https://hh.ru/vacancy/' + id, work_format: [{ id: 'REMOTE', name: 'Удалённо' }] })) }));
    if (url.pathname === '/vacancies/123') return response.end(JSON.stringify({
      description: '<h3>Требования</h3><p>Знание Structured Query Language</p><h3>Будет плюсом</h3><p>Git</p><h3>Условия</h3><p>PRIVATE TEST VACANCY TEXT</p>',
      key_skills: [{ name: 'SQL' }, { name: 'Git' }] }));
    if (url.pathname === '/vacancies/124') return response.end(JSON.stringify({
      description: '<h3>Требования</h3><p>SQL или Git</p>', key_skills: [{ name: 'SQL' }, { name: 'Git' }] }));
    response.writeHead(404); response.end('{}');
  });
  const compose = (...args) => run(['compose', '-p', project, '-f', file, ...args]);
  let created = false;
  try {
    await new Promise(resolve => hh.listen(0, '0.0.0.0', resolve));
    const config = JSON.parse((await run(['compose', '-f', 'compose.yaml', '-f', 'compose.vacancies.yaml', 'config', '--format', 'json'])).stdout);
    const names = ['kafka', 'kafka-init', 'vacancy-service', 'vacancy-processing-service', 'vacancy-collector-service'];
    const services = Object.fromEntries(names.map(name => {
      const { networks, restart, ports, ...service } = config.services[name];
      if (service.build) service.image = 'skill-day-' + name + ':latest';
      return [name, service];
    }));
    services.kafka.volumes = [{ type: 'volume', source: 'test-kafka-data', target: '/var/lib/kafka/data' }];
    services['test-db'] = { image: 'postgres:17-alpine', environment: { POSTGRES_PASSWORD: password, POSTGRES_DB: 'vacancy_pipeline_test' },
      healthcheck: { test: ['CMD-SHELL', 'pg_isready -h 127.0.0.1 -U postgres -d vacancy_pipeline_test'], interval: '1s', timeout: '3s', retries: 30 } };
    const storage = services['vacancy-service'];
    storage.environment.ConnectionStrings__DefaultConnection = 'Host=test-db;Database=vacancy_pipeline_test;Username=postgres';
    storage.environment.Database__Password = password;
    delete storage.environment.OTEL_EXPORTER_OTLP_ENDPOINT;
    storage.depends_on = { 'test-db': { condition: 'service_healthy' }, 'kafka-init': { condition: 'service_completed_successfully' } };
    storage.ports = [{ target: 8080, published: '0', host_ip: '127.0.0.1' }];
    const processing = services['vacancy-processing-service'];
    processing.environment.Skills__Address = `http://host.docker.internal:${hh.address().port}/`;
    processing.environment.Skills__CacheSeconds = '0';
    processing.extra_hosts = ['host.docker.internal:host-gateway'];
    processing.depends_on = { 'kafka-init': { condition: 'service_completed_successfully' } };
    const collector = services['vacancy-collector-service'];
    collector.environment.Hh__BaseUrl = `http://host.docker.internal:${hh.address().port}/`;
    collector.environment.Hh__Authorization = '';
    collector.environment.Hh__UserAgent = 'skill-day-integration-test/1.0';
    collector.environment.Collector__ScheduledCollection = 'false';
    collector.extra_hosts = ['host.docker.internal:host-gateway'];
    collector.ports = [{ target: 8080, published: '0', host_ip: '127.0.0.1' }];
    await writeFile(file, JSON.stringify({ services, volumes: { 'test-kafka-data': {} } }));
    created = true;
    await compose('up', '-d', '--build', '--wait', '--wait-timeout', '120');
    async function address(service) {
      const port = (await compose('port', service, '8080')).stdout.trim(); return 'http://' + port;
    }
    let api = await address('vacancy-service'); const collect = await address('vacancy-collector-service');
    assert.equal((await fetch(api + '/vacancies/snapshots/latest?direction=analyst')).status, 503);
    let response;
    for (let attempt = 0; attempt < 50; attempt++) {
      try { response = await fetch(collect + '/api/v1/collector/collect', { method: 'POST' }); break; }
      catch { await new Promise(resolve => setTimeout(resolve, 100)); }
    }
    assert.ok(response); assert.equal(response.status, 200);
    const result = await response.json(); assert.equal(result.published, 6); assert.equal(result.failed, 0);
    for (let attempt = 0; attempt < 100 && catalogRequests === 0; attempt++) await new Promise(resolve => setTimeout(resolve, 50));
    assert.ok(catalogRequests > 0, 'processing requests the real HTTP catalogue endpoint');
    assert.equal((await fetch(api + '/vacancies/snapshots/latest?direction=analyst')).status, 503,
      'unavailable catalogue cannot be replaced with a completed empty classification');
    catalogAvailable = true;
    async function snapshot(direction) {
      for (let attempt = 0; attempt < 200; attempt++) {
        const answer = await fetch(api + '/vacancies/snapshots/latest?direction=' + direction);
        if (answer.ok) return answer.json();
        await new Promise(resolve => setTimeout(resolve, 100));
      }
      throw new Error('No complete snapshot for ' + direction);
    }
    const snapshots = await Promise.all(['analyst', 'csharp', 'qa'].map(snapshot));
    assert.equal(new Set(snapshots.map(value => value.snapshotId)).size, 1);
    for (const [index, document] of snapshots.entries()) {
      assert.equal(document.vacancies.length, 2);
      assert.equal(document.vacancies[0].direction, ['analyst', 'csharp', 'qa'][index]);
      assert.equal(document.vacancies[0].region, 'Москва'); assert.equal(document.vacancies[0].remote, true);
      assert.equal(document.vacancies[0].structureRecognized, true);
      assert.deepEqual(document.vacancies[0].required, ['sql']); assert.deepEqual(document.vacancies[0].desired, ['git']);
      assert.deepEqual(document.vacancies[0].mentioned, []);
      assert.equal(document.vacancies[1].structureRecognized, false);
      assert.ok(!JSON.stringify(document).includes('PRIVATE TEST'));
    }
    const metadata = (await compose('exec', '-T', 'test-db', 'psql', '-U', 'postgres', '-d', 'vacancy_pipeline_test', '-At', '-c',
      "SELECT payload->>'catalogVersion', payload->>'classifierVersion' FROM vacancy.vacancies WHERE external_id='123' LIMIT 1")).stdout.trim();
    assert.equal(metadata, '42|rules-v1');
    await compose('stop', 'vacancy-service');
    await compose('exec', '-T', 'kafka', '/opt/kafka/bin/kafka-consumer-groups.sh', '--bootstrap-server', 'kafka:9092',
      '--group', 'vacancy-storage-service', '--topic', 'vacancies.processed', '--reset-offsets', '--to-earliest', '--execute');
    await compose('up', '-d', '--wait', '--wait-timeout', '60', 'vacancy-service');
    api = await address('vacancy-service'); // Docker may assign a new ephemeral host port on start.
    // Let the replay pass through all partitions, then assert the durable result is unchanged.
    let replayed = false;
    for (let attempt = 0; attempt < 100; attempt++) {
      const progress = (await compose('exec', '-T', 'kafka', '/opt/kafka/bin/kafka-consumer-groups.sh', '--bootstrap-server', 'kafka:9092',
        '--group', 'vacancy-storage-service', '--describe')).stdout;
      const lines = progress.split('\n').filter(line => /^vacancy-storage-service\s/.test(line));
      if (lines.length === 3 && lines.every(line => line.trim().split(/\s+/)[5] === '0')) { replayed = true; break; }
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    assert.ok(replayed, 'Kafka consumer caught up after replay');
    assert.deepEqual(await Promise.all(['analyst', 'csharp', 'qa'].map(snapshot)), snapshots);
  } catch (error) {
    if (created) {
      const report = await compose('logs', '--tail', '30', 'vacancy-service', 'vacancy-processing-service', 'vacancy-collector-service').catch(() => null);
      if (report) console.error(report.stdout.split('\n').map(line => {
        const separator = line.indexOf('| ');
        try { return line.slice(0, separator + 2) + JSON.parse(line.slice(separator + 2)).Message; }
        catch { return line; }
      }).join('\n'));
    }
    throw error;
  } finally {
    if (created) await compose('down', '--volumes', '--remove-orphans');
    hh.closeAllConnections(); await new Promise(resolve => hh.close(resolve));
    await rm(folder, { recursive: true, force: true });
  }
});
