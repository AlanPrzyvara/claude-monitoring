🇺🇸 [Read in English](README.en.md)

<p align="center">
  <img src="docs/icon.png" alt="Ícone do Claude Monitoring" width="128" height="128">
</p>

<h1 align="center">Claude Monitoring</h1>

<p align="center">
  <a href="https://github.com/AlanPrzyvara/claude-monitoring/actions/workflows/ci.yml"><img src="https://github.com/AlanPrzyvara/claude-monitoring/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI"></a>
</p>

Monitor de uso do Claude para Windows: uma janelinha flutuante (e um ícone na bandeja) com quanto da
**sessão de 5 horas** e do **limite semanal** você já gastou em cada conta, mais um registro de **horas
trabalhadas com o Claude Code** e um checklist diário de **notas**.

Feito em C# / .NET com WinUI 3 (Windows App SDK). É uma reimplementação para Windows do comportamento do app
de macOS "Uso Claude" (nenhum código foi copiado).

## Capturas de tela

<p align="center">
  <img src="docs/screenshots/widget.png" alt="Janela flutuante com duas contas" width="372">
</p>
<p align="center"><em>Janela flutuante: um cartão por conta, com sessão e semana; a conta com mais folga aparece como recomendada.</em></p>

<p align="center">
  <img src="docs/screenshots/compact.png" alt="Modo compacto: só os anéis" width="331">
</p>
<p align="center"><em>Modo compacto: só os anéis, para ocupar o mínimo de espaço na tela.</em></p>

<table>
  <tr>
    <td align="center" valign="top"><img src="docs/screenshots/hours.png" alt="Gaveta Horas" width="300"><br><em>Gaveta "Horas": total do período, gráfico com cada projeto na sua cor.</em></td>
    <td align="center" valign="top"><img src="docs/screenshots/notes.png" alt="Gaveta Notas" width="300"><br><em>Gaveta "Notas": checklist diário com grupos e notas livres.</em></td>
  </tr>
</table>

<table>
  <tr>
    <td align="center" valign="top"><img src="docs/screenshots/appearance.png" alt="Configurações, seção Aparência" width="380"><br><em>Configurações › Aparência: fundo acrílico, transparente, Mica ou sólido, opacidades e cor de destaque.</em></td>
    <td align="center" valign="top"><img src="docs/screenshots/accounts.png" alt="Configurações, seção Contas" width="380"><br><em>Configurações › Contas: contas do Claude Code e login opcional pelo navegador.</em></td>
  </tr>
</table>

<p align="center">
  <img src="docs/screenshots/dashboard.png" alt="Painel, Visão geral" width="760">
</p>
<p align="center"><em>Painel › Visão geral: cartões grandes por conta e histórico de uso.</em></p>

<p align="center">
  <img src="docs/screenshots/spreadsheet.png" alt="Painel, Planilha de notas" width="760">
</p>
<p align="center"><em>Painel › Planilha: todas as anotações do mês com duração e tipo (Normal / Extra / Extra noturno / Extra FDS / Extra noturno FDS), totais e exportação.</em></p>

<table>
  <tr>
    <td align="center" valign="top"><img src="docs/screenshots/quicknote.png" alt="Nota rápida" width="420"><br><em>Nota rápida (Win + J): já vem com o texto selecionado no app em uso.</em></td>
    <td align="center" valign="top"><img src="docs/screenshots/shortcuts.png" alt="Configurações, seção Atalhos" width="340"><br><em>Configurações › Atalhos: grave outra combinação ou desative.</em></td>
  </tr>
</table>

<p align="center">
  <img src="docs/screenshots/tray.png" alt="Ícone da bandeja em barra escura e clara" width="388">
</p>
<p align="center"><em>Ícone da bandeja: % da sessão na cor do limite e barrinha da semana, legível em barra escura ou clara.</em></p>

<sub>Capturas feitas em modo de demonstração (<code>CLAUDE_MONITORING_DEMO=1</code>) com dados de exemplo.</sub>

## Instalação

