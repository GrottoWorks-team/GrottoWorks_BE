// Opt-in HTTP end-to-end checks against a disposable local stack. No SQL fixtures or mocked HTTP.
import fs from 'node:fs';
import assert from 'node:assert/strict';
import path from 'node:path';

const base = process.env.E2E_BASE_URL;
if (!base || !['localhost', '127.0.0.1'].includes(new URL(base).hostname) || process.env.E2E_ALLOW_WRITE !== 'true') {
  throw new Error('Set E2E_BASE_URL to the disposable localhost Gateway and E2E_ALLOW_WRITE=true.');
}
const config = Object.fromEntries(fs.readFileSync(process.env.E2E_ENV_FILE, 'utf8').split(/\r?\n/).filter(line => line.includes('=')).map(line => [line.slice(0, line.indexOf('=')), line.slice(line.indexOf('=') + 1)]));
const output = process.env.E2E_REPORT ?? 'community-e2e-results.json';
const results = [];
const fixture = {};
const run = Date.now().toString(36);
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
class HttpError extends Error { constructor(method, url, status, body) { super(`${method} ${url}: ${status} ${body.code ?? body.title ?? ''} ${body.detail ?? ''}`); this.status = status; this.body = body; } }
async function http(token, method, url, body, version, accepted = [200, 201, 204]) {
  const response = await fetch(base + url, { method, headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}), ...(version !== undefined ? { 'If-Match': `"${version}"` } : {}) }, body: body === undefined ? undefined : JSON.stringify(body), signal: AbortSignal.timeout(15000) });
  const raw = await response.text();
  let parsed; try { parsed = raw ? JSON.parse(raw) : {}; } catch { parsed = { detail: raw.slice(0, 300) }; }
  if (!accepted.includes(response.status)) throw new HttpError(method, url, response.status, parsed);
  return { status: response.status, data: parsed.data ?? parsed, body: parsed };
}
async function check(name, action) {
  try { await action(); results.push({ name, status: 'pass' }); console.log(`PASS ${name}`); }
  catch (error) { results.push({ name, status: 'fail', error: error.message }); console.log(`FAIL ${name}: ${error.message}`); throw error; }
}
async function eventually(action, accept = value => Boolean(value)) {
  let last;
  for (let attempt = 0; attempt < 60; attempt++) {
    try { const value = await action(); if (accept(value)) return value; last = new Error('Projection has not reached the expected state'); }
    catch (error) { last = error; if (!(error instanceof HttpError) || ![404, 409, 503].includes(error.status)) throw error; }
    await delay(500);
  }
  throw last;
}
const get = async (token, url) => (await http(token, 'GET', url)).data;
const post = async (token, url, body, version) => (await http(token, 'POST', url, body, version)).data;
const put = async (token, url, body, version) => (await http(token, 'PUT', url, body, version)).data;
const deny = async (token, method, url, body, version) => http(token, method, url, body, version, [403, 404]);
let loginCalls = 0;
const login = async email => {
  if (loginCalls && loginCalls % 4 === 0) await delay(10500); // Respect the live Gateway auth limit.
  loginCalls++;
  return (await post(null, '/api/v1/auth/login', { email, password: email === 'admin@grottoworks.local' ? config.SEED_ADMIN_PASSWORD : config.E2E_ACCOUNT_PASSWORD ?? config.SEED_ADMIN_PASSWORD })).accessToken;
};
const item = (name = 'Safety inspection') => ({ name, mandatory: false });

