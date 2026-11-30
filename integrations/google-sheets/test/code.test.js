// Tests for Code.gs with a small in-memory mock of the Apps Script services.
// Run: node --test integrations/google-sheets/test
'use strict';
const test = require('node:test');
const assert = require('node:assert');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const SOURCE = fs.readFileSync(path.join(__dirname, '..', 'Code.gs'), 'utf8').replace('__CM_TOKEN__', 'secret');
const COLS = 6;
const isDate = v => Object.prototype.toString.call(v) === '[object Date]'; // works across vm realms
const BLUE = ['#ecf6ff', '#e3ecfc', '#ffffff', '#d8e6fe', '#ecf6ff', '#d8e6fe'];
const RED = ['#e06666', '#e06666', '#ffffff', '#e06666', '#e06666', '#e06666'];
const WHITE = ['#ffffff', '#ffffff', '#ffffff', '#ffffff', '#ffffff', '#ffffff'];

function cell(v = '', bg = '#ffffff', fmt = '') { return { v, bg, fmt }; }

class Sheet {
  constructor(book, name) { this.book = book; this.name = name; this.rows = []; this.merges = []; this.meta = []; }
  getName() { return this.name; }
  ensure(r) { while (this.rows.length < r) this.rows.push(Array.from({ length: COLS }, () => cell())); }
  getLastRow() {
    for (let r = this.rows.length; r >= 1; r--) if (this.rows[r - 1].some(c => c.v !== '' && c.v !== null)) return r;
    return 0;
  }
  getRange(a, c, nr, nc) {
    if (typeof a === 'string') {
      const m = a.match(/^(\d+):(\d+)$/);
      return new Range(this, +m[1], 1, +m[2] - +m[1] + 1, COLS, true);
    }
    return new Range(this, a, c, nr || 1, nc || 1, false);
  }
  insertRowAfter(r) {
    this.ensure(r);
    this.rows.splice(r, 0, Array.from({ length: COLS }, () => cell()));
    this.meta.forEach(m => { if (m.row > r) m.row++; });
    this.merges.forEach(m => { if (m.row > r) m.row++; });
  }
  deleteRow(r) {
    this.rows.splice(r - 1, 1);
    this.meta = this.meta.filter(m => m.row !== r);
    this.meta.forEach(m => { if (m.row > r) m.row--; });
    this.merges = this.merges.filter(m => m.row !== r);
    this.merges.forEach(m => { if (m.row > r) m.row--; });
  }
  createDeveloperMetadataFinder() { return new Finder(this.meta.map(m => ({ m, sheet: this }))); }
}

class Range {
  constructor(sheet, r, c, nr, nc, wholeRow) { Object.assign(this, { sheet, r, c, nr, nc, wholeRow }); sheet.ensure(r + nr - 1); }
  cells() { const out = []; for (let i = 0; i < this.nr; i++) out.push(this.sheet.rows[this.r - 1 + i].slice(this.c - 1, this.c - 1 + this.nc)); return out; }
  getRow() { return this.r; }
  getNumRows() { return this.nr; }
  getValues() { return this.cells().map(row => row.map(x => x.v)); }
  getBackgrounds() { return this.cells().map(row => row.map(x => x.bg)); }
  getDisplayValues() {
    return this.cells().map(row => row.map(x => {
      if (isDate(x.v)) return `${String(x.v.getDate()).padStart(2, '0')}/${String(x.v.getMonth() + 1).padStart(2, '0')}`;
      if (typeof x.v === 'number' && x.fmt === '[h]:mm') {
        const m = Math.round(x.v * 1440);
        return `${Math.floor(m / 60)}:${String(m % 60).padStart(2, '0')}`;
      }
      return x.v === null ? '' : String(x.v);
    }));
  }
  setValue(v) { this.sheet.rows[this.r - 1][this.c - 1].v = v; return this; }
  setNumberFormat(f) { this.sheet.rows[this.r - 1][this.c - 1].fmt = f; return this; }
  setBackgrounds(b) { b.forEach((row, i) => row.forEach((bg, j) => { this.sheet.rows[this.r - 1 + i][this.c - 1 + j].bg = bg; })); return this; }
  getMergedRanges() {
    return this.sheet.merges.filter(m => m.row >= this.r && m.row < this.r + this.nr)
      .map(m => ({ getRow: () => m.row, getNumRows: () => 1 }));
  }
  copyTo(target, opts) {
    assert.ok(opts && opts.formatOnly);
    const src = this.cells();
    src.forEach((row, i) => row.forEach((x, j) => {
      const t = target.sheet.rows[target.r - 1 + i][target.c - 1 + j];
      t.bg = x.bg; t.fmt = x.fmt;
    }));
  }
  addDeveloperMetadata(key, value) {
    assert.ok(this.wholeRow, 'metadata must be added to a whole-row range');
    this.sheet.meta.push({ key, value, row: this.r });
  }
}

