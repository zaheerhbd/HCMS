// FHIR Challenge — end-to-end API smoke test (run before a demo / after a deploy).
//
//   HCMS_API=https://<api-host>/api HCMS_USER=<user> HCMS_PASSWORD=<password> node scripts/challenge-smoke.mjs
//   add SEED=1 (Admin user) to seed / top up demo vitals first.
//
// Prints status codes, timings, counts and NEWS2 bands only — no tokens.
// It does NOT create or edit patients (read-only unless SEED=1).

const api = process.env.HCMS_API ?? 'http://localhost:5144/api';
const user = process.env.HCMS_USER;
const password = process.env.HCMS_PASSWORD;
if (!user || !password) {
  console.error('Set HCMS_USER and HCMS_PASSWORD (and optionally HCMS_API, SEED=1).');
  process.exit(2);
}

let failures = 0;

// Runs one timed request and reports PASS/FAIL against the expected status
async function step(label, request, expectedStatus = 200) {
  const started = Date.now();
  const response = await request();
  const ok = response.status === expectedStatus;
  if (!ok) failures++;
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${label.padEnd(34)} HTTP ${response.status}  ${Date.now() - started} ms`);
  return response;
}

const login = await step('login', () => fetch(`${api}/auth/login`, {
  method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ username: user, password })
}));
if (login.status !== 200) process.exit(1);
const headers = { Authorization: `Bearer ${(await login.json()).accessToken}` };

if (process.env.SEED === '1') {
  const seed = await step('seed / top-up demo data', () => fetch(`${api}/challenge/seed`, { method: 'POST', headers }));
  if (seed.ok) console.log('      ', JSON.stringify(await seed.json()));
}

// List every page and summarise risk bands
let token = null, rows = [], pages = 0;
do {
  const query = token ? `pageToken=${encodeURIComponent(token)}` : 'count=20';
  const page = await step(`list page ${pages + 1}`, () => fetch(`${api}/challenge/patients?${query}`, { headers }));
  if (!page.ok) break;
  const body = await page.json();
  rows.push(...body.items);
  token = body.nextPageToken;
  pages++;
} while (token && pages < 20);

const unique = new Set(rows.map(row => row.patient.id)).size;
const bands = rows.reduce((acc, row) => { const band = row.risk?.band ?? 'NoVitals'; acc[band] = (acc[band] ?? 0) + 1; return acc; }, {});
const stale = rows.filter(row => row.risk?.isStale).length;
console.log(`      patients ${rows.length} (unique ${unique}) · bands ${JSON.stringify(bands)} · stale ${stale}`);
if (unique !== rows.length) { failures++; console.log('FAIL  duplicate rows across pages'); }

await step('search name=a', () => fetch(`${api}/challenge/patients?name=a`, { headers }));
await step('invalid page token → 400', () => fetch(`${api}/challenge/patients?pageToken=aHR0cHM6Ly9ldmlsLmNvbS94`, { headers }), 400);
await step('invalid create → 400', () => fetch(`${api}/challenge/patients`, {
  method: 'POST', headers: { ...headers, 'Content-Type': 'application/json' },
  body: JSON.stringify({ givenNames: [], family: '', gender: 'x', birthDate: '2999-01-01' })
}), user === 'readonly' ? 403 : 400);

const highest = [...rows].sort((a, b) => (b.risk?.total ?? -1) - (a.risk?.total ?? -1))[0];
if (highest) {
  await step('summary (one FHIR batch)', () => fetch(`${api}/challenge/patients/${highest.patient.id}/summary`, { headers }));
  await step('summary again (cached)', () => fetch(`${api}/challenge/patients/${highest.patient.id}/summary`, { headers }));
  await step('handoff text', () => fetch(`${api}/challenge/patients/${highest.patient.id}/handoff`, { headers }));
}

console.log(failures === 0 ? '\nAll checks passed.' : `\n${failures} check(s) failed.`);
process.exit(failures === 0 ? 0 : 1);
