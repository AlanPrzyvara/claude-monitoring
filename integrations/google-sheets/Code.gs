/**
 * Claude Monitoring ↔ Google Sheets (Apps Script Web App).
 *
 * Paste this file into the spreadsheet's Apps Script editor (Extensões › Apps Script), then
 * Implantar › Nova implantação › App da Web › Executar como: eu · Quem pode acessar: Qualquer pessoa.
 * The app talks to it with POST JSON {token, action, ...}; requests without the right token are refused.
 * The Web App URL + this token give write access to the sheet: keep both private.
 *
 * Sheet layout (one tab per month, e.g. "Dez26"):
 *   row 1  header  A Data | B Colaborador | C Projeto | D Nome da task | E Link da task | F Tempo gasto
 *   rows   data:   blue fills = normal note, red fills = extra, red + "noturno" in E = night extra.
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
    if (req.action === 'info') return json_(info_());
    if (req.action === 'list') return json_(withLock_(function () { return list_(req.tabs || []); }));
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

function headerOk_(sheet) {
  if (sheet.getLastRow() < 1) return false;
  var h = sheet.getRange(1, 1, 1, COLS).getValues()[0];
  return str_(h[0]).trim().toLowerCase() === 'data' && /projeto/i.test(str_(h[2])) && /tempo/i.test(str_(h[5]));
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
  var red = isReddish_(str_(bgs[0]).toLowerCase()) || isReddish_(str_(bgs[3]).toLowerCase());
  if (!red) return 'normal';
  return str_(row[4]).trim().toLowerCase() === NIGHT ? 'extra_noturno' : 'extra';
}

function idsByRow_(sheet) {
  var map = {};
  sheet.createDeveloperMetadataFinder().withKey(ID_KEY).find().forEach(function (md) {
    var loc = md.getLocation();
    if (loc.getLocationType() === SpreadsheetApp.DeveloperMetadataLocationType.ROW) {
      map[loc.getRow().getRow()] = md.getValue();
    }
  });
  return map;
}

function setId_(sheet, rowIndex, id) {
  sheet.getRange(rowIndex + ':' + rowIndex).addDeveloperMetadata(ID_KEY, id, SpreadsheetApp.DeveloperMetadataVisibility.DOCUMENT);
}

function findRowById_(id) {
  var found = SpreadsheetApp.getActiveSpreadsheet().createDeveloperMetadataFinder().withKey(ID_KEY).withValue(id).find();
  for (var i = 0; i < found.length; i++) {
    var loc = found[i].getLocation();
    if (loc.getLocationType() === SpreadsheetApp.DeveloperMetadataLocationType.ROW) {
      return { sheet: loc.getSheet(), row: loc.getRow().getRow() };
    }
  }
  return null;
}

function defaultProject_(sheet) {
  var last = sheet.getLastRow();
  if (last < 2) return '';
  var values = sheet.getRange(1, 1, last, COLS).getValues();
  var merged = mergedRows_(sheet, last);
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

// ---------- actions ----------

function info_() {
  var ss = SpreadsheetApp.getActiveSpreadsheet();
  var tabs = ss.getSheets().map(function (sh, i) {
    return { name: sh.getName(), index: i, headerOk: headerOk_(sh), defaultProject: defaultProject_(sh) };
  });
  return { ok: true, title: ss.getName(), tabs: tabs };
}

function list_(tabNames) {
  var ss = SpreadsheetApp.getActiveSpreadsheet();
  var tz = ss.getSpreadsheetTimeZone();
  var rows = [];
  var more = false;
  var tagged = 0;
  tabNames.forEach(function (name) {
    var sheet = ss.getSheetByName(name);
    if (!sheet) return;
    var last = sheet.getLastRow();
    if (last < 2) return;
    var range = sheet.getRange(1, 1, last, COLS);
    var values = range.getValues();
    var shown = range.getDisplayValues();
    var bgs = range.getBackgrounds();
    var merged = mergedRows_(sheet, last);
    var ids = idsByRow_(sheet);
    var currentDate = null;
    for (var i = 1; i < values.length; i++) {
      var rowIndex = i + 1;
      var row = values[i];
      var kind = kindOf_(rowIndex, row, merged);
      if (kind === 'marker') { currentDate = null; continue; }
      if (kind !== 'data' && kind !== 'empty') continue;
      if (isDate_(row[0])) currentDate = row[0];
      if (kind !== 'data' || !currentDate) continue;
      var id = ids[rowIndex];
      if (!id) {
        // out of time: leave the row for the next call (always tag at least one, so it progresses)
        if (tagged > 0 && overBudget_()) {
          more = true;
          continue;
        }
        id = Utilities.getUuid();
        setId_(sheet, rowIndex, id);
        tagged++;
      }
      rows.push({
        id: id,
        tab: name,
        rowIndex: rowIndex,
        date: iso_(currentDate, tz),
        project: str_(row[2]).trim(),
        text: str_(row[3]),
        type: typeOf_(row, bgs[i]),
        durationMinutes: minutesOf_(shown[i][5])
      });
    }
  });
  return { ok: true, rows: rows, more: more };
}

/** Date that a row at rowIndex would inherit (nearest dated row above, stopping at markers). */
function inheritedDate_(sheet, rowIndex, tz) {
  if (rowIndex <= 2) return null;
  var values = sheet.getRange(2, 1, rowIndex - 2, COLS).getValues();
  var merged = mergedRows_(sheet, rowIndex - 1);
  for (var i = values.length - 1; i >= 0; i--) {
    var r = i + 2;
    var kind = kindOf_(r, values[i], merged);
    if (kind === 'marker') return null;
    if (isDate_(values[i][0])) return iso_(values[i][0], tz);
  }
  return null;
}

