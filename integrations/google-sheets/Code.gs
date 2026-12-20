/**
 * Claude Monitoring ↔ Google Sheets (Apps Script Web App).
 *
 * Paste this file into the spreadsheet's Apps Script editor (Extensões › Apps Script), then
 * Implantar › Nova implantação › App da Web › Executar como: eu · Quem pode acessar: Qualquer pessoa.
 * The app talks to it with POST JSON {token, action, ...}; requests without the right token are refused.
 * The Web App URL + this token give write access to the sheet: keep both private.
 * Optional, for a fast first import: Serviços (+) › Google Sheets API › Adicionar, then deploy a new version
 * (Implantar › Gerenciar implantações › Editar › Nova versão). Rows are then tagged in batches instead of one by one.
 *
 * Sheet layout (one tab per month, e.g. "Dez26"):
 *   row 1  header  A Data | B Colaborador | C Projeto | D Nome da task | E Link da task | F Tempo gasto
 *   rows   data:   blue fills = normal note, red fills = extra, green fills = weekend extra (100%);
 *          "noturno" in E (red or green) = night extra.
 *          A = date (normal rows of the same day may leave A empty: they inherit the date above),
 *          C = project, D = note, F = duration ([h]:mm). Column B is never touched.
 *   Marker rows (merged, or text in A that is not a date) and totals rows are ignored and never modified.
 *   Row identity is kept in developer metadata ("cm_id") so it follows the row when rows move.
 */

var TOKEN = '__CM_TOKEN__';
var ID_KEY = 'cm_id';
var COLS = 6; // A..F
var NORMAL_FILLS = ['#ecf6ff', '#e3ecfc', null, '#d8e6fe', '#ecf6ff', '#d8e6fe']; // null = keep (C)
var EXTRA_FILLS = ['#e06666', '#e06666', null, '#e06666', '#e06666', '#e06666'];
var WEEKEND_FILLS = ['#93c47d', '#93c47d', null, '#93c47d', '#93c47d', '#93c47d'];
var NIGHT = 'noturno';

function doPost(e) {
  var req;
  try {
    req = JSON.parse(e.postData.contents);
  } catch (err) {
    return json_({ ok: false, error: 'invalid json' });
  }
  if (!req || req.token !== TOKEN) return json_({ ok: false, error: 'unauthorized' });
  try {
    CACHE_ = {};
    if (req.action === 'info') return json_(info_(req.light === true));
    if (req.action === 'list') return json_(withLock_(function () { return list_(req.tabs || [], req.target || null); }));
    if (req.action === 'apply') return json_(withLock_(function () { return apply_(req.ops || []); }));
    return json_({ ok: false, error: 'unknown action' });
  } catch (err) {
    return json_({ ok: false, error: String(err && err.message || err) });
  }
}

function doGet() {
  return json_({ ok: false, error: 'use POST' });
}

function json_(obj) {
  return ContentService.createTextOutput(JSON.stringify(obj)).setMimeType(ContentService.MimeType.JSON);
}

// Each call works for at most this long and answers "more: true" with what is left for the next call. Tagging rows
// with ids is slow (~0.5 s per row), so a whole month tagged in one call outlived the app's 60 s timeout while
// still holding the lock, and every retry failed with a lock timeout.
var BUDGET_MS = typeof CM_BUDGET_MS !== 'undefined' ? CM_BUDGET_MS : 30000;
var STARTED_ = Date.now();

function overBudget_() {
  return Date.now() - STARTED_ > BUDGET_MS;
}

function withLock_(fn) {
  STARTED_ = Date.now();
  var lock = LockService.getScriptLock();
  // another call still working: answer "busy" quickly instead of hanging until the app gives up
  if (!lock.tryLock(5000)) throw new Error('busy');
  try {
    var result = fn();
    SpreadsheetApp.flush();
    return result;
  } finally {
    lock.releaseLock();
  }
}

// ---------- helpers ----------

function isDate_(v) {
  return Object.prototype.toString.call(v) === '[object Date]' && !isNaN(v.getTime());
}

