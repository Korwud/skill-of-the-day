import test from 'node:test';
import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { promisify } from 'node:util';
import { randomUUID } from 'node:crypto';
import { fileURLToPath } from 'node:url';
const exec = promisify(execFile), root = fileURLToPath(new URL('../../../../', import.meta.url));
const run = (file, args, extra = {}) => exec(file, args, { cwd: root, timeout: 90000, maxBuffer: 2_000_000, ...extra });
test('Persistent scheduling, restart recovery, retries and replica exclusion use a real isolated PostgreSQL', { timeout: 120000 }, async () => {
  const name = 'skill-day-scheduling-test-' + randomUUID().slice(0, 8), password = randomUUID();
  let started = false;
  try {
    await run('docker', ['run', '-d', '--name', name, '-e', 'POSTGRES_DB=scheduling_test', '-e', 'POSTGRES_PASSWORD=' + password, '-p', '127.0.0.1::5432', 'postgres:17-alpine']); started = true;
    for (let attempt = 0; ; attempt++) {
      try { await run('docker', ['exec', name, 'pg_isready', '-h', '127.0.0.1', '-U', 'postgres']); break; }
      catch { if (attempt > 100) throw Error('Test PostgreSQL not ready'); await new Promise(resolve => setTimeout(resolve, 100)); }
    }
    const inspection = JSON.parse((await run('docker', ['inspect', name])).stdout)[0];
    const port = inspection.NetworkSettings.Ports['5432/tcp'][0].HostPort;
    const connection = `Host=127.0.0.1;Port=${port};Database=scheduling_test;Username=postgres;Password=${password}`;
    const result = await run('dotnet', ['backend/Services/VacancyCollectorService/tests/Scheduling/bin/Release/net10.0/Scheduling.dll'], { env: { ...process.env, COLLECTOR_TEST_CONNECTION: connection } });
    console.log(result.stdout.trim()); assert.match(result.stdout, /RESULT \d+ scheduling checks passed/);
  } finally { if (started) await run('docker', ['rm', '-f', '-v', name]); }
});
