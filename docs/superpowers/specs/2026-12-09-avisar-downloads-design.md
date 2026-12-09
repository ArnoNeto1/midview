# Avisar o professor quando o aluno baixa um arquivo (Design)

Data: 2026-12-09
Status: aprovado pelo professor em 2026-12-09

Decidido com o professor: o aviso vem do professor perguntando (não do aluno
chamando o professor); aviso no canto + selo no quadro + lista do dia; opção
"todos / só programas / não avisar"; sem apagar o arquivo pelo Midview; sem
celulares e tablets por ora; "site desconhecido" aceito nas janelas privadas.
Decisões de quem desenhou estão marcadas como tal no texto.

## Por quê

O professor quer saber, na hora, quando um aluno baixa algo no computador do
laboratório (um jogo, um instalador, qualquer arquivo), sem precisar olhar tela
por tela. Hoje o Midview só bloqueia downloads ("Travar downloads" no Painel do
laboratório) ou os leva para a Pasta da turma durante a aula; não avisa nada.

## O que o professor vê

1. **Aviso no canto da tela** (canto inferior direito, por cima das outras
   janelas, mesmo com o Midview minimizado), por alguns segundos:

   ```
   ⬇ ALUNO-12 baixou jogo-online.exe
     de site-de-jogos.com · na Área de Trabalho · 14:32
     [Ver a tela]  [Ver todos os downloads]
   ```

   Vários downloads seguidos da mesma máquina viram um aviso só
   ("ALUNO-12 baixou 3 arquivos"). Avisos de máquinas diferentes empilham,
   no máximo 3 na tela; o resto fica só na lista.
2. **Selo no quadro da máquina** na grade: "⬇ 1", "⬇ 2"... até o professor
   abrir a lista de downloads.
3. **Lista "Downloads da aula"**, aberta pelo aviso ou por um botão do quadro
   (botão direito > "Downloads..."): máquina, arquivo, tamanho, site, pasta e
   hora, o mais novo em cima. Programas e compactados (`.exe`, `.msi`, `.bat`,
   `.cmd`, `.zip`, `.rar`, `.7z`, `.apk`) aparecem destacados. Da lista dá
   para "Ver a tela" da máquina. A lista guarda o dia de hoje; ao abrir o
   Midview no dia seguinte, começa vazia.
4. **Opção** em Máquinas da sala > Avançado: "Avisar de downloads" com
   "Todos os arquivos" (padrão), "Só programas e compactados" ou "Não avisar".
   "Só programas" muda o aviso e o selo; a lista continua mostrando tudo.

## Objetivos e não-objetivos

- Objetivo: perceber download feito pelo navegador em qualquer pasta do PC
  do aluno, com o site de origem, e avisar o professor em poucos segundos.
- Objetivo: funcionar com mais de um professor e com o IP do professor mudando.
- Objetivo: download feito com o Midview do professor fechado aparece na lista
  (sem aviso piscando) quando ele abre, se for do mesmo dia.
- Não-objetivo (por ora): celulares e tablets; apagar o arquivo pelo Midview;
  bloquear o download (já existe "Travar downloads").
- Anti-objetivo: deixar o PC do aluno lento, ou encher o professor de avisos
  por arquivos que não foram baixados (pendrive, arquivos do Word, cache do
  navegador, atualizações do Windows).

## Como perceber o download (no aluno)

Os navegadores (Chrome, Edge, Firefox) gravam em cada arquivo baixado a
"marca da internet": o fluxo alternativo `:Zone.Identifier` com `ZoneId=3` e,
quase sempre, `HostUrl=` / `ReferrerUrl=`. É isso que identifica um download,
em qualquer pasta.

### Abordagens consideradas