Baixe **`ClaudeMonitoring.App-win-Setup.exe`** da [última release](https://github.com/AlanPrzyvara/claude-monitoring/releases/latest)
e execute. Não precisa de administrador: o app é instalado em `%LOCALAPPDATA%\ClaudeMonitoring.App`, com atalhos no
Menu Iniciar e na Área de Trabalho, e já inclui o .NET e o Windows App SDK.

- **Atualizações automáticas**: o app procura novas versões nas releases do GitHub ao iniciar e a cada 6 horas,
  baixa em segundo plano e mostra **Atualizar** no topo da janela (ou em *Configurações › Sobre*). Isso só funciona
  quando o repositório for público; até lá a verificação falha em silêncio.
- **Desinstalar**: Configurações do Windows › Aplicativos › Claude Monitoring. A desinstalação remove os hooks do
  Claude Code instalados pelo app e o "Iniciar com o Windows", mas **mantém seus dados** em
  `%LOCALAPPDATA%\ClaudeMonitoring` (notas, horas, configurações). Para apagar tudo, remova essa pasta depois.
- Também há um `ClaudeMonitoring.App-win-Portable.zip` (sem instalador e sem atualização automática).

## Funcionalidades

- **Janela flutuante** sem bordas, escura e translúcida (acrílico do Windows 11), arrastável de qualquer ponto,
  com cantos arredondados.
  - Um cartão por conta com dois anéis: **Sessão** (`renova em 2h40`) e **Semana** (`renova dom 22:00`).
  - Cores: verde abaixo de 50%, amarelo de 50% a 80%, vermelho acima de 80%.
  - Com mais de uma conta, a **conta recomendada** (a com mais folga) ganha destaque e o selo "recomendada".
  - Sem conexão, os últimos números continuam visíveis (anéis esmaecidos e aviso "sem conexão").
  - Botões no topo: atualizar, painel, configurações, fixar por cima das outras janelas (alfinete), abrir a gaveta
    de horas e notas, **modo compacto** (só os anéis, bem pequeno) e **minimizar** (esconde na bandeja; volta pelo
    ícone da bandeja ou pelo atalho de mostrar/ocultar).
  - **Tamanho ajustável** de 60% a 250%: em *Configurações › Aparência › Tamanho da janela* ou com
    **Ctrl + roda do mouse** sobre a janela.
  - Clique no fundo atualiza tudo (no máximo a cada 10 s); clique num cartão atualiza (a cada 5 s).
  - **Previsão**: no ritmo atual, mostra quando a sessão (ou a semana) chega a 100% — ex.: `100% às 16:47` — se
    isso acontecer antes de renovar.
  - **Some sozinha com um app em tela cheia** (jogo, vídeo, apresentação) no mesmo monitor e volta depois
    (*Configurações › Geral*, ligado por padrão).
  - Posição (por monitor — volta ao mesmo canto de cada tela; se o monitor sumir, vai para o principal), tamanho,
    modo compacto e fixação são lembrados.
- **Aparência personalizável** (engrenagem › *Aparência*), aplicada na hora:
  - Fundo **Acrílico** (desfoque), **Transparente** (vê-se o que está atrás, sem desfoque), **Mica** ou **Sólido**;
    opacidade do fundo e cor do fundo (predefinições ou seletor de cor).
  - Opacidade dos cartões e opacidade geral do conteúdo; aviso quando a combinação pode prejudicar a leitura.
  - **Efeitos de destaque** (brilho suave na cor de destaque no topo da janela e no cartão da conta com mais
    folga, mesmo com uma conta só) e **cor de destaque** personalizável (padrão terracota), usada no app todo.
  - *Restaurar padrão* volta tudo ao visual original.
- **Ícone na bandeja** desenhado na hora com o % da sessão (cor pelo limite) e uma barrinha da semana;
  dica "Sessão 42% · Semana 17%". Clique esquerdo mostra/oculta a janela. Menu: Mostrar/Ocultar janela,
  Atualizar agora, Tamanho original, Contas e login… (abre *Configurações › Contas*),
  Ativar/Desativar rastreamento de horas…,
  Iniciar com o Windows, Notificação de teste, Sair. Fechar a janela só a esconde.
- **Notificações** ao chegar nas porcentagens escolhidas em *Configurações › Geral* (50/80/90/95%, padrão 80%;
  sessão ou semana), uma vez por janela de uso, sugerindo outra conta com folga; um aviso quando a janela renova; e,
  opcional, um **aviso de previsão** quando a sessão vai chegar a 100% em menos de 30 minutos.
- **Nota rápida com atalho global** — padrão **Win + J** (mude em *Configurações › Atalhos*): copia o texto selecionado
  no app em primeiro plano (simula Ctrl+C e depois devolve o que estava na área de transferência; sem seleção, usa o
  texto da área de transferência) e abre uma janelinha para salvar nas notas de hoje, com duração (`hh:mm`, opcional)
  e tipo (Normal / Extra / Extra noturno; num sábado ou domingo o extra vira automaticamente Extra FDS / Extra noturno FDS,
  pago a 100%). Enter salva, Shift+Enter quebra linha, Esc cancela. Se a combinação já
  estiver em uso pelo Windows ou por outro app, o app avisa e você escolhe outra. Também dá para definir um atalho
  para mostrar/ocultar a janela.
- **Painel** (botão ↗ no topo da janela ou *Abrir painel* na bandeja): janela grande e redimensionável com menu
  lateral — **Visão geral** (cartões das contas, gráfico do histórico de uso de 24 h / 7 / 30 dias e **pico
  semanal** das últimas 8 semanas), **Horas**,
  **Notas**, **Planilha** e **Configurações**. Lembra tamanho e posição.
- **Planilha de notas**: toda anotação (checklist e nota rápida) vira uma linha com Data, Grupo, Anotação, Duração e
  Tipo. Visões *Dia* e *Mês* (‹ › navegam entre dias ou meses; clicar em *Dia* volta para hoje; no *Mês*, um
  subtotal por dia), **busca** (ignora acentos) e filtros por **tipo** e **projeto**, **duplicar linha**, atalhos
  (**Ctrl+N** nova linha, **Ctrl+↑/↓** muda de linha editando), e no *Dia* a linha "Claude Code neste dia · anotado ·
  sem anotação". A nota rápida sugere como duração o tempo do Claude Code de hoje ainda sem anotação.
  Edição direto na tabela (duração aceita `2:30`, `02:30`, `150` minutos ou
  `1h30`), o tipo alterna com um clique (Normal → Extra → Extra noturno; em sábado e domingo vira FDS conforme a data), adicionar e excluir linhas e totais do
  período (total e um por tipo de extra). O filtro de tipo tem **Extras (todos os tipos)**. **Exportar**: mês inteiro
  ou só os extras, em **PDF** (relatório A4) ou **XLSX** (datas e durações como valores do Excel, cabeçalho fixo e
  linha de totais com fórmulas).
- **Limite mensal de horas extras** (Configurações › Geral, padrão `40:00`, soma de todos os tipos): *Exportar ›
  Apenas extras do mês* mostra uma caixa em cada extra, já marcadas até o limite, e exporta só as marcadas. As extras
  do mês que ficaram fora da última exportação aparecem em **amarelo**. **Enviar selecionadas para o próximo mês**
  leva as notas para o dia 01 do mês seguinte com a data real no começo do texto (`27/12/2026 [ONBOARDING] …`); é essa
  data que decide se o extra é de fim de semana, então o tipo não muda. **Devolver à data real** faz o caminho inverso
  (volta para o dia do começo do texto e tira a data), e **Desfazer** no rodapé desfaz o último envio, devolução ou
  exclusão de linha.
- **Sincronização com Google Sheets** (opcional): as notas da Planilha vão e voltam de uma planilha do Google com uma
  aba por mês — veja [Sincronização com Google Sheets](#sincronização-com-google-sheets). Sem internet, as
  alterações ficam guardadas no app ("Sem conexão · 3 alterações aguardando envio") e são enviadas sozinhas quando a
  conexão volta.
- **Backup automático** (*Configurações › Dados*): uma cópia diária do banco (notas, horas e histórico de uso) em
  `backups\`, guardando os últimos 3, 7, 14 ou 30 dias; botão **Fazer backup agora** e **Restaurar** em qualquer
  backup da lista (o app reinicia e guarda o banco atual como "antes de restaurar", então dá para desfazer).
- **Diagnóstico** (*Configurações › Sobre*): versão, Windows, tamanho do banco, backups, status do Google Sheets e o log
  recente (com filtro "Só erros"). **Copiar diagnóstico** gera um texto pronto para colar numa issue, sem a pasta do
  seu usuário, a URL da planilha, tokens ou e-mails.
- **Várias contas** (Claude Code em pastas diferentes e/ou login pelo navegador).
- **Instância única**: abrir o app de novo só traz a janela existente.
- **Iniciar com o Windows**: em *Configurações › Geral* ou no menu da bandeja (chave `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`). Na mesma aba dá para ligar/desligar os avisos de uso.
- Atualização a cada 150 s em segundo plano (`PeriodicTimer`, sem loops ocupados).

### Gaveta "Horas · Notas"

- **Horas**: períodos Dia / Semana / Mês / Personalizado com navegação ‹ ›, total grande ("5h 47min", e média
  por dia no personalizado), gráfico de barras empilhadas por projeto, cada parte na cor do projeto (por hora no dia, por dia nos demais) com
  dica ao passar o mouse; no dia, clique em colunas para somar a seleção; nas outras vistas, clique numa barra
  para abrir aquele dia. Legenda clicável filtra contas; filtro por projeto; lista de projetos com total, que
  expande para as sessões (título, início, duração). A dica do projeto mostra tokens (entrada/saída/cache).
  Cada projeto tem **sua própria cor** (estável, escolhida de uma paleta); ao expandir o projeto dá para trocar
  a cor (amostras ou seletor de cor) ou *restaurar padrão*. As cores ficam salvas no banco.
- **Notas**: checklist contínuo. Enter cria linha, Backspace em linha vazia apaga, ↑/↓ navegam.
  Linha terminando em `:` vira título de grupo, linha começando com `-` é nota livre, o resto é item com
  caixa de seleção. Na virada do dia os itens marcados saem do checklist (mas continuam na Planilha).
  ‹ › mostram as notas de dias anteriores (somente leitura). Linhas com duração ou tipo mostram um selo.

## Sincronização com Google Sheets

As notas da **Planilha** podem ser sincronizadas, nos dois sentidos, com uma planilha do Google Sheets que tenha uma
aba por mês (ex.: `Dez26`, `Jan27`) e as colunas **Data · Colaborador · Projeto · Nome da task · Link da task ·
Tempo gasto**. A ligação é feita por um pequeno **Apps Script** (código em
[`integrations/google-sheets/Code.gs`](integrations/google-sheets/Code.gs)) publicado como App da Web na própria
planilha — o app não precisa da sua senha do Google.

### Configurar

1. No app: *Configurações › Sheets* › **Copiar script** (o script já vem com um token secreto gerado para você).
2. Na planilha: **Extensões › Apps Script**, apague o conteúdo de `Code.gs`, cole o script e salve.
3. **Implantar › Nova implantação** › tipo **App da Web** › *Executar como*: **Eu** · *Quem pode acessar*:
   **Qualquer pessoa** › **Implantar** e autorize o acesso.
4. Copie a **URL do App da Web** (termina em `/exec`), cole no app e clique em **Testar conexão** — aparecem as abas
   encontradas, a aba mais recente e se o cabeçalho foi reconhecido.
5. Ative a sincronização. Ela roda ~2 s depois de cada mudança nas notas, a cada 60 s e em **Sincronizar agora**;
   sem internet, tenta de novo depois (nada se perde).
6. Opcional — **importação rápida**: no editor do Apps Script, *Serviços* (+) › **Google Sheets API** › Adicionar,
   salve e crie uma nova versão da implantação (*Implantar › Gerenciar implantações › Editar › Nova versão*). A primeira
   sincronização de um mês passa de minutos para segundos; *Testar conexão* mostra "Importação rápida: ativada".

> 🔒 A URL do App da Web + o token dão **acesso de escrita** à planilha. Não compartilhe; o app guarda os dois
> criptografados (DPAPI). Se vazar, use *Gerar novo token*, cole o script de novo e crie uma nova versão da implantação.

### Como as linhas viram notas

| Planilha | App |
| --- | --- |
| linha **azul** | nota **Normal** |
| linha **vermelha** (qualquer tom avermelhado) | **Extra** |
| linha vermelha com `noturno` na coluna E | **Extra noturno** |
| linha **verde** (qualquer tom esverdeado) | **Extra FDS** (fim de semana, 100%) |
| linha verde com `noturno` na coluna E | **Extra noturno FDS** |
| A — Data (linhas normais sem data herdam a data da linha de cima) | Data |
| C — Projeto | Grupo (sem grupo, usa o projeto já preenchido na linha modelo) |
| D — Nome da task | Anotação |
| F — Tempo gasto (`[h]:mm`) | Duração |

- Linhas de marcação (mescladas, ou com texto na coluna A, como "Até aqui já passei"), linhas modelo vazias e linhas
  de totais são ignoradas e nunca alteradas. A coluna B não é usada, e a coluna E só é usada para o `noturno`.
- **Notas novas vão sempre para a aba do mês mais recente** (pelo nome, ex.: `Jan27` depois de `Dez26`), na primeira
  linha modelo vazia depois da última linha usada (ou numa linha nova acima dos totais), com a formatação do tipo.
  Uma nota normal do mesmo dia da linha de cima fica sem data na coluna A, como na convenção da planilha; extras
  sempre levam a data.
- **Sincronizar a partir de** (padrão 01/12/2026): abas de meses anteriores e notas anteriores a essa data nunca são
  lidas nem alteradas. O padrão do nome das abas (`MMMyy`) pode ser mudado (ex.: `MM-yyyy`).
- **Conflitos**: se a mesma nota mudar no app e na planilha entre duas sincronizações, **a planilha vence**. Apagar uma
  nota de um lado apaga do outro (se o outro lado não tiver mudado). Na primeira sincronização, notas e linhas iguais
  (mesma data, texto e tipo) são ligadas em vez de duplicadas.
- Cada linha ganha um identificador invisível (metadados do desenvolvedor), então mover ou inserir linhas não quebra
  a ligação.

O script tem testes em Node com uma planilha simulada (`node --test integrations/google-sheets/test/code.test.js`).

## Como compilar e executar

Requisitos: Windows 10 1809+ / Windows 11, **.NET SDK 11**, e (opcional) Visual Studio 2026 com a carga de
trabalho de desenvolvimento para desktop/WinUI. Os pacotes NuGet (Windows App SDK 2.7, Microsoft.Data.Sqlite,
CommunityToolkit.Mvvm, H.NotifyIcon.WinUI, Velopack, ClosedXML, PDFsharp-MigraDoc 6.2 — todos MIT) são restaurados
automaticamente.

```powershell
# compilar tudo (x64 é a plataforma padrão da solução)
dotnet build ClaudeMonitoring.slnx -p:Platform=x64

# testes
dotnet test tests/ClaudeMonitoring.Core.Tests

# executar
dotnet run --project src/ClaudeMonitoring.App -p:Platform=x64
# ou direto: src\ClaudeMonitoring.App\bin\Debug\net11.0-windows10.0.26100.0\win-x64\ClaudeMonitoring.exe
```

### Releases

As releases são automáticas: atualize o `<Version>` do `Directory.Build.props`, escreva `docs/releases/X.Y.Z.md`,
faça commit e envie a tag `vX.Y.Z` — o GitHub Actions roda os testes, gera o instalador e os pacotes de atualização
e publica a release. Passo a passo em [docs/releases/README.md](docs/releases/README.md). Cada push e PR também
passa pelo [CI](.github/workflows/ci.yml) (build x64 + testes).

Para gerar localmente (requer o CLI do Velopack: `dotnet tool install -g vpk`):

```powershell
./scripts/release.ps1 -Version 0.3.0
```

O script publica o app (Release, win-x64, self-contained) e roda `vpk pack` com o id **`ClaudeMonitoring.App`**
(não use `ClaudeMonitoring`: o Velopack instala em `%LOCALAPPDATA%\<id>` e apaga essa pasta ao desinstalar, e os
dados ficam em `%LOCALAPPDATA%\ClaudeMonitoring`). A saída fica em `releases/X.Y.Z` (ignorada pelo git); uma release
`vX.Y.Z` precisa de **todos** esses arquivos: o `Setup.exe`, o(s) `.nupkg`, `releases.win.json`, `RELEASES`,
`assets.win.json` e o zip portátil — o atualizador precisa deles.

No Visual Studio: abra `ClaudeMonitoring.slnx`, escolha a plataforma **x64**, defina
`ClaudeMonitoring.App` como projeto de inicialização e pressione F5.

O app é "unpackaged" (sem MSIX) e leva o Windows App SDK junto (`WindowsAppSDKSelfContained`); precisa do
runtime do .NET 11 instalado.

### Estrutura

| Projeto | Conteúdo |
| --- | --- |
| `src/ClaudeMonitoring.Core` | Lógica: cliente de uso, autenticação, recomendação, SQLite, horas, notas, alertas |
| `src/ClaudeMonitoring.App` | App WinUI 3 (janela, bandeja, gaveta, contas) |
| `src/ClaudeMonitoring.Hook` | `ClaudeMonitoring.Hook.exe`, comando de hook do Claude Code (opcional) |
| `tests/ClaudeMonitoring.Core.Tests` | Testes xUnit |

## Autenticação

1. **Usar o login do Claude Code (padrão)** — o app lê `%USERPROFILE%\.claude\.credentials.json` (ou a pasta
   configurada para a conta / `CLAUDE_CONFIG_DIR`) a cada atualização. **O app nunca renova esse token**: os
   refresh tokens são rotativos e renovar deslogaria o Claude Code. Se o token expirar, aparece
   "login expirado — abra o Claude Code nessa conta"; basta usar o Claude Code que ele renova sozinho.
   Para uma segunda conta, use outra pasta de configuração do Claude Code e adicione-a em *Contas e login…*.
2. **Entrar pelo navegador (opcional)** — em *Contas e login…*. Usa OAuth 2.0 com PKCE no navegador do sistema
   e um retorno em `http://localhost:<porta>/callback`; se o retorno automático falhar, há o *Login manual…*
   (você cola o código `código#estado`). Os tokens ficam criptografados com DPAPI (usuário atual) e são
   renovados automaticamente; "Sair" apaga os tokens.

> ⚠ **O login pelo navegador não é oficial.** Ele reutiliza o fluxo OAuth público do Claude Code e o endpoint
> de uso `api/oauth/usage`, que não são APIs documentadas. Podem mudar ou parar de funcionar a qualquer momento.

## Rastreamento de horas

- **Transcrições (sempre ativo)**: o app lê `<pasta do Claude Code>\projects\*\*.jsonl` de forma incremental
  (a cada 60 s, só o que mudou). Um "turno" começa num prompt real seu e vai até a última atividade antes do
  próximo prompt; pausas maiores que 5 min dividem o turno. Quando existe a linha `turn_duration`, ela é usada.
  Sessões em paralelo somam. Projetos são agrupados pela raiz do repositório git (worktrees contam como o
  mesmo projeto). Subagentes não são contados à parte.
- **Hooks (opcional, exato e ao vivo)**: *Ativar rastreamento de horas…* no menu da bandeja mostra uma prévia e
  adiciona `ClaudeMonitoring.Hook.exe --account <conta>` aos hooks do `settings.json` de cada pasta do Claude
  Code (com backup `settings.json.bak-claudemonitoring-<epoch>`). O hook só grava uma linha de evento (sem o
  texto dos prompts) em `%LOCALAPPDATA%\ClaudeMonitoring\events\<conta>.jsonl`, não imprime nada e sempre
  sai com código 0. Pausas para pedir permissão/perguntas não contam. *Desativar…* remove somente as entradas
  do Claude Monitoring. Depois de ativar, os hooks valem para as sessões novas do Claude Code.
  O app precisa continuar no mesmo lugar (o caminho do `.exe` fica gravado no hook); se renomear a conta,
  desative e ative de novo.

## Onde ficam os dados

Tudo em `%LOCALAPPDATA%\ClaudeMonitoring\`:

| Arquivo | Conteúdo |
| --- | --- |
| `settings.json` | contas, posição/zoom da janela, preferências |
| `usage.sqlite` | histórico de uso, horas, sessões, projetos, tokens, notas, controle de alertas |
| `sheets.bin` | URL do App da Web + token do Google Sheets (criptografados com DPAPI) |
| `tokens\*.bin` | tokens do login pelo navegador (criptografados com DPAPI) |
| `events\*.jsonl` | eventos dos hooks |
| `backups\usage-*.sqlite` | cópias do `usage.sqlite` (automáticas, manuais e "antes de restaurar") |
| `app.log` | log de diagnóstico (sem segredos) |

Para resetar, feche o app e apague a pasta. Variáveis úteis para desenvolvimento:
`CLAUDE_MONITORING_DATA_DIR` (outra pasta de dados) e `CLAUDE_MONITORING_DEMO=1` (números de exemplo, sem rede).