function isReddish_(hex) {
  if (!hex || hex.charAt(0) !== '#' || hex.length < 7) return false;
  var r = parseInt(hex.substr(1, 2), 16), g = parseInt(hex.substr(3, 2), 16), b = parseInt(hex.substr(5, 2), 16);
  return r >= 180 && r - g >= 40 && r - b >= 40;
}

function isGreenish_(hex) {
  if (!hex || hex.charAt(0) !== '#' || hex.length < 7) return false;
  var r = parseInt(hex.substr(1, 2), 16), g = parseInt(hex.substr(3, 2), 16), b = parseInt(hex.substr(5, 2), 16);
  return g >= 150 && g - r >= 30 && g - b >= 30;
}

/** Fill colour of a row type: 'normal' (blue), 'red' (extra) or 'green' (weekend extra). */
function colorOf_(type) {
  if (type === 'extra_fds' || type === 'extra_noturno_fds') return 'green';
  return type === 'normal' ? 'normal' : 'red';
}

function str_(v) {
  return v === null || v === undefined ? '' : String(v);
}

function isTotals_(row) {
  // e.g. E "noturnas" / "normal" with a sum in F and no task text
  return str_(row[3]).trim() === '' && /^(noturnas?|normal|normais|total|extras?)$/i.test(str_(row[4]).trim());
}

/** Minutes from the displayed duration ("2:30", "02:30:00"); avoids time-zone issues of 1899-based Date values. */
function minutesOf_(display) {
  var t = str_(display).trim().match(/^(\d+):(\d{1,2})(?::\d{1,2})?$/);
  if (!t) return null;
  var m = parseInt(t[1], 10) * 60 + parseInt(t[2], 10);
  return m > 0 ? m : null;
}

function iso_(d, tz) {
  return Utilities.formatDate(d, tz, 'yyyy-MM-dd');
}

function dateOf_(iso) {
  var p = iso.split('-');
  return new Date(parseInt(p[0], 10), parseInt(p[1], 10) - 1, parseInt(p[2], 10));
}

function mergedRows_(sheet, lastRow) {
  var rows = {};
  if (lastRow < 1) return rows;
  sheet.getRange(1, 1, lastRow, COLS).getMergedRanges().forEach(function (m) {
    for (var r = m.getRow(); r < m.getRow() + m.getNumRows(); r++) rows[r] = true;
  });
  return rows;
}

/** Row classification: 'header' | 'marker' | 'totals' | 'empty' | 'data'. */
function kindOf_(rowIndex, row, merged) {
  if (rowIndex === 1) return 'header';
  if (merged[rowIndex]) return 'marker';
  var a = row[0];
  if (a !== '' && a !== null && !isDate_(a)) return 'marker';
  if (isTotals_(row)) return 'totals';
  if (str_(row[3]).trim() === '') return 'empty';
  return 'data';
}

function typeOf_(row, bgs) {
  var a = str_(bgs[0]).toLowerCase(), d = str_(bgs[3]).toLowerCase();
  var night = str_(row[4]).trim().toLowerCase() === NIGHT;
  if (isGreenish_(a) || isGreenish_(d)) return night ? 'extra_noturno_fds' : 'extra_fds';
  if (isReddish_(a) || isReddish_(d)) return night ? 'extra_noturno' : 'extra';
  return 'normal';
}

// ---------- per-call cache ----------
// Every SpreadsheetApp read or write is a round trip to Google (0.1–0.5 s each). Each tab is read once per call and
// kept here; writes update this copy, and inserting or deleting a row drops it so the next use reads it again.

var CACHE_ = {};

function blankRow_() { return ['', '', '', '', '', '']; }

function snap_(sheet) {
  var key = sheet.getName();
  if (CACHE_[key]) return CACHE_[key];
  var last = sheet.getLastRow();
  var s = { sheet: sheet, last: last, values: [], bgs: [], merged: {}, formulas: null, ids: null, range: null };
  if (last >= 1) {
    s.range = sheet.getRange(1, 1, last, COLS);
    s.values = s.range.getValues();
    s.bgs = s.range.getBackgrounds();
    s.merged = mergedRows_(sheet, last);
  }
  CACHE_[key] = s;
  return s;
}

