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
const run = (args, timeout = 180000) => exec('docker', args, { cwd: root, timeout, maxBuffer: 4_000_000 });
const messages = output => output.split('\n').map(line => {
  const separator = line.indexOf('| ');
  try { return line.slice(0, separator + 2) + JSON.parse(line.slice(separator + 2)).Message; }
  catch { return line; }
}).join('\n');

test('Collector -> Kafka -> classifier -> SkillService IDs -> atomic vacancy links in separate databases; replay is idempotent', { timeout: 360000 }, async () => {
  const project = 'skill-day-vacancy-pipeline-test-' + randomUUID().slice(0, 8);
  const folder = await mkdtemp(join(tmpdir(), project));
  const file = join(folder, 'compose.json');
  const password = randomUUID(), session = randomUUID(), adminId = randomUUID();
  const hh = createServer((request, response) => {
    response.setHeader('content-type', 'application/json');
    const url = new URL(request.url, 'http://localhost');
    if (url.pathname === '/auth/me') {
      if (request.headers.authorization !== 'Bearer ' + session) { response.writeHead(401); return response.end('{}'); }
      return response.end(JSON.stringify({ id: adminId, roles: ['Admin'] }));
    }
    if (url.pathname === '/vacancies') return response.end(JSON.stringify({ found: 2, items: ['123', '124'].map(id => ({ id,
      name: url.searchParams.get('text') === 'Тестировщик' ? 'Тестировщик ПО' : url.searchParams.get('text'), area: { id: '1', name: 'Москва' },
      alternate_url: 'https://hh.ru/vacancy/' + id, work_format: [{ id: 'REMOTE', name: 'Удалённо' }] })) }));
    if (url.pathname === '/vacancies/123') return response.end(JSON.stringify({
      description: '<h3>Требования</h3><p>Знание Structured Query Language</p><h3>Будет плюсом</h3><p>Git</p><h3>Условия</h3><p>PRIVATE TEST VACANCY TEXT</p>',
      key_skills: [{ name: 'SQL' }, { name: 'Git' }] }));
    if (url.pathname === '/vacancies/124') return response.end(JSON.stringify({
      description: '<h3>Требования</h3><p>SQL или Git</p>', key_skills: [{ name: 'SQL' }, { name: 'Git' }, { name: 'New Technology' }] }));
    response.writeHead(404); response.end('{}');
  });
  const compose = (...args) => run(['compose', '-p', project, '-f', file, ...args]);
  let created = false;
  try {
    await new Promise(resolve => hh.listen(0, '0.0.0.0', resolve));
    const config = JSON.parse((await run(['compose', '-f', 'compose.yaml', '-f', 'compose.vacancies.yaml', 'config', '--format', 'json'])).stdout);
    const names = ['kafka', 'kafka-init', 'skill-service', 'vacancy-service', 'vacancy-processing-service', 'vacancy-collector-service', 'market-analytics-service'];
    const services = Object.fromEntries(names.map(name => {
      const { networks, restart, ports, ...service } = config.services[name];
      if (service.build) service.image = 'skill-day-' + name + ':latest';
      return [name, service];
    }));
    services.kafka.volumes = [{ type: 'volume', source: 'test-kafka-data', target: '/var/lib/kafka/data' }];
    services['test-db'] = { image: 'postgres:17-alpine', environment: { POSTGRES_PASSWORD: password, POSTGRES_DB: 'vacancy_pipeline_test' },
      healthcheck: { test: ['CMD-SHELL', 'pg_isready -h 127.0.0.1 -U postgres -d vacancy_pipeline_test'], interval: '1s', timeout: '3s', retries: 30 } };
    services['test-skill-db'] = { image: 'postgres:17-alpine', environment: { POSTGRES_PASSWORD: password, POSTGRES_DB: 'skill_pipeline_test' },
      healthcheck: { test: ['CMD-SHELL', 'pg_isready -h 127.0.0.1 -U postgres -d skill_pipeline_test'], interval: '1s', timeout: '3s', retries: 30 } };
    const skills = services['skill-service'];
    skills.environment.ConnectionStrings__SkillDb = 'Host=test-skill-db;Database=skill_pipeline_test;Username=postgres';
    skills.environment.Database__Password = password;
    skills.environment.Kafka__Enabled = 'false'; // HTTP is ready, but the independent Kafka consumer is delayed.
    delete skills.environment.OTEL_EXPORTER_OTLP_ENDPOINT;
    skills.depends_on = { 'test-skill-db': { condition: 'service_healthy' }, 'kafka-init': { condition: 'service_completed_successfully' } };
    skills.ports = [{ target: 8080, published: '0', host_ip: '127.0.0.1' }];
    const storage = services['vacancy-service'];
    storage.environment.ConnectionStrings__DefaultConnection = 'Host=test-db;Database=vacancy_pipeline_test;Username=postgres';
    storage.environment.Database__Password = password;
    delete storage.environment.OTEL_EXPORTER_OTLP_ENDPOINT;
    storage.depends_on = { 'test-db': { condition: 'service_healthy' }, 'kafka-init': { condition: 'service_completed_successfully' },
      'skill-service': { condition: 'service_healthy' } };
    storage.ports = [{ target: 8080, published: '0', host_ip: '127.0.0.1' }];
    const market = services['market-analytics-service'];
    market.environment.ConnectionStrings__DefaultConnection = 'Host=test-db;Database=vacancy_pipeline_test;Username=postgres';
    market.environment.Database__Password = password;
    delete market.environment.OTEL_EXPORTER_OTLP_ENDPOINT;
    market.depends_on = { 'vacancy-service': { condition: 'service_healthy' } };
    market.ports = [{ target: 8080, published: '0', host_ip: '127.0.0.1' }];
    const processing = services['vacancy-processing-service'];
    processing.environment.Skills__CacheSeconds = '0';
    // Keep cloud calls and audit storage isolated from the developer's pilot.
    processing.environment.AiSkills__Enabled = 'false';
    processing.environment.AiSkills__ApiKey = '';
    processing.volumes = [{ type: 'volume', source: 'test-ai-skill-reviews', target: '/var/lib/skill-day/ai-skills' }];
    const collector = services['vacancy-collector-service'];
    collector.environment.Hh__BaseUrl = `http://host.docker.internal:${hh.address().port}/`;
    collector.environment.Hh__Authorization = '';
    collector.environment.Hh__UserAgent = 'skill-day-integration-test/1.0';
    collector.environment.Collector__ScheduledCollection = 'false';
    collector.environment.Collector__PollSeconds = '1';
    collector.environment.ConnectionStrings__DefaultConnection = 'Host=test-db;Database=vacancy_pipeline_test;Username=postgres';
    collector.environment.Database__Password = password;
    collector.environment.Auth__Address = `http://host.docker.internal:${hh.address().port}/`;
    delete collector.environment.OTEL_EXPORTER_OTLP_ENDPOINT;
    collector.depends_on = { 'test-db': { condition: 'service_healthy' }, 'vacancy-service': { condition: 'service_healthy' }, 'kafka-init': { condition: 'service_completed_successfully' } };
    collector.extra_hosts = ['host.docker.internal:host-gateway'];
    collector.ports = [{ target: 8080, published: '0', host_ip: '127.0.0.1' }];
    const volumes = { 'test-kafka-data': {}, 'test-ai-skill-reviews': {} };
    await writeFile(file, JSON.stringify({ services, volumes }));
    created = true;
    await compose('up', '-d', '--build', '--wait', '--wait-timeout', '120');
    async function address(service) {
      const port = (await compose('port', service, '8080')).stdout.trim(); return 'http://' + port;
    }
    let api = await address('vacancy-service'); const collect = await address('vacancy-collector-service');
    const publicMarket = await address('market-analytics-service');
    assert.equal((await fetch(publicMarket + '/market/statistics?direction=analyst')).status, 503);
    const sql = async (service, db, statement) => (await compose('exec', '-T', service, 'psql', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres', '-d', db, '-At', '-c', statement)).stdout.trim();
    await sql('test-skill-db', 'skill_pipeline_test', "INSERT INTO skill.skill_synonyms(skill_id,synonym) SELECT id,'Structured Query Language' FROM skill.skills WHERE code='sql'; UPDATE skill.catalog_state SET version=2;");
    const resolve = async (key) => fetch(await address('skill-service') + '/internal/skills/vacancies/resolve', {
      method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(key) });
    assert.equal((await resolve({ snapshot: randomUUID(), direction: 'analyst', vacancyId: '123' })).status, 409);
    assert.equal((await resolve({ snapshot: randomUUID(), direction: 'bad', vacancyId: '123' })).status, 400);
    assert.equal((await fetch(api + '/vacancies/snapshots/latest?direction=analyst')).status, 503);
    let response;
    for (let attempt = 0; attempt < 50; attempt++) {
      try { response = await fetch(collect + '/api/v1/collector/collect', { method: 'POST', headers: { authorization: 'Bearer ' + session } }); break; }
      catch { await new Promise(resolve => setTimeout(resolve, 100)); }
    }
    assert.ok(response); assert.equal(response.status, 202);
    const queued = await response.json(); assert.equal(queued.status, 'queued');
    let waiting = false;
    for (let attempt = 0; attempt < 80; attempt++) {
      if (messages((await compose('logs', '--tail', '100', 'vacancy-service')).stdout).includes('Ожидание ID навыков')) { waiting = true; break; }
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    assert.ok(waiting, 'storage retries while the independent skill consumer has not processed the event');
    assert.equal((await fetch(api + '/vacancies/snapshots/latest?direction=analyst')).status, 503,
      'pending skill IDs cannot be replaced with a completed snapshot');
    assert.equal(await sql('test-db', 'vacancy_pipeline_test', 'SELECT count(*) FROM vacancy.vacancies'), '0');
    skills.environment.Kafka__Enabled = 'true';
    await writeFile(file, JSON.stringify({ services, volumes }));
    await compose('up', '-d', '--no-deps', '--wait', '--wait-timeout', '60', 'skill-service');
    async function snapshot(direction) {
      for (let attempt = 0; attempt < 200; attempt++) {
        const answer = await fetch(api + '/vacancies/snapshots/latest?direction=' + direction);
        if (answer.ok) return answer.json();
        await new Promise(resolve => setTimeout(resolve, 100));
      }
      throw new Error('No complete snapshot for ' + direction);
    }
    const snapshots = await Promise.all(['analyst', 'csharp', 'qa'].map(snapshot));
    const statisticsResponse = await fetch(publicMarket + '/market/statistics?direction=analyst');
    assert.equal(statisticsResponse.status, 200);
    const statistics = await statisticsResponse.json();
    assert.equal(statistics.snapshotId, snapshots[0].snapshotId);
    assert.equal(statistics.total, 2); assert.equal(statistics.excludedVacancies, 0);
    assert.deepEqual(statistics.ranking, [
      { skill: 'Git', category: 'required', count: 2, delta: null },
      { skill: 'SQL', category: 'required', count: 2, delta: null },
      { skill: 'New Technology', category: 'required', count: 1, delta: null }
    ]);
    assert.equal(statistics.trends.length, 1);
    assert.equal(statistics.source, 'vacancy-service');
    assert.equal(new Set(snapshots.map(value => value.snapshotId)).size, 1);
    for (const [index, document] of snapshots.entries()) {
      assert.equal(document.vacancies.length, 2);
      assert.equal(document.vacancies[0].direction, ['analyst', 'csharp', 'qa'][index]);
      assert.equal(document.vacancies[0].region, 'Москва'); assert.equal(document.vacancies[0].remote, true);
      assert.equal(document.vacancies[0].structureRecognized, true);
      assert.deepEqual(document.vacancies[0].required, ['git', 'sql']); assert.deepEqual(document.vacancies[0].desired, []);
      assert.equal(document.classifierVersion, 'hh-key-skills-auto-v2'); assert.equal(document.catalogVersion, 3);
      assert.deepEqual(document.vacancies[0].mentioned, []);
      assert.equal(document.vacancies[1].structureRecognized, true); assert.equal(document.vacancies[1].required.length, 3);
      assert.ok(!JSON.stringify(document).includes('PRIVATE TEST'));
    }
    const metadata = (await compose('exec', '-T', 'test-db', 'psql', '-U', 'postgres', '-d', 'vacancy_pipeline_test', '-At', '-c',
      "SELECT payload->>'catalogVersion', payload->>'classifierVersion' FROM vacancy.vacancies WHERE external_id='123' LIMIT 1")).stdout.trim();
    assert.match(metadata, /^[23]\|hh-key-skills-auto-v2$/);
    const key = { snapshot: snapshots[0].snapshotId, direction: 'analyst', vacancyId: '123' };
    const resolved = await resolve(key); assert.equal(resolved.status, 200);
    const mapping = await resolved.json();
    assert.deepEqual(mapping.skills.map(({ code, category }) => [code, category]), [['git', 'required'], ['sql', 'required']]);
    const links = await sql('test-db', 'vacancy_pipeline_test', "SELECT json_agg(json_build_object('id',vs.skill_id,'category',vs.category) ORDER BY vs.skill_id)::text FROM vacancy.vacancy_skills vs JOIN vacancy.vacancies v ON vs.vacancy_id=v.id JOIN vacancy.vacancy_snapshots s ON s.id=v.snapshot_id WHERE v.external_id='123' AND s.direction='analyst'");
    assert.deepEqual(JSON.parse(links), mapping.skills.map(({ id, category }) => ({ id, category })).sort((a,b) => a.id-b.id));
    const counts = async () => [
      await sql('test-db', 'vacancy_pipeline_test', 'SELECT (SELECT count(*) FROM vacancy.vacancies),(SELECT count(*) FROM vacancy.vacancy_skills)'),
      await sql('test-skill-db', 'skill_pipeline_test', 'SELECT (SELECT count(*) FROM skill.vacancy_ingestions),(SELECT count(*) FROM skill.unrecognized_terms),(SELECT count(*) FROM skill.unrecognized_occurrences),(SELECT count(*) FROM skill.skills)')
    ];
    // The unknown structured tag becomes a canonical skill; prose is never imported.
    assert.deepEqual(JSON.parse(await sql('test-skill-db', 'skill_pipeline_test',
      "SELECT json_agg(name)::text FROM skill.skills WHERE name='New Technology'")),
      ['New Technology']);
    assert.deepEqual(await counts(), ['6|15', '6|0|0|19']);
    // Both consumers can restart and replay the same partitions independently.
    await compose('stop', 'vacancy-service', 'skill-service');
    for (const group of ['vacancy-storage-service', 'skill-vacancy-ingestion'])
      await compose('exec', '-T', 'kafka', '/opt/kafka/bin/kafka-consumer-groups.sh', '--bootstrap-server', 'kafka:9092',
        '--group', group, '--topic', 'vacancies.processed', '--reset-offsets', '--to-earliest', '--execute');
    await compose('up', '-d', '--wait', '--wait-timeout', '60', 'skill-service', 'vacancy-service');
    api = await address('vacancy-service'); // Docker may assign a new ephemeral host port on start.
    // Let the replay pass through all partitions, then assert the durable result is unchanged.
    for (const group of ['vacancy-storage-service', 'skill-vacancy-ingestion']) {
      let replayed = false;
      for (let attempt = 0; attempt < 100; attempt++) {
      const progress = (await compose('exec', '-T', 'kafka', '/opt/kafka/bin/kafka-consumer-groups.sh', '--bootstrap-server', 'kafka:9092',
        '--group', group, '--describe')).stdout;
      const lines = progress.split('\n').filter(line => line.startsWith(group + ' '));
      if (lines.length === 3 && lines.every(line => line.trim().split(/\s+/)[5] === '0')) { replayed = true; break; }
      await new Promise(resolve => setTimeout(resolve, 100));
      }
      assert.ok(replayed, group + ' caught up after replay');
    }
    assert.deepEqual(await Promise.all(['analyst', 'csharp', 'qa'].map(snapshot)), snapshots);
    assert.deepEqual(await counts(), ['6|15', '6|0|0|19']);
    assert.deepEqual(await (await resolve(key)).json(), mapping);
  } catch (error) {
    if (created) {
      const report = await compose('logs', '--tail', '30', 'skill-service', 'vacancy-service', 'vacancy-processing-service', 'vacancy-collector-service').catch(() => null);
      if (report) console.error(messages(report.stdout));
    }
    throw error;
  } finally {
    try { if (created) await compose('down', '--volumes', '--remove-orphans'); }
    finally {
      hh.closeAllConnections(); await new Promise(resolve => hh.close(resolve));
      await rm(folder, { recursive: true, force: true });
    }
  }
});
