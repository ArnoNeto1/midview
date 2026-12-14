# Várias salas no botão Telas (Design)

Data: 2026-12-14
Status: aprovado pelo professor em 2026-12-14

## Por quê

Um professor tem dois laboratórios e não quer as máquinas dos dois juntas
numa sala só: quer separar na hora de olhar e de mandar comandos. Tudo num
monitor só (não precisa de duas janelas). No programa antigo ele abria o
aplicativo duas vezes; o Midview abre uma vez só e tem uma lista de máquinas.

## O que o professor vê

- **Telas** ganha a lista de salas, com o número de máquinas de cada uma,
  e **"+ Nova sala..."**:

  ```
  Telas ▾
    ● Todas                    ← todos respondem juntos, como hoje
    ○ Laboratório 1 (31)
    ○ Laboratório 2 (24)
    ──────────────
    ○ Só os computadores
    ○ Só os celulares
    ○ Só os tablets
    ──────────────
    + Nova sala...
    Escondidas (0)
  ```

- Escolher uma sala: a grade mostra só as máquinas dela e **a barra de cima
  age só nelas** (Bloquear, Mensagem, Desligar, Abrir site, Pasta da turma...),
  exatamente como hoje com "Só os tablets".
- "Só os computadores / celulares / tablets" continuam e não se combinam com
  sala (decisão de quem desenhou, para ficar simples).
- Sem nenhuma sala criada, nada muda para quem tem um laboratório só.
- **"+ Nova sala..."** pede o nome. Renomear e apagar ficam em
  **Máquinas da sala › Avançado**. Apagar uma sala não tira máquinas do
  Midview: elas voltam a "sem sala".
- **Botão direito** numa máquina (ou em várias selecionadas):
  **"Mover para a sala ›"** com as salas e "Sem sala".
- Uma máquina pareada enquanto uma sala está escolhida no Telas entra nela.
- **Organizar sala**: cada máquina já guarda o seu lugar, então cada sala
  tem o próprio arranjo.
- **Agendar** continua um só para todas as salas (decisão aceita; um por sala
  fica para depois, se pedirem).
- Ao abrir, o Midview volta na última escolha do Telas, como já faz.

## Restrições

- Só o programa do professor muda; alunos, celulares e tablets não precisam
  atualizar.
- Uma lista de máquinas antiga (sem sala) abre como hoje: todas "sem sala".
- Textos em português do Brasil, no tom do programa.

## Abordagens consideradas

| | Como | Por que não / por que sim |
|---|---|---|
| Várias salas com janelas próprias | Cada sala abre em outra janela | Pensado para dois monitores; o professor usa um só. Mais trabalho |
| Abrir o Midview duas vezes | Dois atalhos com dados separados | Cada janela vira outro professor para as máquinas (pareamento, senhas, atualização e portas da rede duplicados) |
| **Salas como filtro do Telas (escolhida, ideia do professor)** | A sala é mais uma opção do filtro que já existe | Reaproveita o filtro, o alcance da barra, o pareamento e as senhas |

## O que fica para quem constrói

Onde guardar a sala de cada máquina (um campo na lista de máquinas) e a lista
de salas (para existir sala vazia), como o filtro atual (`DeviceFilter`,
`GridFilter`, `DeviceSupport.ToolbarReach`, `grid-view.json`) passa a
representar "uma sala", nomes repetidos/vazios, e os textos finais.