class Finder {
  constructor(items) { this.items = items; }
  withKey(k) { return new Finder(this.items.filter(x => x.m.key === k)); }
  withValue(v) { return new Finder(this.items.filter(x => x.m.value === v)); }
  find() {
    return this.items.map(({ m, sheet }) => ({
      getValue: () => m.value,
      getLocation: () => ({ getLocationType: () => 'ROW', getRow: () => ({ getRow: () => m.row }), getSheet: () => sheet }),
    }));
  }
}

function makeBook() {
  const book = { sheets: [] };
  book.add = name => { const s = new Sheet(book, name); book.sheets.push(s); return s; };
  return book;
}

function load(book) {
  let uuid = 0;
  const ctx = {
    SpreadsheetApp: {
      getActiveSpreadsheet: () => ({
        getSheets: () => book.sheets,
        getSheetByName: n => book.sheets.find(s => s.name === n) || null,
        getName: () => 'Horas',
        getSpreadsheetTimeZone: () => 'UTC',
        createDeveloperMetadataFinder: () => new Finder(book.sheets.flatMap(s => s.meta.map(m => ({ m, sheet: s })))),
      }),
      flush: () => {},
      DeveloperMetadataLocationType: { ROW: 'ROW' },
      DeveloperMetadataVisibility: { DOCUMENT: 'DOCUMENT' },
    },
    Utilities: {
      formatDate: d => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`,
      getUuid: () => `id-${++uuid}`,
    },
    LockService: { getScriptLock: () => ({ waitLock() {}, releaseLock() {} }) },
    ContentService: { createTextOutput: s => ({ s, setMimeType() { return this; } }), MimeType: { JSON: 'json' } },
  };
  vm.createContext(ctx);
  vm.runInContext(SOURCE, ctx);
  return (req, token = 'secret') => JSON.parse(ctx.doPost({ postData: { contents: JSON.stringify({ token, ...req }) } }).s);
}

function row(sheet, r, values, fills, fmtF) {
  sheet.ensure(r);
  values.forEach((v, j) => { sheet.rows[r - 1][j] = cell(v, fills[j], j === 5 ? (fmtF || '[h]:mm') : ''); });
}

/** Tab with: header, merged marker, a normal day (dated + inherited), an extra, a night extra, 3 template rows, totals. */
function sampleTab(book, name = 'Dez26') {
  const s = book.add(name);
  row(s, 1, ['Data', 'Colaborador', 'Projeto', 'Nome da task (copiar do GitHub, se houver)', 'Link da task (se houver)', 'Tempo gasto'], Array(6).fill('#000000'));
  row(s, 2, ['Até aqui já passei', '', '', '', '', ''], WHITE);
  s.merges.push({ row: 2 });
  row(s, 3, [new Date(2026, 11, 1), '', 'Projeto X', 'daily', '', ''], BLUE);
  row(s, 4, ['', '', 'Projeto X', 'Revisar PR', '', ''], BLUE);
  row(s, 5, [new Date(2026, 11, 2), '', 'Projeto Y', 'Deploy', '', 90 / 1440], RED);
  row(s, 6, [new Date(2026, 11, 2), '', 'Projeto Y', 'Plantão', 'noturno', 120 / 1440], RED);
  for (let r = 7; r <= 9; r++) row(s, r, ['', '', 'Projeto X', '', '', ''], BLUE);
  row(s, 10, ['', '', '', '', 'noturnas', 120 / 1440], WHITE);
  return s;
}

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