/** Row to write a new note into: first empty template row after the last data row (or a new row). */
function newRow_(sheet) {
  var last = sheet.getLastRow();
  var values = last >= 1 ? sheet.getRange(1, 1, last, COLS).getValues() : [];
  var merged = mergedRows_(sheet, last);
  var lastData = 1, lastDataRow = null;
  for (var i = 1; i < values.length; i++) {
    var k = kindOf_(i + 1, values[i], merged);
    if (k === 'data' || k === 'marker') lastData = i + 1;
    if (k === 'data') lastDataRow = i + 1;
  }
  for (var j = lastData; j < values.length; j++) {
    var r = j + 1;
    var kind = kindOf_(r, values[j], merged);
    if (kind === 'totals') break;
    if (kind === 'empty' && str_(values[j][0]) === '') return { row: r, template: true };
  }
  sheet.insertRowAfter(lastData);
  var target = lastData + 1;
  // copy the formatting (fills, number formats, the project dropdown) of the last data row (never a merged marker)
  if (lastDataRow) {
    sheet.getRange(lastDataRow, 1, 1, COLS).copyTo(sheet.getRange(target, 1, 1, COLS), { formatOnly: true });
  }
  return { row: target, template: false };
}

function rowOfType_(sheet, type, exceptRow) {
  var last = sheet.getLastRow();
  if (last < 3) return null;
  var range = sheet.getRange(1, 1, last, COLS);
  var values = range.getValues();
  var bgs = range.getBackgrounds();
  var merged = mergedRows_(sheet, last);
  for (var i = values.length - 1; i >= 1; i--) {
    if (i + 1 === exceptRow || kindOf_(i + 1, values[i], merged) !== 'data') continue;
    var t = typeOf_(values[i], bgs[i]);
    if ((type === 'normal') === (t === 'normal')) return i + 1;
  }
  return null;
}

