// Local stand-in for the Apps Script Web App: runs Code.gs against the in-memory mock spreadsheet and behaves
// like Google (POST → 302 → GET with the JSON result). For end-to-end tests of the app's sync engine.
// Usage: node server.js <port> <token> [stateFile]
'use strict';
const http = require('node:http');
const fs = require('node:fs');
const { makeBook, load, sampleTab, isDate } = require('./mock');

const port = parseInt(process.argv[2] || '47321', 10);
const token = process.argv[3] || 'secret';
const stateFile = process.argv[4];

const book = makeBook();
sampleTab(book, 'Nov26');
sampleTab(book, 'Dez26');
const call = load(book, token);
const results = new Map();
let seq = 0;

function dump() {
  if (!stateFile) return;
  const out = book.sheets.map(s => ({
    name: s.name,
    rows: s.rows.map((r, i) => ({
      row: i + 1,
      a: isDate(r[0].v) ? `${r[0].v.getFullYear()}-${String(r[0].v.getMonth() + 1).padStart(2, '0')}-${String(r[0].v.getDate()).padStart(2, '0')}` : r[0].v,
      c: r[2].v, d: r[3].v, e: r[4].v, f: typeof r[5].v === 'number' ? Math.round(r[5].v * 1440) : r[5].v, bgA: r[0].bg,
    })),
  }));
  fs.writeFileSync(stateFile, JSON.stringify(out, null, 1));
}

http.createServer((req, res) => {
  if (req.method === 'POST' && req.url.startsWith('/exec')) {
    let body = '';
    req.on('data', c => { body += c; });
    req.on('end', () => {
      const key = String(++seq);
      try {
        results.set(key, JSON.stringify(call(JSON.parse(body), JSON.parse(body).token)));
      } catch (e) {
        results.set(key, JSON.stringify({ ok: false, error: String(e) }));
      }
      dump();
      res.writeHead(302, { Location: `/echo?user_content_key=${key}` });
      res.end();
    });
    return;
  }
  if (req.method === 'GET' && req.url.startsWith('/echo')) {
    const key = new URL(req.url, 'http://x').searchParams.get('user_content_key');
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(results.get(key) || '{"ok":false,"error":"gone"}');
    return;
  }
  if (req.method === 'POST' && req.url === '/edit') {
    // test hook: edit a cell like a user would ({tab,row,col,value})
    let body = '';
    req.on('data', c => { body += c; });
    req.on('end', () => {
      const e = JSON.parse(body);
      const s = book.sheets.find(x => x.name === e.tab);
      if (e.delete) s.deleteRow(e.row); else s.rows[e.row - 1][e.col - 1].v = e.value;
      dump();
      res.end('ok');
    });
    return;
  }
  res.writeHead(404);
  res.end();
}).listen(port, '127.0.0.1', () => { dump(); console.log('listening ' + port); });