| | Como | Pega | Custo |
|---|---|---|---|
| **A (escolhida)** | Agent (SYSTEM) lê o diário de mudanças do NTFS (USN) dos volumes fixos e reage a registros de fluxo alternativo criado/alterado (`USN_REASON_NAMED_DATA_*` / `STREAM_CHANGE`); abre o arquivo pelo ID e lê o `Zone.Identifier` | Qualquer pasta de qualquer disco NTFS fixo | Código Win32 novo (DeviceIoControl); leve no PC: lê só o que mudou |
| B | FileSystemWatcher recursivo na pasta do perfil do aluno + leitura do `Zone.Identifier` | Só dentro do perfil (Área de Trabalho, Downloads, Documentos...) | Simples; perde eventos se o buffer estoura; não vê `C:\` fora do perfil |
| C | Ler o histórico de downloads dos navegadores (bancos SQLite) | Só navegadores conhecidos, com atraso | Frágil a cada versão do navegador |

A é a única que cumpre "em qualquer lugar". B pode servir de reserva se o USN
estiver desligado num volume (o Agent avisa no log e usa B no perfil do aluno).

### Regras de filtro (no Agent)

- Só conta arquivo com `ZoneId=3` ou `4` (Internet / sites não confiáveis).
- Ignora: arquivos temporários de download (`.crdownload`, `.part`,
  `.partial`, `.tmp`, `.download`), pastas de cache dos navegadores
  (`AppData\Local\...\Cache`, `INetCache`), `C:\Windows`,
  `C:\ProgramData\Midview`, e arquivos do próprio Midview (Pasta da turma
  recebida do professor, "Arquivos do professor").
- Um mesmo arquivo (mesmo ID de arquivo) é avisado uma vez só, mesmo que o
  navegador reescreva a marca ou renomeie depois.
- Só o download original conta (decisão de quem desenhou): a marca também
  passa para cópias, para os arquivos extraídos de um `.zip` baixado (o
  Explorer grava `ZoneId=3` neles, com `ReferrerUrl` apontando para o zip
  local) e para o arquivo que o Word regrava ao salvar. Por isso: marca cujo
  `HostUrl`/`ReferrerUrl` é um caminho local (`file:` ou `C:\...`) não conta;
  e, no mesmo dia, um arquivo com o mesmo `HostUrl`, nome e tamanho de um já
  avisado também não (cópia ou regravação). Sem `HostUrl` nenhum (janela
  anônima, ver abaixo), vale só a regra do ID de arquivo.
- Registra: nome, pasta (caminho completo, e um nome amigável quando for
  Área de Trabalho, Downloads, Documentos ou a Pasta da turma), tamanho, site
  (host de `HostUrl`, ou de `ReferrerUrl` se não houver), hora, e o usuário
  do Windows logado.

### Guarda dos eventos (no Agent)

O Agent mantém os downloads do dia numa fila numerada (número crescente por
máquina), guardada em `%ProgramData%\Midview\downloads.json` para sobreviver a
reinício do serviço ou do PC. Guarda só o dia atual e no máximo 500 eventos.

### Janela anônima e Modo visitante

Nas janelas privadas (Modo anônimo e Modo visitante do Chrome, que o Painel
do laboratório pode forçar; janela privada do Firefox), o navegador
provavelmente grava só `ZoneId=3`, sem `HostUrl` nem `ReferrerUrl` (a
confirmar numa máquina). O professor aceitou (2026-12-09): nesses casos o
aviso e a lista dizem **"site desconhecido"**; arquivo, pasta e hora
continuam. Nenhuma outra fonte para o site nesta versão.

## Como o aviso chega ao professor

O professor é quem abre a conversa (o aluno nunca se conecta ao professor):

- Mensagem nova `WatchDownloads` para o Agent (porta 28900), numa conexão
  mantida aberta, no molde de `HoldSwitchUserBlock` / `SwitchUserBlockKeeper`:
  o professor manda o último número que já viu; o Agent responde com os
  eventos depois dele e depois envia cada novo evento assim que acontece,
  mais um "estou vivo" periódico. Caiu a conexão, o professor reconecta e
  pede de novo a partir do último número: nada se perde.
- Cada professor tem a sua conexão; o Agent atende todos.
- Agent antigo responde o `CommandAck [0]` de sempre: o professor entende
  "esta máquina não avisa downloads" e tenta de novo depois de alguns minutos
  (como `SwitchUserBlockKeeper` faz).

## No professor

- Um "vigia de downloads" por máquina, iniciado junto com o `ThumbnailPoller`.
- Os eventos do dia ficam num arquivo do professor (`MasterData.Folder`) com o
  último número visto de cada máquina, para não avisar de novo ao reabrir.
- Aviso no canto: janela WPF própria, pequena, sem borda, no tema do Midview,
  `Topmost`, sem roubar o foco, no canto da área de trabalho do monitor do
  Midview; some sozinha em 8 s (fica enquanto o mouse está em cima).
- Selo no quadro: nova propriedade no `MachineTile`, no mesmo lugar dos selos
  de bloqueio; zera ao abrir a lista.
- Opção: novo campo em `grid-view.json` (`GridViewFile`) e um cartão em
  Máquinas da sala > Avançado.

## Privacidade

Isso mostra ao professor o que o aluno baixa e de que site. O texto de
privacidade do site e do README ganha uma linha, como já existe para a tela.

## O que fica para quem constrói

Nomes de classes e mensagens, o formato exato do payload, o intervalo do
"estou vivo", detalhes do USN (journal desligado, volume não-NTFS, estouro do
journal), e os textos finais das janelas (seguindo o tom do programa).
