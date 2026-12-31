import { execFile } from 'node:child_process';
import { promisify } from 'node:util';
import { readFile, writeFile, mkdir } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../', import.meta.url));
const local = new URL('.local/ai-skills/', import.meta.url);
const exec = promisify(execFile);
const mode = process.argv[2] || '--dry-run';
const tool = argument => ['compose', 'exec', '-T', 'vacancy-processing-service', 'dotnet', '/app/pilot/AiPilot.dll', argument];
async function docker(args, input) {
  // stdin is data, never shell syntax. No API credentials appear in arguments.
  const pending = exec('docker', args, { cwd: root, timeout: mode === '--run' ? 3600000 : 120000, maxBuffer: 8_000_000 });
  pending.child.stdin.end(input);
  return pending;
}
async function exportReviews() {
  const result = await docker(tool('--export'));
  await writeFile(new URL('reviews.jsonl', local), result.stdout, { mode: 0o600 });
  console.log('Отчёт: demo/.local/ai-skills/reviews.jsonl');
}
try {
  if (!['--dry-run', '--run', '--status', '--export'].includes(mode) || process.argv.length > 3)
    throw new Error('Использование: node demo/ai-skills-pilot.mjs [--dry-run|--run|--status|--export]');
  if (mode === '--run') {
    // Refresh only this container so a key edited in .env reaches its environment.
    await docker(['compose', 'up', '-d', '--no-deps', 'vacancy-processing-service']);
  }
  const status = JSON.parse((await docker(tool('--status'))).stdout);
  if (mode === '--status') { console.log(JSON.stringify(status, null, 2)); process.exit(0); }
  await mkdir(local, { recursive: true, mode: 0o700 });
  if (mode === '--export') { await exportReviews(); process.exit(0); }
  if (mode === '--run' && !status.keyConfigured) throw new Error('Добавьте ZAI_API_KEY в локальный .env. Ключ в чат не нужен.');
  const sql = await readFile(new URL('../backend/Services/VacancyProcessingService/tools/AiPilot/sample.sql', import.meta.url), 'utf8');
  const sample = (await docker(['compose', 'exec', '-T', 'auth-db', 'psql', '-X', '-qAt', '-v', 'ON_ERROR_STOP=1', '-U', 'auth', '-d', 'skill_day_auth'], sql)).stdout;
  await writeFile(new URL('sample.jsonl', local), sample, { mode: 0o600 });
  const rows = sample.trim() ? sample.trim().split('\n').length : 0;
  console.log(`Выбрано вакансий: ${rows}. Режим: ${mode === '--run' ? 'облачный пилот' : 'без обращения к ИИ'}.`);
  const result = await docker(tool(mode), sample);
  if (result.stderr.trim()) console.log(result.stderr.trim());
  if (mode === '--run') {
    await writeFile(new URL('last-run.jsonl', local), result.stdout, { mode: 0o600 });
    await exportReviews();
  } else console.log('Входные данные: demo/.local/ai-skills/sample.jsonl');
} catch (failure) {
  // Avoid echoing raw external-process output: it may contain private input.
  if (typeof failure.code === 'number') {
    console.error(`Проверка завершилась с кодом ${failure.code}. Проверьте --status; если API уже вызывался, выгрузите --export.`);
  } else console.error(failure.message);
  process.exitCode = 1;
}