function forget_(sheet) {
  delete CACHE_[sheet.getName()];
}

function rowOf_(s, rowIndex) {
  return rowIndex <= s.last ? s.values[rowIndex - 1] : blankRow_();
}

function bgsOf_(s, rowIndex) {
  return rowIndex <= s.last ? s.bgs[rowIndex - 1] : ['#ffffff', '#ffffff', '#ffffff', '#ffffff', '#ffffff', '#ffffff'];
}

/** Makes rows up to rowIndex part of the cached copy (a row written just past the end). */
function grow_(s, rowIndex) {
  while (s.last < rowIndex) {
    s.values.push(blankRow_());
    s.bgs.push(bgsOf_(s, s.last + 1).slice());
    s.last++;
  }
}

/** Formulas of the tab (read only when a write would rewrite an unchanged cell, so formulas are never lost). */
function formulas_(s) {
  if (!s.formulas) s.formulas = s.last >= 1 ? s.range.getFormulas() : [];
  return s.formulas;
}

/** Row ids of the tab: one metadata read per tab and call. */
function ids_(s) {
  if (!s.ids) {
    s.ids = { byRow: {}, byId: {} };
    s.sheet.createDeveloperMetadataFinder().withKey(ID_KEY).find().forEach(function (md) {
      var loc = md.getLocation();
      if (loc.getLocationType() === SpreadsheetApp.DeveloperMetadataLocationType.ROW) {
        var r = loc.getRow().getRow();
        s.ids.byRow[r] = md.getValue();
        s.ids.byId[md.getValue()] = r;
      }
    });
  }
  return s.ids;
}

function setId_(s, rowIndex, id) {
  s.sheet.getRange(rowIndex + ':' + rowIndex).addDeveloperMetadata(ID_KEY, id, SpreadsheetApp.DeveloperMetadataVisibility.DOCUMENT);
  if (s.ids) {
    s.ids.byRow[rowIndex] = id;
    s.ids.byId[id] = rowIndex;
  }
}

// ---------- fast tagging (optional Advanced Service "Google Sheets API") ----------
// addDeveloperMetadata costs one round trip per row (~0.5 s). With the Advanced Service enabled in the Apps Script
// project the global "Sheets" exists and all untagged rows of a tab are tagged with one batchUpdate per chunk.

var BATCH_SIZE = 500;

function fastTagging_() {
  return typeof Sheets !== 'undefined' && !!Sheets && !!Sheets.Spreadsheets && typeof Sheets.Spreadsheets.batchUpdate === 'function';
}

/**
 * Tags rows of a tab with ids through the Sheets API. pending: [{ rowIndex, id }]. Returns how many (from the start
 * of the list) were tagged; the rest must go through setId_ (API unavailable or a chunk failed).
 */
function setIdsBatch_(s, pending) {
  if (!pending.length || !fastTagging_()) return 0;
  var done = 0;
  try {
    var ssId = SpreadsheetApp.getActiveSpreadsheet().getId();
    var sheetId = s.sheet.getSheetId();
    for (var i = 0; i < pending.length; i += BATCH_SIZE) {
      var chunk = pending.slice(i, i + BATCH_SIZE);
      var requests = chunk.map(function (p) {
        return {
          createDeveloperMetadata: {
            developerMetadata: {
              metadataKey: ID_KEY,
              metadataValue: p.id,
              // whole row p.rowIndex (zero-based, end exclusive), like getRange('r:r').addDeveloperMetadata
              location: { dimensionRange: { sheetId: sheetId, dimension: 'ROWS', startIndex: p.rowIndex - 1, endIndex: p.rowIndex } },
              visibility: 'DOCUMENT'
            }
          }
        };
      });
      Sheets.Spreadsheets.batchUpdate({ requests: requests }, ssId);
      done += chunk.length;
    }
  } catch (err) {
    // fall back to one call per row for what is left
  }
  if (s.ids) {
    for (var k = 0; k < done; k++) {
      s.ids.byRow[pending[k].rowIndex] = pending[k].id;
      s.ids.byId[pending[k].id] = pending[k].rowIndex;
    }
  }
  return done;
}