try {
  console.log('Creating disposable E2E fixtures through public Gateway APIs');
  const admin = await login('admin@grottoworks.local');
  const parish = await post(admin, '/api/v1/parishes', { name: `E2E ${run}`, address: 'Disposable test data' });
  const otherParish = await post(admin, '/api/v1/parishes', { name: `E2E foreign ${run}` });
  fixture.parishId = parish.id;
  const communityA = await post(admin, `/api/v1/parishes/${parish.id}/communities`, { name: 'Community A' });
  const communityB = await post(admin, `/api/v1/parishes/${parish.id}/communities`, { name: 'Community B' });
  const foreignCommunity = await post(admin, `/api/v1/parishes/${otherParish.id}/communities`, { name: 'Foreign community' });
  Object.assign(fixture, { communityA: communityA.id, communityB: communityB.id });
  const accounts = {};
  for (const [name, role, communityId] of [['parish', 'PARISH', null], ['a', 'COMMUNITY', communityA.id], ['b', 'COMMUNITY', communityB.id], ['leaderA', 'LEADER', communityA.id], ['moA', 'MO', communityA.id], ['leaderB', 'LEADER', communityB.id], ['moB', 'MO', communityB.id], ['leaderP', 'LEADER', null], ['moP', 'MO', null]]) {
    const email = `${name.toLowerCase()}-${run}@example.invalid`;
    const user = await post(admin, '/api/v1/admin/users', { email, displayName: `E2E ${name}`, role, parishId: parish.id, communityId, password: config.E2E_ACCOUNT_PASSWORD ?? config.SEED_ADMIN_PASSWORD });
    accounts[name] = { ...user, email, token: await login(email) };
  }
  const seasonInput = { name: `E2E season ${run}`, seasonYear: 2026, startDate: '2026-12-01', endDate: '2027-01-15', estimatedBudget: 1000000 };
  let season = await post(accounts.parish.token, '/api/v1/seasons', seasonInput);
  const foreignSeason = await post(admin, '/api/v1/seasons', { ...seasonInput, parishId: otherParish.id });
  fixture.seasonId = season.id;
  async function area(token, name, seasonId = season.id, extra = {}) { return post(token, `/api/v1/seasons/${seasonId}/work-areas`, { name, startDate: '2026-12-02', deadline: '2027-01-01', ...extra }); }
  const areas = {
    stock: await area(accounts.a.token, 'Community A stock'),
    checklist: await area(accounts.a.token, 'Community A checklist'),
    b: await area(accounts.b.token, 'Community B area'),
    direct: await area(accounts.parish.token, 'Parish-owned area'),
    foreign: await area(admin, 'Foreign area', foreignSeason.id, { communityId: foreignCommunity.id }),
  };
  for (const [key, leader, mo] of [['stock', 'leaderA', 'moA'], ['checklist', 'leaderA', 'moA'], ['b', 'leaderB', 'moB'], ['direct', 'leaderP', 'moP']]) {
    const token = key === 'b' ? accounts.b.token : key === 'direct' ? accounts.parish.token : accounts.a.token;
    areas[key] = await put(token, `/api/v1/work-areas/${areas[key].id}/leader`, { userId: accounts[leader].id }, areas[key].version);
    areas[key] = await put(token, `/api/v1/work-areas/${areas[key].id}/material-officer`, { userId: accounts[mo].id }, areas[key].version);
  }
  fixture.areas = Object.fromEntries(Object.entries(areas).map(([key, value]) => [key, value.id]));
  const category = await post(accounts.moA.token, '/api/v1/material-categories', { code: `E2E_${run}`, name: 'E2E materials' });
  const material = await post(accounts.moA.token, '/api/v1/materials', { categoryId: category.id, code: `E2E_${run}`, name: 'E2E cable', unit: 'm' });
  fixture.materialId = material.id;
  await eventually(() => get(accounts.a.token, `/api/v1/work-areas/${areas.stock.id}/material-requirements`));
  await eventually(() => get(accounts.a.token, `/api/v1/seasons/${season.id}/readiness`), data => data.areas?.length === 2);
  const estimateBody = { materialId: material.id, requiredQuantity: 10, existingQuantity: 0, note: 'E2E estimate' };
  let estimate;
  await check('COMMUNITY creates own estimate in Planning', async () => {
    estimate = await post(accounts.a.token, `/api/v1/work-areas/${areas.stock.id}/material-requirements`, estimateBody);
    assert.equal(estimate.requiredQuantity, 10);
  });
  await check('COMMUNITY updates own estimate with optimistic version', async () => {
    estimate = (await http(accounts.a.token, 'PATCH', `/api/v1/material-requirements/${estimate.id}`, { requiredQuantity: 12 }, estimate.version)).data;
    assert.equal(estimate.requiredQuantity, 12);
  });
  await check('stale estimate update is rejected', async () => { await http(accounts.a.token, 'PATCH', `/api/v1/material-requirements/${estimate.id}`, { requiredQuantity: 99 }, 0, [412]); });
  for (const key of ['b', 'direct', 'foreign']) await check(`estimate cannot cross ${key} unit`, () => deny(accounts.a.token, 'POST', `/api/v1/work-areas/${areas[key].id}/material-requirements`, estimateBody));
  await check('another community cannot update the existing estimate by ID', () => deny(accounts.b.token, 'PATCH', `/api/v1/material-requirements/${estimate.id}`, { requiredQuantity: 99 }, estimate.version));
  let checklist, checklistB;
  await check('COMMUNITY creates and replaces own checklist criteria', async () => {
    checklist = await post(accounts.a.token, `/api/v1/work-areas/${areas.checklist.id}/readiness-checks`, { name: 'E2E checklist', items: [item()] });
    checklist = await put(accounts.a.token, `/api/v1/readiness-checks/${checklist.id}/items`, [item('Cable inspection'), item('Final check')], checklist.version);
    assert.equal(checklist.items.length, 2);
  });
  checklistB = await post(accounts.b.token, `/api/v1/work-areas/${areas.b.id}/readiness-checks`, { name: 'B checklist', items: [item()] });
  fixture.checklistId = checklist.id;
  await check('season readiness lists only the current community areas', async () => {
    const data = await get(accounts.a.token, `/api/v1/seasons/${season.id}/readiness`);
    assert.equal(data.areas.length, 2); assert(data.areas.every(row => [areas.stock.id, areas.checklist.id].includes(row.workAreaId)));
  });
  await check('COMMUNITY cannot read another community checklist', () => deny(accounts.a.token, 'GET', `/api/v1/readiness-checks/${checklistB.id}`));
  await check('COMMUNITY cannot edit another community checklist', () => deny(accounts.a.token, 'PUT', `/api/v1/readiness-checks/${checklistB.id}/items`, [item()], checklistB.version));
  await check('COMMUNITY cannot create parish or foreign checklist', async () => {
    await deny(accounts.a.token, 'POST', `/api/v1/work-areas/${areas.direct.id}/readiness-checks`, { name: 'Blocked', items: [item()] });
    await deny(accounts.a.token, 'POST', `/api/v1/work-areas/${areas.foreign.id}/readiness-checks`, { name: 'Blocked', items: [item()] });
  });
  await check('COMMUNITY cannot submit as Leader or attach Leader evidence', async () => {
    await deny(accounts.a.token, 'POST', `/api/v1/readiness-checks/${checklist.id}/submit`, { version: checklist.version }, checklist.version);
    await deny(accounts.a.token, 'POST', `/api/v1/readiness-checks/${checklist.id}/items/${checklist.items[0].id}/evidence`, []);
  });
  await check('community stock receipt does not change other warehouses', async () => {
    await post(accounts.a.token, '/api/v1/community-inventory/receipts', { seasonId: season.id, materialId: material.id, quantity: 50 });
    const a = await get(accounts.a.token, `/api/v1/community-inventory?seasonId=${season.id}`);
    const b = await get(accounts.b.token, `/api/v1/community-inventory?seasonId=${season.id}`);
    assert.equal(a.find(row => row.materialId === material.id).confirmedAvailable, 50);
    assert.equal(b.find(row => row.materialId === material.id)?.confirmedAvailable ?? 0, 0);
  });
  await check('PARISH activates the shared season', async () => { season = await post(accounts.parish.token, `/api/v1/seasons/${season.id}/activate`, {}, season.version); assert.equal(season.status, 'ACTIVE'); });
  await delay(10000); // The real outbox dispatches every 2s; allow broker delivery/retry before asserting the frozen projection.
  await check('estimate edits freeze after activation', () => http(accounts.a.token, 'PATCH', `/api/v1/material-requirements/${estimate.id}`, { requiredQuantity: 99 }, estimate.version, [403, 409]));
  let request = await post(accounts.moA.token, '/api/v1/purchase-requests', { workAreaId: areas.stock.id, reason: 'E2E supplemental material', items: [{ materialId: material.id, requestedQuantity: 8, estimatedCost: 1000 }] });
  await check('unapproved request is absent from supplement candidates', async () => { assert.equal((await get(accounts.a.token, `/api/v1/community-distributions/supplement-candidates?workAreaId=${areas.stock.id}`)).length, 0); });
  request = await post(accounts.moA.token, `/api/v1/purchase-requests/${request.id}/submit`, {}, request.version);
  request = await post(accounts.parish.token, `/api/v1/purchase-requests/${request.id}/approve`, {}, request.version);
  await check('approved request is available without financial fields', async () => {
    const candidates = await get(accounts.a.token, `/api/v1/community-distributions/supplement-candidates?workAreaId=${areas.stock.id}`);
    const candidate = candidates.find(row => row.id === request.id);
    assert(candidate); assert.equal(candidate.items[0].remainingQuantity, 8);
    const serialized = JSON.stringify(candidate); assert(!/estimatedCost|estimatedTotal|unitPrice|totalCost/.test(serialized));
  });
  await check('supplement candidates reject another community and parish-owned areas', async () => {
    await deny(accounts.b.token, 'GET', `/api/v1/community-distributions/supplement-candidates?workAreaId=${areas.stock.id}`);
    await deny(accounts.a.token, 'GET', `/api/v1/community-distributions/supplement-candidates?workAreaId=${areas.direct.id}`);
  });
  await check('COMMUNITY still cannot read or approve general purchase requests', async () => {
    await deny(accounts.a.token, 'GET', `/api/v1/purchase-requests?workAreaId=${areas.stock.id}`);
    await deny(accounts.a.token, 'POST', `/api/v1/purchase-requests/${request.id}/approve`, {}, request.version);
  });
  let distribution;
  await check('COMMUNITY issues supplement from own warehouse', async () => {
    distribution = await post(accounts.a.token, '/api/v1/community-distributions', { seasonId: season.id, targetWorkAreaId: areas.stock.id, kind: 'SUPPLEMENT', purchaseRequestId: request.id, items: [{ materialId: material.id, quantity: 3 }] });
    assert.equal(distribution.status, 'IN_TRANSIT');
  });
  await check('candidate remaining quantity subtracts issued supplements', async () => {
    const candidates = await get(accounts.a.token, `/api/v1/community-distributions/supplement-candidates?workAreaId=${areas.stock.id}`);
    assert.equal(candidates.find(row => row.id === request.id).items[0].remainingQuantity, 5);
  });
  await check('supplement cannot exceed the remaining approved quantity', () => http(accounts.a.token, 'POST', '/api/v1/community-distributions', { seasonId: season.id, targetWorkAreaId: areas.stock.id, kind: 'SUPPLEMENT', purchaseRequestId: request.id, items: [{ materialId: material.id, quantity: 6 }] }, undefined, [409, 422]));
  await check('MO from another community cannot receive the supplement', () => deny(accounts.moB.token, 'POST', `/api/v1/community-distributions/${distribution.id}/confirm-receipt`, { items: [{ itemId: distribution.items[0].id, usableQuantity: 3, unusableQuantity: 0 }] }, distribution.version));
  await check('assigned MO confirms receiving the supplement', async () => {
    distribution = await post(accounts.moA.token, `/api/v1/community-distributions/${distribution.id}/confirm-receipt`, { items: [{ itemId: distribution.items[0].id, usableQuantity: 3, unusableQuantity: 0 }] }, distribution.version);
    assert.equal(distribution.status, 'RECEIVED');
  });
  await check('warehouse stock and work area material remain consistent', async () => {
    const stock = await get(accounts.a.token, `/api/v1/community-inventory?seasonId=${season.id}`);
    assert.equal(stock.find(row => row.materialId === material.id).confirmedAvailable, 47);
  });
  await check('Leader submits own checklist while COMMUNITY inspects', async () => {
    checklist = await post(accounts.leaderA.token, `/api/v1/readiness-checks/${checklist.id}/submit`, {}, checklist.version);
    assert.equal(checklist.status, 'IN_REVIEW');
    for (const row of checklist.items) {
      const updated = await put(accounts.a.token, `/api/v1/readiness-checks/${checklist.id}/items/${row.id}`, { result: 'PASSED', evidenceFileIds: [] }, checklist.version);
      checklist.version = updated.checkVersion;
    }
  });
  areas.checklist = await get(accounts.a.token, `/api/v1/work-areas/${areas.checklist.id}`);
  if (['PLANNED', 'IN_PROGRESS'].includes(areas.checklist.status)) {
    await post(accounts.a.token, `/api/v1/work-areas/${areas.checklist.id}/confirm-no-work`, {}, areas.checklist.version);
  }
  await check('COMMUNITY confirms own readiness through RabbitMQ projections', async () => {
    checklist = await eventually(() => post(accounts.a.token, `/api/v1/readiness-checks/${checklist.id}/confirm`, {}, checklist.version));
    assert.equal(checklist.status, 'READY');
    await eventually(() => get(accounts.a.token, `/api/v1/work-areas/${areas.checklist.id}`), area => area.status === 'READY');
  });
  await check('COMMUNITY reopens own readiness with required reason', async () => {
    checklist = await post(accounts.a.token, `/api/v1/readiness-checks/${checklist.id}/reopen`, { reason: 'E2E reinspection' }, checklist.version);
    assert.equal(checklist.status, 'REOPENED');
  });
  await check('wrong community cannot inspect or confirm own checklist', async () => {
    await deny(accounts.b.token, 'PUT', `/api/v1/readiness-checks/${checklist.id}/items/${checklist.items[0].id}`, { result: 'PASSED' }, checklist.version);
    await deny(accounts.b.token, 'POST', `/api/v1/readiness-checks/${checklist.id}/confirm`, {}, checklist.version);
  });
  fixture.accounts = Object.fromEntries(Object.entries(accounts).map(([name, value]) => [name, { email: value.email, id: value.id }]));
  console.log(`Completed ${results.length} live Gateway checks.`);
} catch (error) {
  if (!results.some(row => row.status === 'fail')) results.push({ name: 'fixture setup or workflow prerequisite', status: 'fail', error: error.message });
  console.error(error.message);
  process.exitCode = 1;
} finally {
  fs.mkdirSync(path.dirname(output), { recursive: true });
  fs.writeFileSync(output, JSON.stringify({ baseUrl: base, generatedAt: new Date().toISOString(), run, fixture, passed: results.filter(row => row.status === 'pass').length, failed: results.filter(row => row.status === 'fail').length, results }, null, 2));
}
