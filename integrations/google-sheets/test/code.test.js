// Tests for Code.gs with a small in-memory mock of the Apps Script services.
// Run: node --test integrations/google-sheets/test/code.test.js
'use strict';
const test = require('node:test');
const assert = require('node:assert');
const { makeBook, load, sampleTab, isDate, BLUE } = require('./mock');

test('refuses a wrong token', () => {
  const call = load(makeBook());
  assert.deepStrictEqual(call({ action: 'info' }, 'nope'), { ok: false, error: 'unauthorized' });
});

test('info reports tabs, header and default project', () => {
  const book = makeBook();
  sampleTab(book, 'Nov26');
  sampleTab(book, 'Dez26');
  const res = load(book)({ action: 'info' });
  assert.strictEqual(res.ok, true);
  assert.deepStrictEqual(res.tabs.map(t => t.name), ['Nov26', 'Dez26']);
  assert.ok(res.tabs.every(t => t.headerOk));
  assert.strictEqual(res.tabs[1].defaultProject, 'Projeto X');
});

test('list parses types, inherited dates and durations, skips markers/templates/totals, keeps ids stable', () => {
  const book = makeBook();
  const s = sampleTab(book);
  const call = load(book);
  const a = call({ action: 'list', tabs: ['Dez26'] });
  assert.deepStrictEqual(a.rows.map(r => [r.rowIndex, r.date, r.project, r.text, r.type, r.durationMinutes]), [
    [3, '2026-12-01', 'Projeto X', 'daily', 'normal', null],
    [4, '2026-12-01', 'Projeto X', 'Revisar PR', 'normal', null],
    [5, '2026-12-02', 'Projeto Y', 'Deploy', 'extra', 90],
    [6, '2026-12-02', 'Projeto Y', 'Plantão', 'extra_noturno', 120],
  ]);
  const b = call({ action: 'list', tabs: ['Dez26'] });
  assert.deepStrictEqual(b.rows.map(r => r.id), a.rows.map(r => r.id));
  assert.strictEqual(s.rows[1][0].v, 'Até aqui já passei');
});

test('lighter red (#EA9999) also counts as extra', () => {
  const book = makeBook();
  const s = sampleTab(book);
  s.rows[4].forEach(c => { c.bg = '#ea9999'; });
  const rows = load(book)({ action: 'list', tabs: ['Dez26'] }).rows;
  assert.strictEqual(rows.find(r => r.text === 'Deploy').type, 'extra');
});

test('apply creates rows in the first template row with the right date convention and colours', () => {
  const book = makeBook();
  const s = sampleTab(book);
  const call = load(book);
  const res = call({ action: 'apply', ops: [
    { op: 'upsert', ref: '1', tab: 'Dez26', date: '2026-12-02', project: '', text: 'Nota do mesmo dia', type: 'normal', durationMinutes: null },
    { op: 'upsert', ref: '2', tab: 'Dez26', date: '2026-12-03', project: 'Projeto Z', text: 'Hora extra', type: 'extra', durationMinutes: 45 },
    { op: 'upsert', ref: '3', tab: 'Dez26', date: '2026-12-03', project: '', text: 'Madrugada', type: 'extra_noturno', durationMinutes: 150 },
  ] });
  assert.ok(res.ok);
  assert.deepStrictEqual(res.results.map(r => [r.ref, r.rowIndex, r.ok]), [['1', 7, true], ['2', 8, true], ['3', 9, true]]);
  // normal note on the same day as the row above: A stays empty, project stays the template one
  assert.strictEqual(s.rows[6][0].v, '');
  assert.strictEqual(s.rows[6][2].v, 'Projeto X');
  assert.strictEqual(s.rows[6][3].v, 'Nota do mesmo dia');
  assert.deepStrictEqual(s.rows[6].map(c => c.bg), BLUE);
  // extra: own date, red, duration
  assert.ok(isDate(s.rows[7][0].v));
  assert.strictEqual(s.rows[7][2].v, 'Projeto Z');
  assert.strictEqual(s.rows[7][0].bg, '#e06666');
  assert.strictEqual(Math.round(s.rows[7][5].v * 1440), 45);
  assert.strictEqual(s.rows[8][4].v, 'noturno');
  // read back
  const list = call({ action: 'list', tabs: ['Dez26'] }).rows;
  const madrugada = list.find(r => r.text === 'Madrugada');
  assert.deepStrictEqual([madrugada.date, madrugada.type, madrugada.durationMinutes, madrugada.id], ['2026-12-03', 'extra_noturno', 150, res.results[2].id]);
  assert.strictEqual(list.find(r => r.text === 'Nota do mesmo dia').date, '2026-12-02');
  // totals row untouched
  assert.strictEqual(s.rows[9][4].v, 'noturnas');
});

test('apply inserts a row above the totals when no template row is left', () => {
  const book = makeBook();
  const s = sampleTab(book);
  const call = load(book);
  const ops = [1, 2, 3, 4].map(i => ({ op: 'upsert', ref: String(i), tab: 'Dez26', date: '2026-12-05', project: '', text: 'n' + i, type: 'extra', durationMinutes: 10 }));
  const res = call({ action: 'apply', ops });
  assert.ok(res.results.every(r => r.ok));
  assert.strictEqual(res.results[3].rowIndex, 10);
  assert.strictEqual(s.rows[9][3].v, 'n4');
  assert.strictEqual(s.rows[10][4].v, 'noturnas'); // totals pushed down, not overwritten
  assert.strictEqual(s.rows[9][0].bg, '#e06666');
});