/** Row with this id anywhere in the spreadsheet (used when it is not in the expected tab). */
function findRowById_(id) {
  var found = SpreadsheetApp.getActiveSpreadsheet().createDeveloperMetadataFinder().withKey(ID_KEY).withValue(id).find();
  for (var i = 0; i < found.length; i++) {
    var loc = found[i].getLocation();
    if (loc.getLocationType() !== SpreadsheetApp.DeveloperMetadataLocationType.ROW) continue;
    // for a ROW location getSheet() is null (it is only set for SHEET locations): the sheet comes from the row range
    var range = loc.getRow();
    var sheet = range ? range.getSheet() : null;
    if (sheet) return { sheet: sheet, row: range.getRow() };
  }
  return null;
}

/** Finds a row by id: first in the tab where the app last saw it (cached ids), then in the whole spreadsheet. */
function findRow_(id, tabName) {
  var sheet = tabName ? SpreadsheetApp.getActiveSpreadsheet().getSheetByName(tabName) : null;
  if (sheet) {
    var r = ids_(snap_(sheet)).byId[id];
    if (r) return { sheet: sheet, row: r };
  }
  return findRowById_(id);
}

function headerOkOf_(values) {
  if (values.length < 1) return false;
  var h = values[0];
  return str_(h[0]).trim().toLowerCase() === 'data' && /projeto/i.test(str_(h[2])) && /tempo/i.test(str_(h[5]));
}

function defaultProject_(values, merged) {
  var countEmpty = {}, countData = {};
  for (var i = 1; i < values.length; i++) {
    var k = kindOf_(i + 1, values[i], merged);
    var p = str_(values[i][2]).trim();
    if (!p) continue;
    if (k === 'empty') countEmpty[p] = (countEmpty[p] || 0) + 1;
    else if (k === 'data') countData[p] = (countData[p] || 0) + 1;
  }
  var pick = function (c) {
    var best = '', n = 0;
    Object.keys(c).forEach(function (key) { if (c[key] > n) { best = key; n = c[key]; } });
    return best;
  };
  return pick(countEmpty) || pick(countData);
}

function tabInfo_(sheet, index) {
  var s = snap_(sheet);
  return { name: sheet.getName(), index: index, headerOk: headerOkOf_(s.values), defaultProject: defaultProject_(s.values, s.merged) };
}

// ---------- actions ----------

/** Tabs of the spreadsheet. light: names only (cheap; the sync gets the details of its target tab from "list"). */
function info_(light) {
  var ss = SpreadsheetApp.getActiveSpreadsheet();
  var tabs = ss.getSheets().map(function (sh, i) {
    return light ? { name: sh.getName(), index: i } : tabInfo_(sh, i);
  });
  return { ok: true, title: ss.getName(), tabs: tabs, fastTagging: fastTagging_() };
}

/**
 * Data rows of the given tabs. Also answers the tab names (so the app can notice a new month tab without a separate
 * "info" call) and the header check + default project of the target tab.
 */