function paint_(sheet, rowIndex, type) {
  var source = rowOfType_(sheet, type, rowIndex);
  var range = sheet.getRange(rowIndex, 1, 1, COLS);
  if (source) {
    // copy fills of A, B, D, E, F from a row of the same type (keeps manual shades and the C dropdown as they are)
    var bg = sheet.getRange(source, 1, 1, COLS).getBackgrounds()[0];
    var current = range.getBackgrounds()[0];
    current[0] = bg[0]; current[1] = bg[1]; current[3] = bg[3]; current[4] = bg[4]; current[5] = bg[5];
    range.setBackgrounds([current]);
    return;
  }
  var fills = type === 'normal' ? NORMAL_FILLS : EXTRA_FILLS;
  var cur = range.getBackgrounds()[0];
  for (var c = 0; c < COLS; c++) if (fills[c]) cur[c] = fills[c];
  range.setBackgrounds([cur]);
}

function write_(sheet, rowIndex, op, isNew, tz) {
  var range = sheet.getRange(rowIndex, 1, 1, COLS);
  var row = range.getValues()[0];
  var bgs = range.getBackgrounds()[0];
  var oldType = isNew ? null : typeOf_(row, bgs);
  var type = op.type || 'normal';

  // A: extras always carry their date; normal rows follow the "first row of the day" convention
  var inherited = inheritedDate_(sheet, rowIndex, tz);
  var hasOwnDate = isDate_(row[0]);
  if (type !== 'normal' || (isNew ? inherited !== op.date : (hasOwnDate || inherited !== op.date))) {
    sheet.getRange(rowIndex, 1).setValue(dateOf_(op.date));
  }
  // C: project (keep the pre-filled template value when the app has none)
  if (op.project) sheet.getRange(rowIndex, 3).setValue(op.project);
  // D: text
  sheet.getRange(rowIndex, 4).setValue(op.text || '');
  // E: only the "noturno" marker is managed; other text is preserved
  var e = str_(row[4]).trim().toLowerCase();
  if (type === 'extra_noturno') sheet.getRange(rowIndex, 5).setValue(NIGHT);
  else if (e === NIGHT) sheet.getRange(rowIndex, 5).setValue('');
  // F: duration
  var f = sheet.getRange(rowIndex, 6);
  if (op.durationMinutes) {
    f.setValue(op.durationMinutes / 1440);
    f.setNumberFormat('[h]:mm');
  } else if (!isNew || str_(row[5]) !== '') {
    f.setValue('');
  }
  if (isNew || (oldType === 'normal') !== (type === 'normal')) paint_(sheet, rowIndex, type);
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
        var at = findRowById_(op.id);
        if (at) deleteRow_(at.sheet, at.row, tz);
        results.push({ ref: op.ref, id: op.id, ok: true });
        return;
      }
      var target = op.id ? findRowById_(op.id) : null;
      if (target) {
        write_(target.sheet, target.row, op, false, tz);
        results.push({ ref: op.ref, id: op.id, tab: target.sheet.getName(), rowIndex: target.row, ok: true });
        return;
      }
      var sheet = ss.getSheetByName(op.tab);
      if (!sheet) throw new Error('aba não encontrada: ' + op.tab);
      var place = newRow_(sheet);
      var id = Utilities.getUuid();
      write_(sheet, place.row, op, true, tz);
      setId_(sheet, place.row, id);
      results.push({ ref: op.ref, id: id, tab: sheet.getName(), rowIndex: place.row, ok: true });
    } catch (err) {
      results.push({ ref: op.ref, id: op.id || null, ok: false, error: String(err && err.message || err) });
    }
  });
  return { ok: true, results: results, more: more };
}

/** Deletes a data row; if it carried the date for following same-day rows, moves the date down first. */
function deleteRow_(sheet, rowIndex, tz) {
  var row = sheet.getRange(rowIndex, 1, 1, COLS).getValues()[0];
  if (isDate_(row[0]) && rowIndex < sheet.getLastRow()) {
    var next = sheet.getRange(rowIndex + 1, 1, 1, COLS).getValues()[0];
    var merged = mergedRows_(sheet, rowIndex + 1);
    if (kindOf_(rowIndex + 1, next, merged) === 'data' && str_(next[0]) === '') {
      sheet.getRange(rowIndex + 1, 1).setValue(row[0]);
    }
  }
  sheet.deleteRow(rowIndex);
}
