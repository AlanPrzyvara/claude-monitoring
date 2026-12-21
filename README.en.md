🇧🇷 [Leia em português](README.md)

<p align="center">
  <img src="docs/icon.png" alt="Claude Monitoring icon" width="128" height="128">
</p>

<h1 align="center">Claude Monitoring</h1>

<p align="center">
  <a href="https://github.com/AlanPrzyvara/claude-monitoring/actions/workflows/ci.yml"><img src="https://github.com/AlanPrzyvara/claude-monitoring/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI"></a>
</p>

Claude usage monitor for Windows: a small floating window (and a tray icon) showing how much of the
**5-hour session** and the **weekly limit** you have used on each account, plus a log of **hours
worked with Claude Code** and a daily **notes** checklist.

Built in C# / .NET with WinUI 3 (Windows App SDK). It is a Windows reimplementation of the behavior of the macOS
app "Uso Claude" (no code was copied).

> The app's interface is in Brazilian Portuguese only. Menu and button names below are kept in Portuguese, with an
> English gloss in parentheses the first time they appear.

## Screenshots

<p align="center">
  <img src="docs/screenshots/widget.png" alt="Floating window with two accounts" width="372">
</p>
<p align="center"><em>Floating window: one card per account, with session and week; the account with the most headroom is shown as recommended.</em></p>

<p align="center">
  <img src="docs/screenshots/compact.png" alt="Compact mode: rings only" width="331">
</p>
<p align="center"><em>Compact mode: just the rings, to take up as little screen space as possible.</em></p>

<table>
  <tr>
    <td align="center" valign="top"><img src="docs/screenshots/hours.png" alt="Hours drawer" width="300"><br><em>"Horas" (Hours) drawer: total for the period, chart with each project in its own color.</em></td>
    <td align="center" valign="top"><img src="docs/screenshots/notes.png" alt="Notes drawer" width="300"><br><em>"Notas" (Notes) drawer: daily checklist with groups and free-form notes.</em></td>
  </tr>
</table>

<table>
  <tr>
    <td align="center" valign="top"><img src="docs/screenshots/appearance.png" alt="Settings, Appearance section" width="380"><br><em>Configurações › Aparência (Settings › Appearance): acrylic, transparent, Mica or solid background, opacities and accent color.</em></td>
    <td align="center" valign="top"><img src="docs/screenshots/accounts.png" alt="Settings, Accounts section" width="380"><br><em>Configurações › Contas (Settings › Accounts): Claude Code accounts and optional browser login.</em></td>
  </tr>
</table>

<p align="center">
  <img src="docs/screenshots/dashboard.png" alt="Dashboard, Overview" width="760">
</p>
<p align="center"><em>Painel › Visão geral (Dashboard › Overview): large cards per account and usage history.</em></p>

<p align="center">
  <img src="docs/screenshots/spreadsheet.png" alt="Dashboard, Notes spreadsheet" width="760">
</p>
<p align="center"><em>Painel › Planilha (Dashboard › Spreadsheet): all of the month's notes with duration and type (Normal / Extra / Extra noturno — night overtime / Extra FDS — weekend overtime / Extra noturno FDS), totals and export.</em></p>

<table>
  <tr>
    <td align="center" valign="top"><img src="docs/screenshots/quicknote.png" alt="Quick note" width="420"><br><em>Quick note (Win + J): comes prefilled with the text selected in the app you are using.</em></td>
    <td align="center" valign="top"><img src="docs/screenshots/shortcuts.png" alt="Settings, Shortcuts section" width="340"><br><em>Configurações › Atalhos (Settings › Shortcuts): record a different key combination or disable it.</em></td>
  </tr>
</table>

<p align="center">
  <img src="docs/screenshots/tray.png" alt="Tray icon on a dark and a light taskbar" width="388">
</p>
<p align="center"><em>Tray icon: session % in the limit color and a small week bar, readable on a dark or light taskbar.</em></p>