test('apply updates by id (also when rows moved) and repaints on type change', () => {
  const book = makeBook();
  const s = sampleTab(book);
  const call = load(book);
  const rows = call({ action: 'list', tabs: ['Dez26'] }).rows;
  const revisar = rows.find(r => r.text === 'Revisar PR');
  s.insertRowAfter(2); // the user inserted a row above: metadata moves with the row
  const res = call({ action: 'apply', ops: [{ op: 'upsert', ref: '9', id: revisar.id, date: '2026-12-01', project: 'Projeto X', text: 'Revisar PR (editado)', type: 'extra', durationMinutes: 30 }] });
  assert.strictEqual(res.results[0].rowIndex, 5);
  assert.strictEqual(s.rows[4][3].v, 'Revisar PR (editado)');
  assert.strictEqual(s.rows[4][0].bg, '#e06666');
  assert.ok(isDate(s.rows[4][0].v)); // extras carry their date
});

test('apply delete keeps the date for the following same-day row and never touches markers', () => {
  const book = makeBook();
  const s = sampleTab(book);
  const call = load(book);
  const daily = call({ action: 'list', tabs: ['Dez26'] }).rows.find(r => r.text === 'daily');
  const res = call({ action: 'apply', ops: [{ op: 'delete', ref: '1', id: daily.id }] });
  assert.ok(res.results[0].ok);
  assert.strictEqual(s.rows[2][3].v, 'Revisar PR');
  assert.ok(isDate(s.rows[2][0].v));
  assert.strictEqual(s.rows[1][0].v, 'Até aqui já passei');
  const list = call({ action: 'list', tabs: ['Dez26'] }).rows;
  assert.strictEqual(list.find(r => r.text === 'Revisar PR').date, '2026-12-01');
});

test('unknown tab reports an error per op', () => {
  const book = makeBook();
  sampleTab(book);
  const res = load(book)({ action: 'apply', ops: [{ op: 'upsert', ref: '1', tab: 'Jan27', date: '2027-01-02', text: 'x', type: 'normal' }] });
  assert.strictEqual(res.results[0].ok, false);
});

test('a busy lock answers "busy" right away instead of waiting', () => {
  const book = makeBook();
  sampleTab(book);
  const res = load(book, 'secret', { locked: true })({ action: 'list', tabs: ['Dez26'] });
  assert.deepStrictEqual(res, { ok: false, error: 'busy' });
});

test('list out of time tags one row per call, says "more", and converges without changing ids', () => {
  const book = makeBook();
  sampleTab(book);
  const slow = load(book, 'secret', { budgetMs: -1 });
  const first = slow({ action: 'list', tabs: ['Dez26'] });
  assert.strictEqual(first.rows.length, 1);
  assert.strictEqual(first.more, true);
  let last = first;
  for (let i = 0; i < 5 && last.more; i++) last = slow({ action: 'list', tabs: ['Dez26'] });
  assert.strictEqual(last.more, false);
  assert.strictEqual(last.rows.length, 4);
  assert.strictEqual(last.rows[0].id, first.rows[0].id);
});

test('apply out of time returns results only for the ops it did and says "more"', () => {
  const book = makeBook();
  sampleTab(book);
  const ops = [1, 2, 3].map(n => ({ op: 'upsert', ref: String(n), tab: 'Dez26', date: '2026-12-03', text: 't' + n, type: 'normal' }));
  const res = load(book, 'secret', { budgetMs: -1 })({ action: 'apply', ops });
  assert.strictEqual(res.results.length, 1);
  assert.strictEqual(res.results[0].ref, '1');
  assert.strictEqual(res.more, true);
  const all = load(book)({ action: 'apply', ops: ops.slice(1) });
  assert.strictEqual(all.more, false);
  assert.strictEqual(all.results.length, 2);
});
test('list also answers the tab names and the target tab details; info can be light', () => {
  const book = makeBook();
  sampleTab(book, 'Nov26');
  sampleTab(book, 'Dez26');
  const call = load(book);
  const res = call({ action: 'list', tabs: ['Dez26'], target: 'Dez26' });
  assert.deepStrictEqual(res.tabs, [{ name: 'Nov26', index: 0 }, { name: 'Dez26', index: 1 }]);
  assert.deepStrictEqual(res.target, { name: 'Dez26', index: 1, headerOk: true, defaultProject: 'Projeto X' });
  assert.deepStrictEqual(call({ action: 'info', light: true }).tabs, [{ name: 'Nov26', index: 0 }, { name: 'Dez26', index: 1 }]);
});

test('stays cheap: each tab is read once per call and an edit is a single write', () => {
  const book = makeBook();
  sampleTab(book);
  const call = load(book);
  const rows = call({ action: 'list', tabs: ['Dez26'] }).rows; // tags the rows
  book.calls = 0;
  call({ action: 'list', tabs: ['Dez26'], target: 'Dez26' });
  assert.ok(book.calls <= 7, `list used ${book.calls} calls`);
  book.calls = 0;
  call({ action: 'apply', ops: rows.slice(0, 3).map((r, i) => ({ op: 'upsert', ref: String(i), id: r.id, tab: 'Dez26', date: r.date, text: r.text + '!', type: r.type, durationMinutes: r.durationMinutes })) });
  // one read of the tab (4) + ids (1) + formulas (1), then one write per edited row
  assert.ok(book.calls <= 9, `3 edits used ${book.calls} calls`);
});