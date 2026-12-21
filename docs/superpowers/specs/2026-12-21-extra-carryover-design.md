# Limite mensal de extras: exportar até o limite, marcar o que ficou de fora e enviar para o próximo mês

## Por quê
A empresa aceita no máximo um número fixo de horas extras **por mês** (hoje 40h), somando todas as categorias
(Extra, Extra noturno, Extra FDS, Extra noturno FDS). O usuário exporta as extras que cabem no limite, lança à mão o que
sobrou no mês seguinte e precisa saber, no app, o que ficou de fora e poder mandar essas notas para o mês seguinte sem
perder o tipo de cada uma.

## Decidido com o usuário
- **Limite configurável**, por mês, padrão 40:00, soma de todas as categorias de extra.
- **Opção A — modo seleção na própria Planilha** (Painel › Planilha, visão por mês). Escolher
  **Exportar › Apenas extras do mês** entra no modo seleção: uma coluna de caixas nas linhas de extra, já
  **pré-marcadas até o limite**, e uma barra com `Selecionadas 38:00 de 40:00`, `Exportar PDF`, `Exportar XLSX`,
  `Enviar selecionadas para o próximo mês`, `Selecionar não exportadas` e `Cancelar`. A exportação leva só as marcadas.
- **Amarelo**: depois de uma exportação de extras do mês, as linhas de extra desse mês que não entraram na **última**
  exportação ficam amarelas. Mês sem exportação de extras: nada amarelo.
- **Enviar para o próximo mês**: as notas selecionadas vão para o **dia 01 do mês seguinte**, com a data real no começo
  do texto: `27/12/2026 [ONBOARDING] Teste da valid`. O tipo (Extra / noturno / FDS) é mantido.
- **A data real decide o FDS**: quando o texto começa com `dd/mm/aaaa`, essa data define se o extra é FDS. Regra do
  usuário: sempre vale o dia em que a tarefa foi realizada.
- **Novo filtro de tipo "Extras (todos os tipos)"** na listagem da Planilha.

## Calls do Claude (o usuário pode corrigir)
- Pré-seleção: em ordem de data, marca cada nota que ainda cabe no limite e pula as que não cabem (continua tentando as
  menores seguintes). Notas inteiras, sem dividir. Notas sem duração não contam e não são pré-marcadas.
- "Última exportação" é por mês e é gravada no banco (tabela nova, migração v6): cada exportação de extras de um mês
  substitui o registro anterior daquele mês.
- O prefixo vai depois do marcador `-` de nota livre (`- 27/12/2026 nota`) e nunca é repetido se a nota já tem um.
- No Google Sheets a nota enviada é uma edição comum (data + texto): a linha fica na aba onde está.

## Abordagens consideradas
- **A. Caixas na própria Planilha** (escolhida): o usuário vê o amarelo, seleciona e envia no mesmo lugar.
- B. Diálogo separado de exportação: mais simples, mas duplica a lista e afasta o envio do amarelo.
- (Anterior, descartada) Botão que move o excedente automaticamente, dividindo a nota: o usuário prefere decidir o que vai.

## Fora do escopo
- Mover linhas entre abas no Google Sheets; limites por categoria; limite semanal.