<sub>Screenshots taken in demo mode (<code>CLAUDE_MONITORING_DEMO=1</code>) with sample data.</sub>

## Installation

Download **`ClaudeMonitoring.App-win-Setup.exe`** from the [latest release](https://github.com/AlanPrzyvara/claude-monitoring/releases/latest)
and run it. No administrator rights needed: the app is installed in `%LOCALAPPDATA%\ClaudeMonitoring.App`, with shortcuts
in the Start Menu and on the Desktop, and it already bundles .NET and the Windows App SDK.

- **Automatic updates**: the app checks for new versions in the GitHub releases at startup and every 6 hours,
  downloads them in the background and shows **Atualizar** (Update) at the top of the window (or in
  *Configurações › Sobre* — Settings › About). This only works while the repository is public; until then the check
  fails silently.
- **Uninstall**: Windows Settings › Apps › Claude Monitoring. Uninstalling removes the Claude Code hooks installed by
  the app and "Start with Windows", but **keeps your data** in `%LOCALAPPDATA%\ClaudeMonitoring` (notes, hours,
  settings). To delete everything, remove that folder afterwards.
- There is also a `ClaudeMonitoring.App-win-Portable.zip` (no installer and no automatic updates).

## Features

- **Floating window**: borderless, dark and translucent (Windows 11 acrylic), draggable from anywhere,
  with rounded corners.
  - One card per account with two rings: **Sessão** (Session — `renova em 2h40`, "resets in 2h40") and **Semana**
    (Week — `renova dom 22:00`, "resets Sun 22:00").
  - Colors: green below 50%, yellow from 50% to 80%, red above 80%.
  - With more than one account, the **recommended account** (the one with the most headroom) is highlighted and gets
    the "recomendada" (recommended) badge.
  - When offline, the last numbers stay visible (dimmed rings and a "sem conexão" — no connection — notice).
  - Buttons at the top: refresh, dashboard, settings, pin on top of other windows (pushpin), open the hours and notes
    drawer, **compact mode** (rings only, very small) and **minimize** (hides to the tray; bring it back via the tray
    icon or the show/hide shortcut).
  - **Adjustable size** from 60% to 250%: in *Configurações › Aparência › Tamanho da janela* (Settings › Appearance ›
    Window size) or with **Ctrl + mouse wheel** over the window.
  - Clicking the background refreshes everything (at most every 10 s); clicking a card refreshes it (every 5 s).
  - **Forecast**: at the current pace, shows when the session (or the week) will reach 100% — e.g.
    `100% às 16:47` ("100% at 16:47") — if that happens before it resets.
  - **Hides itself when an app is full screen** (game, video, presentation) on the same monitor and comes back
    afterwards (*Configurações › Geral* — Settings › General; on by default).
  - Position (per monitor — it returns to the same corner of each screen; if the monitor goes away, it moves to the
    primary one), size, compact mode and pinning are remembered.
- **Customizable appearance** (gear › *Aparência*), applied instantly:
  - **Acrílico** (Acrylic — blur), **Transparente** (Transparent — you see what's behind, without blur), **Mica** or
    **Sólido** (Solid) background; background opacity and background color (presets or color picker).
  - Card opacity and overall content opacity; a warning when the combination may hurt readability.
  - **Accent effects** (a soft glow in the accent color at the top of the window and on the card of the account with
    the most headroom, even with a single account) and a customizable **accent color** (terracotta by default), used
    throughout the app.
  - *Restaurar padrão* (Restore defaults) brings everything back to the original look.
- **Tray icon** drawn on the fly with the session % (color by limit) and a small week bar;
  tooltip "Sessão 42% · Semana 17%". Left click shows/hides the window. Menu: Mostrar/Ocultar janela (Show/Hide
  window), Atualizar agora (Refresh now), Tamanho original (Original size), Contas e login… (Accounts and login… —
  opens *Configurações › Contas*), Ativar/Desativar rastreamento de horas… (Enable/Disable hour tracking…),
  Iniciar com o Windows (Start with Windows), Notificação de teste (Test notification), Sair (Quit). Closing the
  window only hides it.
- **Notifications** when reaching the percentages chosen in *Configurações › Geral* (50/80/90/95%, default 80%;
  session or week), once per usage window, suggesting another account with headroom; a notice when the window
  resets; and, optionally, a **forecast alert** when the session is going to reach 100% in less than 30 minutes.
- **Quick note with a global shortcut** — **Win + J** by default (change it in *Configurações › Atalhos*): copies the
  selected text in the foreground app (simulates Ctrl+C and then restores what was on the clipboard; with no
  selection, it uses the clipboard text) and opens a small window to save it to today's notes, with a duration
  (`hh:mm`, optional) and a type (Normal / Extra / Extra noturno; on a Saturday or Sunday an extra becomes Extra FDS / Extra noturno FDS
  — weekend, paid at 100% — automatically). Enter saves, Shift+Enter inserts a line break, Esc
  cancels. If the combination is already used by Windows or another app, the app warns you and you pick another one.
  You can also set a shortcut to show/hide the window.
- **Dashboard** (↗ button at the top of the window or *Abrir painel* — Open dashboard — in the tray): a large,
  resizable window with a side menu — **Visão geral** (Overview: account cards, a usage history chart for 24 h / 7 /
  30 days and the **weekly peak** for the last 8 weeks), **Horas** (Hours),
  **Notas** (Notes), **Planilha** (Spreadsheet) and **Configurações** (Settings). It remembers its size and position.
- **Notes spreadsheet**: every note (checklist and quick note) becomes a row with Date, Group, Note, Duration and
  Type. *Dia* (Day) and *Mês* (Month) views (‹ › move between days or months; clicking *Dia* goes back to today; in
  *Mês*, a subtotal per day), **search** (ignores accents) and filters by **type** and **project**, **duplicate row**,
  shortcuts (**Ctrl+N** new row, **Ctrl+↑/↓** move between rows while editing), and in *Dia* the row "Claude Code
  neste dia · anotado · sem anotação" (Claude Code on this day · noted · not noted). The quick note suggests as its
  duration today's Claude Code time that has not been noted yet.
  Edit directly in the table (duration accepts `2:30`, `02:30`, `150` minutes or
  `1h30`), the type cycles with a click (Normal → Extra → Extra noturno; on weekends it becomes FDS by the date), add and delete rows, and period totals
  (total and one per extra type). The type filter has **Extras (todos os tipos)** (every extra type). **Export**: the
  whole month or only the extras, as **PDF** (A4 report) or **XLSX** (dates and durations as Excel values, frozen
  header and a totals row with formulas).
- **Monthly overtime limit** (Settings › Geral, default `40:00`, all extra types together): *Exportar › Apenas extras
  do mês* shows a box on each extra, ticked up to the limit, and exports only the ticked ones. The month's extras left
  out of the last export are shown in **yellow**. **Enviar selecionadas para o próximo mês** (send to next month)
  moves the notes to day 01 of the next month with the real date at the start of the text (`27/12/2026 [ONBOARDING] …`);
  that date decides whether the extra is a weekend one, so the type does not change. **Devolver à data real** (return
  to the real date) does the opposite (back to the day at the start of the text, date removed), and **Desfazer** (undo)
  in the footer undoes the last send, return or row deletion.
- **Google Sheets sync** (optional): notes from the Spreadsheet go to and come back from a Google spreadsheet with one
  tab per month — see [Google Sheets sync](#google-sheets-sync). Without internet, changes are kept in the app
  ("Sem conexão · 3 alterações aguardando envio" — offline, 3 changes waiting to be sent) and are sent automatically
  when the connection comes back.
- **Automatic backup** (*Configurações › Dados* — Settings › Data): a daily copy of the database (notes, hours and
  usage history) in `backups\`, keeping the last 3, 7, 14 or 30 days; a **Fazer backup agora** (Back up now) button and
  **Restaurar** (Restore) on any backup in the list (the app restarts and keeps the current database as "antes de
  restaurar" — before restore — so it can be undone).
- **Diagnostics** (*Configurações › Sobre* — Settings › About): version, Windows, database size, backups, Google Sheets
  status and the recent log (with an "only errors" filter). **Copiar diagnóstico** (Copy diagnostics) produces text
  ready to paste into an issue, without your user folder, the spreadsheet URL, tokens or e-mail addresses.
- **Multiple accounts** (Claude Code in different folders and/or browser login).
- **Single instance**: opening the app again just brings up the existing window.
- **Start with Windows**: in *Configurações › Geral* or in the tray menu (key `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`). The same tab lets you turn the usage alerts on/off.
- Refreshes every 150 s in the background (`PeriodicTimer`, no busy loops).

### "Horas · Notas" drawer (Hours · Notes)

- **Horas** (Hours): Dia / Semana / Mês / Personalizado (Day / Week / Month / Custom) periods with ‹ › navigation, a
  big total ("5h 47min", plus a per-day average in custom), a stacked bar chart by project, each part in the
  project's color (per hour for the day, per day for the others) with a tooltip on hover; in the day view, click
  columns to add up the selection; in the other views, click a bar to open that day. A clickable legend filters
  accounts; filter by project; a list of projects with totals that expands into the sessions (title, start,
  duration). The project tooltip shows tokens (input/output/cache).
  Each project has **its own color** (stable, picked from a palette); when you expand the project you can change
  the color (swatches or color picker) or *restaurar padrão* (restore default). Colors are saved in the database.
- **Notas** (Notes): a continuous checklist. Enter creates a line, Backspace on an empty line deletes it, ↑/↓
  navigate. A line ending in `:` becomes a group title, a line starting with `-` is a free-form note, everything else
  is an item with a checkbox. When the day rolls over, checked items leave the checklist (but stay in the
  Spreadsheet). ‹ › show notes from previous days (read-only). Lines with a duration or type show a badge.

## Google Sheets sync

The notes in the **Planilha** (Spreadsheet) can be synced, both ways, with a Google Sheets spreadsheet that has one
tab per month (e.g. `Dez26`, `Jan27`) and the columns **Data · Colaborador · Projeto · Nome da task · Link da task ·
Tempo gasto** (Date · Contributor · Project · Task name · Task link · Time spent). The connection is made by a small
**Apps Script** (code in [`integrations/google-sheets/Code.gs`](integrations/google-sheets/Code.gs)) deployed as a
Web App on the spreadsheet itself — the app does not need your Google password.

### Setup

1. In the app: *Configurações › Sheets* › **Copiar script** (Copy script) (the script already comes with a
   secret token generated for you).
2. In the spreadsheet: **Extensions › Apps Script**, delete the contents of `Code.gs`, paste the script and save.
3. **Deploy › New deployment** › type **Web app** › *Execute as*: **Me** · *Who has access*:
   **Anyone** › **Deploy** and authorize access.
4. Copy the **Web App URL** (it ends in `/exec`), paste it into the app and click **Testar conexão** (Test connection)
   — it shows the tabs found, the most recent tab and whether the header was recognized.
5. Turn sync on. It runs ~2 s after each change to the notes, every 60 s and on **Sincronizar agora** (Sync now);
   without internet, it tries again later (nothing is lost).
6. Optional — **fast import**: in the Apps Script editor, *Services* (+) › **Google Sheets API** › Add,
   save and create a new version of the deployment (*Deploy › Manage deployments › Edit › New version*). The first
   sync of a month goes from minutes to seconds; *Testar conexão* shows "Importação rápida: ativada" (Fast import:
   enabled).

> 🔒 The Web App URL + the token grant **write access** to the spreadsheet. Don't share them; the app stores both
> encrypted (DPAPI). If they leak, use *Gerar novo token* (Generate new token), paste the script again and create a new
> version of the deployment.

### How rows become notes

| Spreadsheet | App |
| --- | --- |
| **blue** row | **Normal** note |
| **red** row (any reddish shade) | **Extra** |
| red row with `noturno` in column E | **Extra noturno** |
| **green** row (any greenish shade) | **Extra FDS** (weekend, 100%) |
| green row with `noturno` in column E | **Extra noturno FDS** |
| A — Data (normal rows without a date inherit the date from the row above) | Date |
| C — Projeto | Group (with no group, uses the project already filled in on the template row) |
| D — Nome da task | Note |
| F — Tempo gasto (`[h]:mm`) | Duration |

- Marker rows (merged, or with text in column A, such as "Até aqui já passei" — "Got this far"), empty template rows
  and totals rows are ignored and never changed. Column B is not used, and column E is only used for `noturno`.
- **New notes always go to the tab for the most recent month** (by name, e.g. `Jan27` after `Dez26`), in the first
  empty template row after the last used row (or in a new row above the totals), with the formatting for its type.
  A normal note on the same day as the row above is left without a date in column A, following the spreadsheet's
  convention; extras always carry the date.
- **Sincronizar a partir de** (Sync starting from; default December 1, 2026): tabs for earlier months and notes before that
  date are never read or changed. The tab name pattern (`MMMyy`) can be changed (e.g. `MM-yyyy`).
- **Conflicts**: if the same note changes in the app and in the spreadsheet between two syncs, **the spreadsheet
  wins**. Deleting a note on one side deletes it on the other (if the other side hasn't changed). On the first sync,
  identical notes and rows (same date, text and type) are linked instead of duplicated.
- Each row gets an invisible identifier (developer metadata), so moving or inserting rows doesn't break the link.

The script has Node tests with a simulated spreadsheet (`node --test integrations/google-sheets/test/code.test.js`).

## Building and running

Requirements: Windows 10 1809+ / Windows 11, **.NET SDK 11**, and (optional) Visual Studio 2026 with the
desktop/WinUI development workload. The NuGet packages (Windows App SDK 2.7, Microsoft.Data.Sqlite,
CommunityToolkit.Mvvm, H.NotifyIcon.WinUI, Velopack, ClosedXML, PDFsharp-MigraDoc 6.2 — all MIT) are restored
automatically.

```powershell
# build everything (x64 is the solution's default platform)
dotnet build ClaudeMonitoring.slnx -p:Platform=x64

# tests
dotnet test tests/ClaudeMonitoring.Core.Tests

# run
dotnet run --project src/ClaudeMonitoring.App -p:Platform=x64
# or directly: src\ClaudeMonitoring.App\bin\Debug\net11.0-windows10.0.26100.0\win-x64\ClaudeMonitoring.exe
```

### Releases

Releases are automated: update `<Version>` in `Directory.Build.props`, write `docs/releases/X.Y.Z.md`,
commit and push the tag `vX.Y.Z` — GitHub Actions runs the tests, builds the installer and the update packages
and publishes the release. Step by step in [docs/releases/README.md](docs/releases/README.md). Every push and PR also
goes through [CI](.github/workflows/ci.yml) (x64 build + tests).

To build locally (requires the Velopack CLI: `dotnet tool install -g vpk`):

```powershell
./scripts/release.ps1 -Version 0.3.0
```

The script publishes the app (Release, win-x64, self-contained) and runs `vpk pack` with the id **`ClaudeMonitoring.App`**
(don't use `ClaudeMonitoring`: Velopack installs into `%LOCALAPPDATA%\<id>` and deletes that folder on uninstall, and
the data lives in `%LOCALAPPDATA%\ClaudeMonitoring`). The output goes to `releases/X.Y.Z` (ignored by git); a
`vX.Y.Z` release needs **all** of these files: the `Setup.exe`, the `.nupkg`(s), `releases.win.json`, `RELEASES`,
`assets.win.json` and the portable zip — the updater needs them.

In Visual Studio: open `ClaudeMonitoring.slnx`, choose the **x64** platform, set
`ClaudeMonitoring.App` as the startup project and press F5.

The app is "unpackaged" (no MSIX) and bundles the Windows App SDK (`WindowsAppSDKSelfContained`); it needs the
.NET 11 runtime installed.

### Structure

| Project | Contents |
| --- | --- |
| `src/ClaudeMonitoring.Core` | Logic: usage client, authentication, recommendation, SQLite, hours, notes, alerts |
| `src/ClaudeMonitoring.App` | WinUI 3 app (window, tray, drawer, accounts) |
| `src/ClaudeMonitoring.Hook` | `ClaudeMonitoring.Hook.exe`, Claude Code hook command (optional) |
| `tests/ClaudeMonitoring.Core.Tests` | xUnit tests |

## Authentication

1. **Use the Claude Code login (default)** — the app reads `%USERPROFILE%\.claude\.credentials.json` (or the folder
   configured for the account / `CLAUDE_CONFIG_DIR`) on every refresh. **The app never refreshes that token**: refresh
   tokens are rotating and refreshing would log Claude Code out. If the token expires, you see
   "login expirado — abra o Claude Code nessa conta" (login expired — open Claude Code on this account); just use
   Claude Code and it refreshes the token itself.
   For a second account, use another Claude Code config folder and add it in *Contas e login…*.
2. **Sign in through the browser (optional)** — in *Contas e login…*. Uses OAuth 2.0 with PKCE in the system browser
   and a callback at `http://localhost:<port>/callback`; if the automatic callback fails, there is *Login manual…*
   (Manual login… — you paste the `code#state` code). Tokens are encrypted with DPAPI (current user) and refreshed
   automatically; "Sair" (Sign out) deletes the tokens.

> ⚠ **The browser login is not official.** It reuses Claude Code's public OAuth flow and the usage endpoint
> `api/oauth/usage`, which are not documented APIs. They may change or stop working at any time.

## Hour tracking

- **Transcripts (always on)**: the app reads `<Claude Code folder>\projects\*\*.jsonl` incrementally
  (every 60 s, only what changed). A "turn" starts at a real prompt of yours and runs until the last activity before
  the next prompt; pauses longer than 5 min split the turn. When the `turn_duration` line exists, it is used.
  Parallel sessions add up. Projects are grouped by the root of the git repository (worktrees count as the
  same project). Subagents are not counted separately.
- **Hooks (optional, exact and live)**: *Ativar rastreamento de horas…* in the tray menu shows a preview and
  adds `ClaudeMonitoring.Hook.exe --account <account>` to the hooks in the `settings.json` of each Claude Code
  folder (with a backup `settings.json.bak-claudemonitoring-<epoch>`). The hook only writes an event line (without
  the prompt text) to `%LOCALAPPDATA%\ClaudeMonitoring\events\<account>.jsonl`, prints nothing and always
  exits with code 0. Pauses waiting for permission/questions don't count. *Desativar…* (Disable…) removes only the
  Claude Monitoring entries. Once enabled, the hooks apply to new Claude Code sessions.
  The app must stay in the same place (the `.exe` path is stored in the hook); if you rename the account,
  disable and enable again.

## Where the data lives

Everything is in `%LOCALAPPDATA%\ClaudeMonitoring\`:

| File | Contents |
| --- | --- |
| `settings.json` | accounts, window position/zoom, preferences |
| `usage.sqlite` | usage history, hours, sessions, projects, tokens, notes, alert tracking |
| `sheets.bin` | Google Sheets Web App URL + token (encrypted with DPAPI) |
| `tokens\*.bin` | browser login tokens (encrypted with DPAPI) |
| `events\*.jsonl` | hook events |
| `backups\usage-*.sqlite` | copies of `usage.sqlite` (automatic, manual and "before restore") |
| `app.log` | diagnostic log (no secrets) |

To reset, close the app and delete the folder. Useful variables for development:
`CLAUDE_MONITORING_DATA_DIR` (another data folder) and `CLAUDE_MONITORING_DEMO=1` (sample numbers, no network).