function list_(tabNames, targetName) {
  var ss = SpreadsheetApp.getActiveSpreadsheet();
  var tz = ss.getSpreadsheetTimeZone();
  var sheets = ss.getSheets();
  var rows = [];
  var more = false;
  var tagged = 0;
  var dropped = {}; // indexes in rows of rows left untagged for the next call
  var fast = fastTagging_();
  tabNames.forEach(function (name) {
    var sheet = ss.getSheetByName(name);
    if (!sheet) return;
    var s = snap_(sheet);
    if (s.last < 2) return;
    var shown = s.range.getDisplayValues();
    var ids = ids_(s);
    var currentDate = null;
    var pending = []; // untagged rows for the fast path: { rowIndex, id, item }
    for (var i = 1; i < s.values.length; i++) {
      var rowIndex = i + 1;
      var row = s.values[i];
      var kind = kindOf_(rowIndex, row, s.merged);
      if (kind === 'marker') { currentDate = null; continue; }
      if (kind !== 'data' && kind !== 'empty') continue;
      if (isDate_(row[0])) currentDate = row[0];
      if (kind !== 'data' || !currentDate) continue;
      var id = ids.byRow[rowIndex];
      var isPending = false;
      if (!id && fast) {
        id = Utilities.getUuid();
        isPending = true;
      } else if (!id) {
        // out of time: leave the row for the next call (always tag at least one, so it progresses)
        if (tagged > 0 && overBudget_()) {
          more = true;
          continue;
        }
        id = Utilities.getUuid();
        setId_(s, rowIndex, id);
        tagged++;
      }
      if (isPending) pending.push({ rowIndex: rowIndex, id: id, item: rows.length });
      rows.push({
        id: id,
        tab: name,
        rowIndex: rowIndex,
        date: iso_(currentDate, tz),
        project: str_(row[2]).trim(),
        text: str_(row[3]),
        type: typeOf_(row, s.bgs[i]),
        durationMinutes: minutesOf_(shown[i][5])
      });
    }
    // fast path: all new ids of the tab in one batch; whatever it could not tag goes row by row (within the budget)
    var done = setIdsBatch_(s, pending);
    if (done > 0) tagged += done;
    pending.slice(done).forEach(function (p) {
      if (tagged > 0 && overBudget_()) {
        more = true;
        dropped[p.item] = true;
        return;
      }
      setId_(s, p.rowIndex, p.id);
      tagged++;
    });
  });
  if (Object.keys(dropped).length) rows = rows.filter(function (r, i) { return !dropped[i]; });
  var result = { ok: true, rows: rows, more: more, tabs: sheets.map(function (sh, i) { return { name: sh.getName(), index: i }; }) };
  if (targetName) {
    var target = ss.getSheetByName(targetName);
    if (target) result.target = tabInfo_(target, sheets.map(function (sh) { return sh.getName(); }).indexOf(targetName));
  }
  return result;
}

/** Date that a row at rowIndex would inherit (nearest dated row above, stopping at markers). */
function inheritedDate_(s, rowIndex, tz) {
  for (var r = Math.min(rowIndex - 1, s.last); r >= 2; r--) {
    var values = s.values[r - 1];
    if (kindOf_(r, values, s.merged) === 'marker') return null;
    if (isDate_(values[0])) return iso_(values[0], tz);
  }
  return null;
}

/** Row to write a new note into: first empty template row after the last data row (or a new row). */
function newRow_(s) {
  var values = s.values;
  var lastData = 1, lastDataRow = null;
  for (var i = 1; i < values.length; i++) {
    var k = kindOf_(i + 1, values[i], s.merged);
    if (k === 'data' || k === 'marker') lastData = i + 1;
    if (k === 'data') lastDataRow = i + 1;
  }
  for (var j = lastData; j < values.length; j++) {
    var r = j + 1;
    var kind = kindOf_(r, values[j], s.merged);
    if (kind === 'totals') break;
    if (kind === 'empty' && str_(values[j][0]) === '') return { row: r, template: true };
  }
  var sheet = s.sheet;
  sheet.insertRowAfter(lastData);
  var target = lastData + 1;
  // copy the formatting (fills, number formats, the project dropdown) of the last data row (never a merged marker)
  var fills = ['#ffffff', '#ffffff', '#ffffff', '#ffffff', '#ffffff', '#ffffff'];
  if (lastDataRow) {
    sheet.getRange(lastDataRow, 1, 1, COLS).copyTo(sheet.getRange(target, 1, 1, COLS), { formatOnly: true });
    fills = s.bgs[lastDataRow - 1].slice();
  }
  // keep the cached copy in step with the sheet instead of reading the whole tab again
  s.values.splice(target - 1, 0, blankRow_());
  s.bgs.splice(target - 1, 0, fills);
  if (s.formulas) s.formulas.splice(target - 1, 0, blankRow_());
  s.last++;
  var merged = {};
  Object.keys(s.merged).forEach(function (r) { r = parseInt(r, 10); merged[r >= target ? r + 1 : r] = true; });
  s.merged = merged;
  if (s.ids) {
    var byRow = {}, byId = {};
    Object.keys(s.ids.byRow).forEach(function (r) {
      var id = s.ids.byRow[r];
      r = parseInt(r, 10);
      var moved = r >= target ? r + 1 : r;
      byRow[moved] = id;
      byId[id] = moved;
    });
    s.ids = { byRow: byRow, byId: byId };
  }
  s.formatted = s.formatted || {};
  s.formatted[target] = !!lastDataRow; // number formats came with the copy
  return { row: target, template: false };
}

