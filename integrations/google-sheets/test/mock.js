// In-memory mock of the Apps Script services used by Code.gs (SpreadsheetApp, Utilities, LockService,
// ContentService) + a sample month tab. Shared by the unit tests and the local HTTP server.
'use strict';
const assert = require('node:assert');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const SOURCE_TEMPLATE = fs.readFileSync(path.join(__dirname, '..', 'Code.gs'), 'utf8');
const COLS = 6;
const isDate = v => Object.prototype.toString.call(v) === '[object Date]'; // works across vm realms
const BLUE = ['#ecf6ff', '#e3ecfc', '#ffffff', '#d8e6fe', '#ecf6ff', '#d8e6fe'];
const RED = ['#e06666', '#e06666', '#ffffff', '#e06666', '#e06666', '#e06666'];
const WHITE = ['#ffffff', '#ffffff', '#ffffff', '#ffffff', '#ffffff', '#ffffff'];

function cell(v = '', bg = '#ffffff', fmt = '') { return { v, bg, fmt }; }

class Sheet {
  constructor(book, name) { this.book = book; this.name = name; this.rows = []; this.merges = []; this.meta = []; this.id = 1000 + book.sheets.length; }
  getName() { return this.name; }
  getSheetId() { return this.id; }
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
  getSheet() { return this.sheet; }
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
  setValues(vs) { vs.forEach((row, i) => row.forEach((v, j) => { this.sheet.rows[this.r - 1 + i][this.c - 1 + j].v = v; })); return this; }
  getFormulas() { return this.cells().map(row => row.map(x => x.formula || '')); }
  getNumberFormats() { return this.cells().map(row => row.map(x => x.fmt)); }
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

// Every call below is a round trip to Google's servers in real Apps Script: count them (book.calls) so tests can
// keep the script cheap.
const SHEET_CALLS = ['getLastRow', 'insertRowAfter', 'deleteRow', 'createDeveloperMetadataFinder'];
const RANGE_CALLS = ['getValues', 'getBackgrounds', 'getDisplayValues', 'getFormulas', 'getNumberFormats', 'setValue', 'setValues',
  'setNumberFormat', 'setNumberFormats', 'setBackgrounds', 'getMergedRanges', 'copyTo', 'addDeveloperMetadata'];
function countCalls(cls, names, bookOf) {
  for (const n of names) {
    const f = cls.prototype[n];
    if (!f) continue;
    cls.prototype[n] = function (...a) { const b = bookOf(this); b.calls = (b.calls || 0) + 1; return f.apply(this, a); };
  }
}

class Finder {
  constructor(items) { this.items = items; }
  withKey(k) { return new Finder(this.items.filter(x => x.m.key === k)); }
  withValue(v) { return new Finder(this.items.filter(x => x.m.value === v)); }
  // Like Apps Script: for a ROW location getSheet() is null (only SHEET locations have it); the sheet is reached through
  // getRow(), a whole-row Range. m.noSheet simulates a location whose range has no sheet.
  find() {
    return this.items.map(({ m, sheet }) => ({
      getValue: () => m.value,
      getLocation: () => ({
        getLocationType: () => 'ROW',
        getRow: () => ({ getRow: () => m.row, getNumRows: () => 1, getSheet: () => (m.noSheet ? null : sheet) }),
        getSheet: () => null,
      }),
    }));
  }
}

countCalls(Sheet, SHEET_CALLS, s => s.book);
countCalls(Range, RANGE_CALLS, r => r.sheet.book);

const SPREADSHEET_ID = 'sheet-file-1';

/**
 * Advanced Service "Google Sheets API" (global Sheets), only createDeveloperMetadata requests of batchUpdate. Checks the
 * request shape of the Sheets API v4 strictly (bad shapes are recorded in book.batchErrors and throw).
 * opts: true | { fail: true } (always throws) | { failAfter: n } (n calls succeed, then it throws).
 */
function sheetsApi(book, opts) {
  opts = opts === true ? {} : opts;
  book.batchCalls = 0;
  book.batchErrors = [];
  const check = (ok, msg) => { if (!ok) { book.batchErrors.push(msg); throw new Error(msg); } };
  return {
    Spreadsheets: {
      batchUpdate(resource, spreadsheetId) {
        book.calls = (book.calls || 0) + 1;
        if (opts.fail || (opts.failAfter !== undefined && book.batchCalls >= opts.failAfter)) throw new Error('API call failed');
        book.batchCalls++;
        check(spreadsheetId === SPREADSHEET_ID, `bad spreadsheetId ${spreadsheetId}`);
        check(resource && Array.isArray(resource.requests) && resource.requests.length > 0, 'requests missing');
        check(resource.requests.length <= 500, 'too many requests in one batch');
        const adds = resource.requests.map(req => {
          check(Object.keys(req).join() === 'createDeveloperMetadata', `unexpected request ${Object.keys(req)}`);
          const md = req.createDeveloperMetadata.developerMetadata;
          check(md && typeof md.metadataKey === 'string' && typeof md.metadataValue === 'string', 'key/value missing');
          check(md.visibility === 'DOCUMENT', 'visibility must be DOCUMENT');
          check(md.metadataId === undefined && md.location && md.location.locationType === undefined, 'read-only field set');
          check(Object.keys(md.location).join() === 'dimensionRange', 'location must be a dimensionRange only');
          const d = md.location.dimensionRange;
          const sheet = book.sheets.find(s => s.id === d.sheetId);
          check(sheet, `unknown sheetId ${d.sheetId}`);
          check(d.dimension === 'ROWS' && Number.isInteger(d.startIndex) && d.endIndex === d.startIndex + 1 && d.startIndex >= 0, 'must be a single row');
          return { sheet, m: { key: md.metadataKey, value: md.metadataValue, row: d.startIndex + 1 } };
        });
        adds.forEach(({ sheet, m }) => sheet.meta.push(m)); // all or nothing, like the real batchUpdate
        return { spreadsheetId, replies: adds.map(() => ({ createDeveloperMetadata: {} })) };
      },
    },
  };
}

function makeBook() {
  const book = { sheets: [] };
  book.add = name => { const s = new Sheet(book, name); book.sheets.push(s); return s; };
  return book;
}

function load(book, token = 'secret', opts = {}) {
  const SOURCE = SOURCE_TEMPLATE.replace('__CM_TOKEN__', token);
  let uuid = 0;
  const ctx = {
    SpreadsheetApp: {
      getActiveSpreadsheet: () => ({
        getSheets: () => book.sheets,
        getSheetByName: n => book.sheets.find(s => s.name === n) || null,
        getName: () => 'Horas',
        getId: () => SPREADSHEET_ID,
        getSpreadsheetTimeZone: () => 'UTC',
        createDeveloperMetadataFinder: () => { book.calls = (book.calls || 0) + 1; return new Finder(book.sheets.flatMap(s => s.meta.map(m => ({ m, sheet: s })))); },
      }),
      flush: () => {},
      DeveloperMetadataLocationType: { ROW: 'ROW' },
      DeveloperMetadataVisibility: { DOCUMENT: 'DOCUMENT' },
    },
    Utilities: {
      formatDate: d => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`,
      getUuid: () => `id-${++uuid}`,
    },
    LockService: { getScriptLock: () => ({ waitLock() {}, tryLock: () => !opts.locked, releaseLock() {} }) },
    ContentService: { createTextOutput: s => ({ s, setMimeType() { return this; } }), MimeType: { JSON: 'json' } },
  };
  if (opts.budgetMs !== undefined) ctx.CM_BUDGET_MS = opts.budgetMs;
  if (opts.sheetsApi) ctx.Sheets = sheetsApi(book, opts.sheetsApi);
  vm.createContext(ctx);
  vm.runInContext(SOURCE, ctx);
  return (req, tok = token) => JSON.parse(ctx.doPost({ postData: { contents: JSON.stringify({ token: tok, ...req }) } }).s);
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

/** Tab with a header and n untagged normal data rows (a month imported for the first time). */
function bigTab(book, n, name = 'Dez26') {
  const s = book.add(name);
  row(s, 1, ['Data', 'Colaborador', 'Projeto', 'Nome da task', 'Link da task', 'Tempo gasto'], Array(6).fill('#000000'));
  for (let i = 0; i < n; i++) row(s, i + 2, [new Date(2026, 11, 1 + (i % 28)), '', 'Projeto X', 'nota ' + i, '', 30 / 1440], BLUE);
  return s;
}

module.exports = { makeBook, load, sampleTab, bigTab, isDate, BLUE, RED, WHITE, COLS };
