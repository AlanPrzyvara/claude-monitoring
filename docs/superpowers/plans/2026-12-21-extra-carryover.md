# Limite mensal de extras — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Exportar extras do mês por seleção (pré-marcada até o limite), marcar em amarelo o que ficou fora da última exportação e enviar notas selecionadas para o dia 01 do mês seguinte mantendo o tipo.

**Architecture:** Regras puras em `NotesLogic`/`NoteSheet` (Core, testadas); última exportação por mês numa tabela nova (migração v6); modo seleção e barra na `SpreadsheetPage`; limite em `AppSettings` editado na página Geral.

**Tech Stack:** .NET / WinUI 3 code-behind, SQLite (Microsoft.Data.Sqlite), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-21-extra-carryover-design.md`

## Global Constraints
- Limite padrão `40:00` (2400 min), por mês, soma de todos os tipos de extra; `0` = sem limite.
- Prefixo da data real: `dd/MM/yyyy` + espaço, depois do marcador `- ` de nota livre; nunca duplicado.
- Leitura do prefixo aceita com ou sem espaço depois (`27/12/2026[ONBOARDING] …`).
- A data real (prefixo) decide FDS; sem prefixo vale `Date`.
- Textos de UI em pt-BR.

## Review Focus
- Nota já com prefixo enviada de novo → vai para o mês seguinte ao da sua `Date` atual, prefixo não repete (teste em Task 1).
- Nota de sábado enviada para 01 numa sexta continua `ExtraFds` (Task 1).
- Linha vermelha "extra" no Sheets em 01/01 com texto `27/12/2026 …` (domingo) casa com a nota FDS do app no primeiro vínculo (Task 1, `MatchKey`).
- Pré-seleção com nota maior que o limite restante pula e continua nas menores; notas sem duração não são marcadas (Task 2).
- Excluir nota não deixa id órfão na tabela de exportação que um id reaproveitado herdaria (Task 3).

---

### Task 1: Data real no texto

**Files:** Modify `src/ClaudeMonitoring.Core/Notes/Notes.cs`, `src/ClaudeMonitoring.Core/Sheets/SheetsSyncEngine.cs:72-73`; Test `tests/ClaudeMonitoring.Core.Tests/NoteSheetTests.cs`, `SheetsSyncTests.cs`

**Interfaces — Produces:**
- `string? NotesLogic.RealDay(string text)` → `"yyyy-MM-dd"` do prefixo `dd/MM/yyyy` do `DisplayText`, ou null.
- `string NotesLogic.WithRealDate(string text, string day)` → texto com o prefixo (inalterado se já tem).
- `void NotesLogic.CarryOver(NoteLine line)` → `Text = WithRealDate(Text, Date)`, `Date` = dia 01 do mês seguinte ao de `Date`.
- `NoteLine.Extra` getter usa `RealDay(Text) ?? Date`.

- [ ] Testes `RealDatePrefix` (`"- 27/12/2026 x"`→`"2026-12-27"`, `"27/12/2026[ONB] x"`→`"2026-12-27"`, `"x"`→null, `"31/02/2026 x"`→null; `WithRealDate("- nota","2026-12-27")`=`"- 27/12/2026 nota"`, `WithRealDate("nota",…)`=`"27/12/2026 nota"`, já prefixado → igual) e `CarryOverKeepsTheRealDayType` (Extra em sáb 2026-12-26 → Date `2027-01-01`, texto prefixado, `Extra == ExtraFds`; segunda chamada → `2027-02-01`, um prefixo só).
- [ ] Teste de sync: linha `extra` em `2027-01-01` com texto `27/12/2026 x` casa com a nota do app sem duplicar.
- [ ] Implementar; `MatchKey` usa `NotesLogic.RealDay(text) ?? date`.
- [ ] `dotnet test` verde.

### Task 2: Filtro "todos os extras" e pré-seleção

**Files:** Modify `NoteSheet.cs`; Test `NoteSheetTests.cs`

**Interfaces — Produces:**
- `NoteFilter(string? Search = null, ExtraType? Extra = null, string? Project = null, bool OnlyExtras = false)`; `IsEmpty` considera `OnlyExtras`.
- `HashSet<long> NoteSheet.PreSelect(IEnumerable<NoteLine> rows, int limitMinutes)` — em ordem, só extras com duração > 0 que cabem no saldo; `limitMinutes <= 0` → todas as extras com duração.

- [ ] Testes `FilterOnlyExtras` e `PreSelectFillsUpToTheLimit` (durações 20h,15h,10h,4h, limite 40h → marca 20,15,4; sem duração não marca; limite 0 → todas).
- [ ] Implementar, testes verdes.

### Task 3: Última exportação por mês (v6) e limite nas configurações

**Files:** Modify `Database.cs` (SchemaVersion 6, V6 no loop), `Database.Notes.cs`, `AppSettings.cs`, `HoursTests.cs:466` (5→6); Test `NoteSheetTests.cs`

**Interfaces — Produces:**
- `void Database.SaveExtrasExport(string month, IEnumerable<long> ids)` (substitui o mês, `month` = `"yyyy-MM"`).
- `HashSet<long> Database.LoadExtrasExport(string month)` (vazio = mês sem exportação).
- `DeleteNoteEntry` também apaga a linha de `extra_exports`.
- `AppSettings.ExtraLimitMinutes = 2400`, `Normalize` faz clamp `0..NoteDurations.MaxMinutes`.

- [ ] Teste `ExtrasExportIsReplacedPerMonth` (salva {1,2} em 2026-12, depois {3} → {3}; 2027-01 independente; excluir a nota 3 remove).
- [ ] Implementar, testes verdes.

### Task 4: Planilha — modo seleção, amarelo, enviar, filtro; Geral — limite

**Files:** Modify `SpreadsheetPage.cs`, `GeneralPage.cs`, `NotesStore` (`MoveToNextMonth`)

**Interfaces — Consumes:** Tasks 1–3. **Produces:** `void NotesStore.MoveToNextMonth(IEnumerable<NoteLine> lines, object? source)` (Batch de `CarryOver` + `Save`).

- [ ] Filtro de tipo: `["Todos os tipos","Extras (todos os tipos)","Normal",…]`; índice 1 → `OnlyExtras`, ≥2 → `(ExtraType)(i-2)`.
- [ ] Menu Exportar: os dois itens de extras viram um "Apenas extras do mês…" que entra no modo seleção (vai para "Mês", filtro "Extras", pré-seleção com o limite).
- [ ] Coluna 0 em modo seleção: caixa (glyph) nas linhas de extra; clique alterna e atualiza o contador.
- [ ] Barra: `Selecionadas hh:mm de hh:mm`, Exportar PDF, Exportar XLSX (só as marcadas; grava a exportação), Enviar selecionadas para o próximo mês (confirmação), Selecionar não exportadas, Cancelar. Trocar de mês refaz a pré-seleção; "Dia" sai do modo.
- [ ] Linhas de extra fora da última exportação do mês: fundo `Theme.WarningSoft`.
- [ ] Geral: campo "Limite de horas extras por mês" (hh:mm, vazio/0 = sem limite).
- [ ] `dotnet build src/ClaudeMonitoring.App` sem avisos.

### Task 5: Docs

- [ ] README.md / README.en.md: limite, modo seleção, amarelo, enviar para o próximo mês, filtro.
- [ ] docs/releases/0.8.0.md: mesma coisa, curto.
- [ ] Testes .NET + node verdes.