function rowOfType_(s, type, exceptRow) {
  for (var i = s.values.length - 1; i >= 1; i--) {
    if (i + 1 === exceptRow || kindOf_(i + 1, s.values[i], s.merged) !== 'data') continue;
    var t = typeOf_(s.values[i], s.bgs[i]);
    if (colorOf_(type) === colorOf_(t)) return i + 1;
  }
  return null;
}

function paint_(s, rowIndex, type) {
  var source = rowOfType_(s, type, rowIndex);
  var current = bgsOf_(s, rowIndex).slice();
  if (source) {
    // copy fills of A, B, D, E, F from a row of the same type (keeps manual shades and the C dropdown as they are)
    var bg = s.bgs[source - 1];
    current[0] = bg[0]; current[1] = bg[1]; current[3] = bg[3]; current[4] = bg[4]; current[5] = bg[5];
  } else {
    var fills = { normal: NORMAL_FILLS, red: EXTRA_FILLS, green: WEEKEND_FILLS }[colorOf_(type)];
    for (var c = 0; c < COLS; c++) if (fills[c]) current[c] = fills[c];
  }
  s.sheet.getRange(rowIndex, 1, 1, COLS).setBackgrounds([current]);
  grow_(s, rowIndex);
  s.bgs[rowIndex - 1] = current;
}

function sameValue_(a, b) {
  if (typeof a === 'number' && typeof b === 'number') return Math.abs(a - b) < 1e-9;
  if (isDate_(a) && isDate_(b)) return a.getTime() === b.getTime();
  return str_(a) === str_(b);
}

/** Number format of column F per row (read once per tab, only when a duration goes into a row). */
function durationFormatOk_(s, rowIndex) {
  if (s.formatted && s.formatted[rowIndex] !== undefined) return s.formatted[rowIndex];
  if (!s.fFormats) s.fFormats = s.last >= 1 ? s.sheet.getRange(1, 6, s.last, 1).getNumberFormats() : [];
  var f = rowIndex <= s.fFormats.length ? str_(s.fFormats[rowIndex - 1][0]) : '';
  return /h/i.test(f) && /m/i.test(f);
}

