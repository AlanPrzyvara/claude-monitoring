<p align="center">
  <img src="docs/icon.png" alt="Ícone do Claude Monitoring" width="128" height="128">
</p>

<h1 align="center">Claude Monitoring</h1>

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

<table>
  <tr>
    <td align="center" valign="top"><img src="docs/screenshots/hours.png" alt="Gaveta Horas" width="300"><br><em>Gaveta "Horas": total do período, gráfico por conta e projetos com cor própria.</em></td>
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
  <img src="docs/screenshots/tray.png" alt="Ícone da bandeja em barra escura e clara" width="388">
</p>
<p align="center"><em>Ícone da bandeja: % da sessão na cor do limite e barrinha da semana, legível em barra escura ou clara.</em></p>

<sub>Capturas feitas em modo de demonstração (<code>CLAUDE_MONITORING_DEMO=1</code>) com dados de exemplo.</sub>

## Funcionalidades

- **Janela flutuante** sem bordas, escura e translúcida (acrílico do Windows 11), arrastável de qualquer ponto,
  com cantos arredondados.
  - Um cartão por conta com dois anéis: **Sessão** (`renova em 2h40`) e **Semana** (`renova dom 22:00`).
  - Cores: verde abaixo de 50%, amarelo de 50% a 80%, vermelho acima de 80%.
  - Com mais de uma conta, a **conta recomendada** (a com mais folga) ganha destaque e o selo "recomendada".
  - Sem conexão, os últimos números continuam visíveis (anéis esmaecidos e aviso "sem conexão").
  - Botões no topo: atualizar, configurações, fixar por cima das outras janelas (alfinete) e abrir a gaveta
    de horas e notas. **Ctrl + roda do mouse** muda o zoom (0,8× a 2,5×).
  - Clique no fundo atualiza tudo (no máximo a cada 10 s); clique num cartão atualiza (a cada 5 s).
  - Posição, zoom e fixação são lembrados.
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
- **Notificações** ao chegar em 80% (sessão ou semana), uma vez por janela de uso, sugerindo outra conta com
  folga; e um aviso quando a janela renova.
- **Várias contas** (Claude Code em pastas diferentes e/ou login pelo navegador).
- **Instância única**: abrir o app de novo só traz a janela existente.
- **Iniciar com o Windows** (chave `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`).
- Atualização a cada 150 s em segundo plano (`PeriodicTimer`, sem loops ocupados).

### Gaveta "Horas · Notas"

- **Horas**: períodos Dia / Semana / Mês / Personalizado com navegação ‹ ›, total grande ("5h 47min", e média
  por dia no personalizado), gráfico de barras empilhadas por conta (por hora no dia, por dia nos demais) com
  dica ao passar o mouse; no dia, clique em colunas para somar a seleção; nas outras vistas, clique numa barra
  para abrir aquele dia. Legenda clicável filtra contas; filtro por projeto; lista de projetos com total, que
  expande para as sessões (título, início, duração). A dica do projeto mostra tokens (entrada/saída/cache).
  Cada projeto tem **sua própria cor** (estável, escolhida de uma paleta); ao expandir o projeto dá para trocar
  a cor (amostras ou seletor de cor) ou *restaurar padrão*. As cores ficam salvas no banco.
- **Notas**: checklist contínuo. Enter cria linha, Backspace em linha vazia apaga, ↑/↓ navegam.
  Linha terminando em `:` vira título de grupo, linha começando com `-` é nota livre, o resto é item com
  caixa de seleção. Na virada do dia o dia anterior é guardado (se foi editado) e os itens marcados somem.
  ‹ › mostram o histórico (somente leitura).

## Como compilar e executar

Requisitos: Windows 10 1809+ / Windows 11, **.NET SDK 11**, e (opcional) Visual Studio 2026 com a carga de
trabalho de desenvolvimento para desktop/WinUI. Os pacotes NuGet (Windows App SDK 2.7, Microsoft.Data.Sqlite,
CommunityToolkit.Mvvm, H.NotifyIcon.WinUI) são restaurados automaticamente.

```powershell
# compilar tudo (x64 é a plataforma padrão da solução)
dotnet build ClaudeMonitoring.slnx -p:Platform=x64

# testes
dotnet test tests/ClaudeMonitoring.Core.Tests

# executar
dotnet run --project src/ClaudeMonitoring.App -p:Platform=x64
# ou direto: src\ClaudeMonitoring.App\bin\Debug\net11.0-windows10.0.26100.0\win-x64\ClaudeMonitoring.exe
```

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
| `tokens\*.bin` | tokens do login pelo navegador (criptografados com DPAPI) |
| `events\*.jsonl` | eventos dos hooks |
| `app.log` | log de diagnóstico (sem segredos) |

Para resetar, feche o app e apague a pasta. Variáveis úteis para desenvolvimento:
`CLAUDE_MONITORING_DATA_DIR` (outra pasta de dados) e `CLAUDE_MONITORING_DEMO=1` (números de exemplo, sem rede).
