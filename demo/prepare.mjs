import { mkdir, readFile, writeFile, chmod } from 'node:fs/promises';
import { randomBytes } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { Client, base, authConfiguration, mailLink } from '../backend/Services/AuthService/tests/helpers.mjs';
import { sql } from '../backend/Services/SkillService/tests/helpers.mjs';

// This prepares ONLY owned local demonstration accounts, never another user's
// profile, the skill catalogue, source vacancies or their manual-review flags.
if (!['http://127.0.0.1:8080', 'http://localhost:8080'].includes(base)) throw Error('Use the local Compose origin for this demo.');
const directory = fileURLToPath(new URL('./.local/', import.meta.url));
const file = directory + 'accounts.json';
await mkdir(directory, { recursive: true, mode: 0o700 });
await chmod(directory, 0o700);
let state;
try { state = JSON.parse(await readFile(file, 'utf8')); }
catch (error) { if (error.code !== 'ENOENT') throw error; state = { schemaVersion: 1, origin: base, accounts: {} }; }
if (state.origin !== base || state.schemaVersion !== 1) throw Error('The saved demo settings belong to another origin/version.');
const persist = () => writeFile(file, JSON.stringify(state, null, 2) + '\n', { mode: 0o600 });
await persist(); await chmod(file, 0o600);
async function api(path, client, body, method = body === undefined ? 'GET' : 'PUT') {
  const response = await fetch(base + '/api/' + path, { method,
    headers: { ...(client ? { Authorization: 'Bearer ' + client.token } : {}), ...(body === undefined ? {} : { 'content-type': 'application/json' }) },
    ...(body === undefined ? {} : { body: JSON.stringify(body) }) });
  const data = await response.json();
  if (!response.ok) throw Error(`${method} ${path}: ${response.status} ${data.title || ''}`);
  return { data, traceId: response.headers.get('x-trace-id') };
}
const healthy = await api('health/services');
if (healthy.data.status !== 'ready') throw Error('Start the Compose services before preparing the demo.');
const policy = await authConfiguration();
const clients = {};
for (const role of ['user','admin']) {
  const client = new Client();
  if (!state.accounts[role]) {
    state.accounts[role] = { email: `customer-demo-${role}-${randomBytes(5).toString('hex')}@example.test`, password: randomBytes(24).toString('base64url'), registered: false };
    await persist();
  }
  const account = state.accounts[role];
  if (!/^customer-demo-(user|admin)-[a-f0-9]+@example\.test$/.test(account.email)) throw Error('Refusing to modify an account not created by this demo.');
  if (!account.registered) {
    await client.call('/register', { email: account.email, password: account.password }, { expected: 202 });
    if (policy.requireConfirmedEmail) await client.call('/confirm-email', await mailLink(account.email, 'confirm-email'), { expected: 204 });
    account.registered = true; await persist();
  }
  await client.login(account.email, account.password);
  const id = JSON.parse(Buffer.from(client.token.split('.')[1], 'base64url')).sub;
  if (!/^[a-f0-9-]{36}$/.test(id) || account.id && account.id !== id) throw Error('The account identity changed.');
  account.id = id;
  if (role === 'admin') {
    sql(`INSERT INTO auth."AspNetUserRoles" ("UserId","RoleId") SELECT '${id}',"Id" FROM auth."AspNetRoles" WHERE "Name"='Admin' ON CONFLICT DO NOTHING;`);
    await client.login(account.email, account.password);
    const me = await client.call('/me', undefined, { method: 'GET', auth: true, expected: 200 });
    if (!me.json.roles.includes('Admin')) throw Error('The local Admin role is not available.');
  }
  clients[role] = client; await persist();
}

const catalog = (await api('skills/catalog')).data;
const direction = 'analyst', regions = ['Москва'];
const user = clients.user;
const profile = (await api('profile/me', user)).data;
const basics = catalog.skills.filter(skill => skill.basicFor.includes(direction)).map(skill => skill.name);
const normalize = value => value.normalize('NFKC').trim().replace(/\s+/g,' ').toUpperCase();
const names = new Map(), codes = new Map(catalog.skills.map(skill => [skill.code,skill.name]));
for (const skill of catalog.skills) for (const term of [skill.name,...skill.synonyms]) names.set(normalize(term),skill.name);
const snapshotResponse = await fetch('http://127.0.0.1:8082/vacancies/snapshots/latest?direction=' + direction);
if (!snapshotResponse.ok) throw Error('The demo needs a completed real vacancy slice; run the collector first.');
const snapshot = await snapshotResponse.json();
const jobs = snapshot.vacancies.filter(job => job.structureRecognized && job.directionRelevant !== false && !job.excluded && job.region === regions[0])
  .map(job => ({ ...job, required: [...new Set(job.required.map(term => codes.get(term) || names.get(normalize(term))))] }))
  .filter(job => job.required.length > 0 && job.required.every(Boolean));
const covered = skills => jobs.filter(job => job.required.every(skill => skills.includes(skill))).length;
const candidates = [];
for (const name of [...new Set(['SQL',...basics])]) {
  const known = basics.filter(skill => skill !== name);
  for (const job of [null,...jobs.filter(job => job.required.includes(name)).sort((a,b) => a.required.length-b.required.length)]) {
    const skills = [...new Set([...known,...(job?.required || []).filter(skill => skill !== name)])];
    if (skills.length > 12) continue;
    const before = covered(skills), after = covered([...skills,name]);
    if (after > before) candidates.push({ name, skills, before, after });
  }
}
candidates.sort((a,b) => Number(b.name === 'SQL')-Number(a.name === 'SQL') || a.skills.length-b.skills.length || (b.after-b.before)-(a.after-a.before));
const chosen = candidates[0];
if (!chosen) throw Error('No measurable single-skill example in this slice. No profile has been changed.');
if (profile.version > 0 && !process.argv.includes('--reset-profile')) throw Error('This owned demo profile is already saved. Pass --reset-profile to restore its starting skills.');
const saved = (await api('profile/me', user, { direction, level: 'all', regions, skills: chosen.skills, version: profile.version })).data;
const initial = await api(`recommendations/plan?profileVersion=${saved.version}`, user);
const metric = initial.data.basics.find(item => item.skill === chosen.name);
if (!metric || initial.data.total !== jobs.length || metric.gain !== chosen.after-chosen.before || metric.gain <= 0)
  throw Error('The server calculation does not confirm the proposed example.');
const skill = catalog.skills.find(skill => skill.name === chosen.name);
const evidence = initial.data.jobs.find(job => metric.basisIds.includes(job.id));
const statistics = await api('market/statistics?direction=analyst&region=' + encodeURIComponent(regions[0]));
state.prepared = { preparedAt: new Date().toISOString(), direction, regions, level: 'all', skills: chosen.skills,
  nextSkill: { code: skill.code, name: skill.name }, total: initial.data.total, before: initial.data.covered,
  after: metric.after, gain: metric.gain, snapshotDate: initial.data.snapshotDate,
  evidence: { id: evidence.id, title: evidence.title, url: evidence.url },
  profileVersion: saved.version, planTraceId: initial.traceId, marketTraceId: statistics.traceId,
  planTraceUrl: 'http://127.0.0.1:18888/traces/detail/' + initial.traceId };
await persist();
console.log(`Demo ready. ${state.prepared.nextSkill.name}: coverage ${state.prepared.before} → ${state.prepared.after} of ${state.prepared.total}; gain +${state.prepared.gain}.`);
console.log('Accounts and measured scenario: ' + file);