/** Writes a note into a row with a single write over the cells that change (B is never changed). */
function write_(sheet, rowIndex, op, isNew, tz) {
  var s = snap_(sheet);
  var row = rowOf_(s, rowIndex).slice();
  var bgs = bgsOf_(s, rowIndex);
  var oldType = isNew ? null : typeOf_(row, bgs);
  var type = op.type || 'normal';
  var next = row.slice();

  // A: extras always carry their date; normal rows follow the "first row of the day" convention
  var inherited = inheritedDate_(s, rowIndex, tz);
  var hasOwnDate = isDate_(row[0]);
  if (type !== 'normal' || (isNew ? inherited !== op.date : (hasOwnDate || inherited !== op.date))) {
    if (!(hasOwnDate && iso_(row[0], tz) === op.date)) next[0] = dateOf_(op.date);
  }
  // C: project (keep the pre-filled template value when the app has none)
  if (op.project) next[2] = op.project;
  // D: text
  next[3] = op.text || '';
  // E: only the "noturno" marker is managed; other text is preserved
  var e = str_(row[4]).trim().toLowerCase();
  if (type === 'extra_noturno' || type === 'extra_noturno_fds') next[4] = NIGHT;
  else if (e === NIGHT) next[4] = '';
  // F: duration
  if (op.durationMinutes) next[5] = op.durationMinutes / 1440;
  else if (!isNew || str_(row[5]) !== '') next[5] = '';

  var first = -1, lastCol = -1;
  for (var c = 0; c < COLS; c++) {
    if (c === 1) continue;
    if (!sameValue_(row[c], next[c])) {
      if (first < 0) first = c;
      lastCol = c;
    }
  }
  if (first >= 0) {
    var out = next.slice();
    for (var k = first; k <= lastCol; k++) {
      // an unchanged cell inside the span (always B when A changes) is rewritten: keep its formula if it has one
      if (sameValue_(row[k], next[k]) && rowIndex <= s.last) {
        var fx = formulas_(s)[rowIndex - 1];
        if (fx && fx[k]) out[k] = fx[k];
      }
    }
    sheet.getRange(rowIndex, first + 1, 1, lastCol - first + 1).setValues([out.slice(first, lastCol + 1)]);
    if (op.durationMinutes && lastCol === 5 && !durationFormatOk_(s, rowIndex)) {
      sheet.getRange(rowIndex, 6).setNumberFormat('[h]:mm');
      s.formatted = s.formatted || {};
      s.formatted[rowIndex] = true;
    }
  }
  grow_(s, rowIndex);
  s.values[rowIndex - 1] = next;
  // repaint only when the row does not already have the colour of its type (template rows are already blue)
  var shownType = typeOf_(next, bgsOf_(s, rowIndex));
  var needsPaint = colorOf_(isNew ? shownType : oldType) !== colorOf_(type);
  if (needsPaint) paint_(s, rowIndex, type);
}

function apply_(ops) {
  var ss = SpreadsheetApp.getActiveSpreadsheet();
  var tz = ss.getSpreadsheetTimeZone();
  var results = [];
  var more = false;
  // deletes last, so row positions used by upserts are not disturbed (ids are looked up again anyway)
  var ordered = ops.filter(function (o) { return o.op !== 'delete'; }).concat(ops.filter(function (o) { return o.op === 'delete'; }));
  ordered.forEach(function (op) {
    // out of time: ops without a result are sent again by the app on the next call
    if (results.length > 0 && overBudget_()) {
      more = true;
      return;
    }
    try {
      if (op.op === 'delete') {
        var at = findRow_(op.id, op.tab);
        if (at && at.sheet) deleteRow_(at.sheet, at.row, tz);
        results.push({ ref: op.ref, id: op.id, ok: true });
        return;
      }
      var target = op.id ? findRow_(op.id, op.tab) : null;
      if (target && target.sheet) {
        write_(target.sheet, target.row, op, false, tz);
        results.push({ ref: op.ref, id: op.id, tab: target.sheet.getName(), rowIndex: target.row, ok: true });
        return;
      }
      var sheet = ss.getSheetByName(op.tab);
      if (!sheet) throw new Error('aba não encontrada: ' + op.tab);
      var place = newRow_(snap_(sheet));
      var id = Utilities.getUuid();
      write_(sheet, place.row, op, true, tz);
      setId_(snap_(sheet), place.row, id);
      results.push({ ref: op.ref, id: id, tab: sheet.getName(), rowIndex: place.row, ok: true });
    } catch (err) {
      results.push({ ref: op.ref, id: op.id || null, ok: false, error: String(err && err.message || err) });
    }
  });
  return { ok: true, results: results, more: more };
}

/** Deletes a data row; if it carried the date for following same-day rows, moves the date down first. */
function deleteRow_(sheet, rowIndex, tz) {
  var s = snap_(sheet);
  var row = rowOf_(s, rowIndex);
  if (isDate_(row[0]) && rowIndex < s.last) {
    var next = rowOf_(s, rowIndex + 1);
    if (kindOf_(rowIndex + 1, next, s.merged) === 'data' && str_(next[0]) === '') {
      sheet.getRange(rowIndex + 1, 1).setValue(row[0]);
    }
  }
  sheet.deleteRow(rowIndex);
  forget_(sheet); // rows moved
}
