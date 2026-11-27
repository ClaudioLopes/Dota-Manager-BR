# Dota Manager — Documento de Design e Especificação Técnica

Nov 26, 2026 · @Claudio

## 1. Visão geral

Dota Manager é um jogo de navegador, gratuito e sem fins comerciais, em que o jogador é o manager de uma organização de Dota 2 no cenário competitivo. Os heróis e o meta são os reais, puxados da API gratuita do OpenDota a cada patch. Os jogadores, times e torneios são fictícios, inspirados em arquétipos do cenário pro.

**Pilares de design** (toda feature nova precisa servir a pelo menos um):

1. **O meta é real e vivo.** A força dos heróis, sinergias e counters vem de dados reais e muda com o patch. Um jogador que só sabe jogar herói fraco perde valor.
2. **Toda decisão tem custo.** Treinar cansa, interferir no draft irrita o capitão, contratar estrela estoura o orçamento. Sem botão grátis.
3. **Derrota explicável.** Depois de toda partida o jogador consegue entender por que perdeu: draft, execução, fadiga ou diferença de nível. Aleatoriedade existe, mas nunca é a explicação principal.
4. **Sessão curta, progresso longo.** Uma semana de jogo se resolve em 5 a 10 minutos de navegador.

**Escopo do MVP (v0.1):** modo carreira single-player; 6 regiões com liga de 8 times cada (o jogador controla 1 time, o resto é IA); qualificatório regional e The International ao fim de cada temporada; mercado de jogadores livres; treino semanal; draft Captain's Mode com heróis reais; partida simulada em texto em 3 fases; finanças básicas (salário, prêmio, patrocínio único).

**Objetivo final:** vencer o The International. Ele é o topo da carreira, mas não a meta de toda temporada: a diretoria define uma meta por temporada conforme o prestígio do time (seção 2).

**Fora do MVP:** multiplayer, Majors no meio da temporada, segunda divisão jogável, staff além do coach, itens detalhados, visualização gráfica do mapa, scrims, empréstimo de jogadores, base de fãs.

**Premissas fixas:** projeto hobby, sem monetização; nomes e ícones de heróis da Valve usados como projeto de fã; nenhum nome, apelido ou imagem de jogador profissional real.

## 2. Ciclo de jogo

O tempo avança em semanas. Cada semana tem uma fase de gestão, com o jogador no controle, e uma fase de resolução, com o motor rodando. O diagrama no fim desta seção mostra o loop.

**Temporada (MVP):** 1 temporada = 28 semanas de jogo, terminando no The International.

| Semanas | Fase | O que acontece |
| --- | --- | --- |
| 1–2 | Pré-temporada | Janela de transferências aberta, treino sem partidas oficiais |
| 3–9 | Liga regional, turno | 7 rodadas, 1 série BO3 por semana; vitórias dão pontos de circuito |
| 10 | Janela de meio de temporada | Transferências abertas, sem partidas |
| 11–17 | Liga regional, returno | Mais 7 rodadas BO3 |
| 18–19 | Playoffs regionais | Top 4: semifinal BO3, final BO5; vale pontos de circuito em dobro |
| 20–21 | Qualificatório do TI | Campeão regional e o 1º em pontos de circuito global já estão classificados; os demais 2º–5º de cada região disputam 1 vaga por região (dupla eliminação, BO3) |
| 22–25 | The International | 16 times; fase suíça BO3 (5 rodadas) e playoffs com 8 times em dupla eliminação BO3, final BO5 |
| 26–28 | Off-season | Renovação de contratos, aposentadorias, novos talentos, rebaixamento, sync de patch se houver |

**Vagas do TI (16):** 6 campeões regionais + 4 convites pelos maiores pontos de circuito entre os não classificados + 6 vencedores dos qualificatórios regionais.

**Meta da temporada (diretoria):** sorteada pela faixa de prestígio, e é ela que move a confiança da diretoria.

| Prestígio | Meta típica |
| --- | --- |
| 0–29 | Não ser rebaixado |
| 30–49 | Top 4 da liga regional |
| 50–69 | Classificar para o TI |
| 70–84 | Top 8 no TI |
| 85–100 | Vencer o TI |

Isso evita o principal problema de ter o TI como única meta: são 16 times disputando 1 título, então até um time favorito perde na maioria das temporadas. Se toda temporada sem título contasse como fracasso, o jogador seria demitido por azar.

**Semana típica, em ordem de execução:**

1. **Inbox:** eventos da semana (proposta de contrato, jogador insatisfeito, patrocinador, patch novo).
2. **Gestão:** mercado, contratos, escalação (5 titulares + até 2 reservas).
3. **Plano de treino:** distribuir 10 slots de treino da semana (seção 5).
4. **Preparação do adversário:** relatório de scouting com os heróis mais jogados e banidos pelo rival. Opcional, custa 1 slot de treino.
5. **Instruções de draft:** nível de interferência, bans prioritários, estilo (seção 6).
6. **Avançar semana:** o motor resolve treino, depois as partidas da rodada, depois finanças e moral.
7. **Relatório pós-jogo:** placar, draft, linha do tempo da partida, motivo principal da vitória ou derrota.

**Regra de ouro do avanço:** tudo que o jogador decide acontece antes de "avançar semana". Durante a resolução não há input, exceto no draft ao vivo, se ele escolher conduzir (seção 6).

**Condições de fim:** não há fim fixo. O manager é demitido se a diretoria (um score de confiança de 0 a 100) chegar a 0. A confiança cai com resultado abaixo da meta da temporada e com caixa negativo por 4 semanas seguidas.

```mermaid
flowchart LR
  A[1. Inbox<br/>eventos, patch, propostas] --> B[2. Gestão<br/>mercado, contratos, elenco]
  B --> C[3. Treino<br/>10 slots: evoluir x fadiga]
  C --> D[4. Draft e scouting<br/>interferência e bans]
  D --> E[5. Avançar semana<br/>treino, partidas, finanças]
  E --> F[6. Relatório<br/>placar e fator decisivo]
  F -->|próxima semana| A
```

Os passos 1 a 4 são do jogador; o passo 5 é do motor e roda sem interrupção.

## 3. Dados do meta (OpenDota)

O meta do jogo é um snapshot calculado a partir da API pública do OpenDota (base `https://api.opendota.com/api`). Um job sincroniza, calcula e grava um `MetaSnapshot` por patch. O jogo nunca chama a API durante a partida: só lê o snapshot do banco.

**Limites da API:** o plano gratuito tem limite por minuto (cerca de 60 chamadas) e um teto mensal. Uma sincronização completa deve caber em menos de 300 chamadas, com 1 chamada por segundo e retry com backoff. Uma `api_key` opcional pode ser passada na query string para limites maiores. Confirme os valores atuais na documentação oficial antes de implementar.

**Endpoints usados:**

| Endpoint | Para quê | Campos usados |
| --- | --- | --- |
| `GET /heroStats` | Força base de cada herói | `id`, `localized_name`, `primary_attr`, `attack_type`, `roles`, `img`, `icon`, `pro_pick`, `pro_win`, `pro_ban`, `7_pick`, `7_win`, `8_pick`, `8_win` |
| `GET /heroes/{id}/matchups` | Counters (herói A contra B) | `hero_id`, `games_played`, `wins` |
| `GET /explorer?sql=` | Sinergia (A e B no mesmo time) e distribuição de posições 1–5 | SQL sobre as tabelas `matches` e `player_matches` (partidas pro) |
| `GET /heroes/{id}/itemPopularity` | Build típica por fase, usada só na narração | `start_game_items`, `early_game_items`, `mid_game_items`, `late_game_items` |
| `GET /constants/patch` | Detectar patch novo | `name`, `date` |
| `GET /constants/heroes`, `/constants/items` | Nomes, imagens e IDs | — |

Imagem do herói: prefixar o campo `img` com `https://cdn.cloudflare.steamstatic.com`.

### 3.1 Força do herói (HeroPower)

A amostra pro é pequena e barulhenta, então o cálculo mistura três sinais e encolhe o winrate pro em direção a 50%.

```latex
\text{WR}_{pro} = \frac{pro\_win + 20}{pro\_pick + 40}
```

```latex
\text{Presença} = \frac{pro\_pick + pro\_ban}{N_{partidas\,pro}}, \quad N_{partidas\,pro} = \frac{\sum pro\_pick}{10}
```

```latex
\text{WR}_{high} = \frac{7\_win + 8\_win}{7\_pick + 8\_pick}
```

```latex
\text{MetaScore} = 0{,}45\,z(\text{Presença}) + 0{,}35\,z(\text{WR}_{pro}) + 0{,}20\,z(\text{WR}_{high})
```

`z()` é o z-score entre todos os heróis do snapshot. O valor usado no motor é `HeroPower = clamp(50 + 12 × MetaScore, 20, 90)`. O tier exibido sai do percentil do MetaScore: S (top 8%), A (8–25%), B (25–60%), C (60–85%), D (resto).

### 3.2 Counters

Para cada par (A, B), o `matchups` de A dá jogos e vitórias contra B. A vantagem é o quanto A vai melhor contra B do que o esperado pela força base dos dois, em log-odds:

```latex
\text{Counter}(A,B) = \text{logit}\left(\frac{wins + 10}{games + 20}\right) - \left(\text{logit}(\text{WR}_A) - \text{logit}(\text{WR}_B)\right)
```

Pares com menos de 15 jogos ficam com `Counter = 0`. Guardar só valores com |Counter| ≥ 0,05 para manter a tabela pequena.

### 3.3 Sinergia

Via `explorer`, contar jogos e vitórias de cada par de heróis no mesmo time, nas partidas pro do patch atual. A fórmula é a mesma do counter, trocando a subtração pela soma da força esperada dos dois. Se o explorer falhar ou estiver lento, o fallback é uma sinergia heurística por tags de role (por exemplo Initiator + Nuker = +0,03).

### 3.4 Posições 1–5 por herói

O OpenDota não entrega a posição pronta. Derivar via `explorer`: em cada partida pro, ordenar os 5 jogadores do time por patrimônio (ou GPM) e chamar o maior de pos 1, e assim por diante; pos 2 = quem jogou na lane do meio. O resultado é uma distribuição por herói (ex.: Lion 4: 55%, 5: 43%). Um herói é viável numa posição se tiver ≥ 15% de presença nela.

### 3.5 Sincronização e patch

1. Job diário consulta `/constants/patch`.
2. Patch novo: sincronização completa, gravada como snapshot novo. Dentro do jogo, o patch novo entra na próxima off-season ou janela, nunca no meio de uma série.
3. Mesmo patch: atualização leve semanal só de `heroStats`, já que os números mudam conforme o patch amadurece.
4. No começo de um patch a amostra pro é pequena. Misturar com o snapshot anterior com peso proporcional: peso do patch novo = min(1, partidas pro do patch / 400). Usar contagem de partidas e não dias, porque o ritmo de torneios varia (o 7.42 saiu em 18/11/2026 e o 7.42a em 24/11).
5. Ao aplicar um patch, o jogo gera uma notícia no inbox ("Patch 7.xx: Lion subiu de B para S") com os 5 heróis que mais subiram e os 5 que mais caíram.

**Modo offline:** o repositório inclui um `seed-meta.json` com um snapshot pronto. Assim o jogo roda sem rede e os testes ficam determinísticos.

## 4. Jogadores fictícios

Cada jogador tem 12 atributos de 1 a 20, uma posição principal, um hero pool com domínio por herói e uma personalidade. Nenhum nome, nick, foto ou biografia de pro real: os jogadores são gerados a partir de arquétipos inspirados em estilos conhecidos do cenário.

### 4.1 Atributos (1–20)

| Grupo | Atributo | O que afeta no motor |
| --- | --- | --- |
| Mecânico | Last hit | Farm na fase de lanes (GPM) |
| Mecânico | Mecânica | Execução em lutas, heróis de alta complexidade |
| Mecânico | Posicionamento | Mortes evitáveis em lutas |
| Mecânico | Reação | Sobreviver a ganks, saves |
| Tático | Laning | Ganhar ou perder a lane |
| Tático | Leitura de mapa | Rotações, evitar ganks, visão |
| Tático | Tomada de decisão | Objetivos, Roshan, quando lutar |
| Tático | Draft IQ | Qualidade do draft da IA quando o capitão decide |
| Mental | Comunicação | Coordenação do time (soma no Teamplay) |
| Mental | Liderança | Só relevante no capitão; reduz tilt do time |
| Mental | Compostura | Desempenho em partida decisiva e quando atrás no placar |
| Mental | Consistência | Variância de desempenho jogo a jogo |

Além dos 12 atributos: **Potencial** (1–20, escondido, só estimado pelo scouting), **Idade** (16–32), **Moral** (0–100), **Fadiga** (0–100) e **Forma** (−5 a +5, média móvel das últimas 5 partidas).

**Overall por posição:** média ponderada dos atributos, com pesos diferentes por posição. Exemplo: pos 1 dá peso alto a Last hit, Mecânica e Posicionamento; pos 5, a Leitura de mapa, Comunicação e Reação. Os pesos ficam em `position-weights.json` para balancear sem recompilar.

### 4.2 Hero pool

- Cada jogador tem 6 a 15 heróis no pool, com **Domínio** de 0 a 100 por herói.
- Só entram no pool heróis viáveis na posição do jogador (seção 3.4).
- Herói fora do pool pode ser jogado com domínio efetivo 25.
- Domínio cai 1 ponto por semana sem jogar ou treinar o herói, até um piso de 40 para heróis já dominados (≥ 70).
- **Herói assinatura:** 1 por jogador, com domínio mínimo de 85 e bônus de +3 no desempenho. Alvo de ban do adversário.

### 4.3 Personalidade

Cada jogador tem 2 traços de uma lista fixa. Eles são visíveis e geram eventos no inbox.

| Traço | Efeito |
| --- | --- |
| Ego alto | +2 Mecânica em herói assinatura; moral cai forte se for reserva |
| Profissional | Ganho de treino +15%; fadiga sobe 10% mais devagar |
| Tilter | Compostura −3 quando o time está perdendo |
| Líder nato | Liderança efetiva +3 se for capitão |
| Teimoso | Recusa jogar herói fora do pool; moral cai se for forçado no draft |
| Versátil | Aprende herói novo 50% mais rápido |
| Mercenário | Aceita proposta pelo dinheiro; lealdade baixa |
| Mentor | Jogadores com menos de 20 anos no time ganham +10% de treino |

### 4.4 Arquétipos para geração

A geração usa arquétipos inspirados em estilos do cenário, nunca em uma pessoa específica. Cada arquétipo define faixas de atributo, tipo de herói preferido (filtrado pelos `roles` do OpenDota) e traços prováveis.

| Arquétipo | Posição | Perfil |
| --- | --- | --- |
| Carry farmador | 1 | Last hit alto, prefere heróis de late game, decisão conservadora |
| Carry agressivo | 1 | Mecânica e laning altos, heróis de tempo, posicionamento arriscado |
| Mid playmaker | 2 | Mecânica e leitura de mapa altas, heróis que rotacionam |
| Mid tanque de lane | 2 | Laning alto, heróis de lane forte, pouca rotação |
| Offlaner iniciador | 3 | Decisão e comunicação altas, heróis Initiator/Durable |
| Suporte roamer | 4 | Leitura de mapa e reação altas, heróis de gank |
| Suporte de save | 5 | Reação e posicionamento altos, heróis de save |
| Capitão cerebral | 4 ou 5 | Draft IQ e liderança 15+, mecânica mediana |
| Prodígio | qualquer | 16–18 anos, atributos 8–12, potencial 16–20 |
| Veterano | qualquer | 27+ anos, decisão e compostura altas, mecânica em queda |

**Nomes:** nick gerado por combinação de sílabas e palavras de uma lista curada (ex.: "Vortek", "kaizo", "Mirrow"), validado contra uma lista de nicks de pros reais (via `GET /proPlayers` do OpenDota) para rejeitar coincidências. Nome civil e nacionalidade gerados por região.

### 4.5 Evolução por idade

| Idade | Atributos mecânicos | Atributos táticos e mentais |
| --- | --- | --- |
| 16–21 | Crescem rápido até o potencial | Crescem devagar |
| 22–26 | Pico, crescimento lento | Crescem |
| 27–29 | Estáveis | Pico |
| 30+ | Caem 0,5 a 1 por temporada | Estáveis |

Aposentadoria: chance anual de 10% aos 28, +10 pontos percentuais por ano a partir daí, ou certa se o overall cair abaixo de 8.

## 5. Treino e evolução

Toda semana o manager distribui 10 slots de treino. Mais slots em uma área significam mais ganho nela e mais fadiga. O descanso é um slot também. A tensão central é entre evoluir rápido e chegar cansado no jogo.

### 5.1 Tipos de treino

| Treino | Alvo | Atributos ou efeito | Fadiga por slot |
| --- | --- | --- | --- |
| Last hit e mecânica | Individual | Last hit, Mecânica | +6 |
| Laning 1v1 | Individual | Laning, Reação | +6 |
| Replay review | Time | Leitura de mapa, Tomada de decisão | +3 |
| Teamfight drills | Time | Posicionamento, Comunicação, +Teamplay | +7 |
| Pool de herói | Individual, herói escolhido | Domínio +6 a +10 no herói | +4 |
| Estratégia de draft | Time | Draft IQ do capitão; +Familiaridade com o meta | +2 |
| Scrim (fase 2) | Time | Ganho pequeno em tudo, revela atributos do rival | +8 |
| Descanso | Time ou individual | Fadiga −15, Moral +3 | — |

### 5.2 Fórmula de ganho

O ganho é calculado por atributo a cada semana, com resultado fracionário acumulado (o atributo exibido é o valor arredondado para baixo).

```latex
\Delta = 0{,}12 \times slots \times f_{idade} \times f_{potencial} \times f_{coach} \times f_{fadiga} \times f_{tra\c{c}o}
```

- `f_idade`: 1,4 até 21 anos; 1,0 de 22 a 26; 0,6 de 27 a 29; 0,3 com 30+.
- `f_potencial`: `(potencial − atributo) / 10`, limitado entre 0 e 1. No teto do potencial, o ganho é zero.
- `f_coach`: `0,8 + coach.qualidade / 50` (coach de 1 a 20).
- `f_fadiga`: 1,0 abaixo de 50 de fadiga; 0,7 de 50 a 74; 0,4 com 75 ou mais.
- `f_traço`: Profissional 1,15; Mentor no elenco 1,10 para jogadores com menos de 20 anos.

### 5.3 Fadiga e moral

- **Fadiga** cai 10 por semana naturalmente e sobe com treino e partidas (+5 por jogo de uma série).
- Em partida, cada 10 pontos de fadiga acima de 40 tiram 2% do desempenho efetivo. Com fadiga ≥ 85, há chance de 15% por semana de burnout: 2 semanas fora e moral −20.
- **Moral** varia com resultado (+5 vitória, −5 derrota), tempo de jogo, salário comparado ao do elenco e interferência no draft (seção 6).
- Moral abaixo de 30 gera pedido de transferência. Abaixo de 15, o jogador recusa renovar.

### 5.4 Teamplay e familiaridade

Dois valores de time, de 0 a 100, que os três grupos de atributos não capturam:

- **Teamplay:** sobe com semanas jogando juntos e com Teamfight drills. Cada troca de titular derruba 15 pontos. Peso alto no motor, então rodar o elenco toda semana é um erro.
- **Familiaridade com o meta:** cai para 40 em cada patch novo e sobe com Estratégia de draft e partidas jogadas. Times com familiaridade alta tiram mais do HeroPower dos heróis do meta.

### 5.5 Scouting do potencial

O potencial real é escondido. O jogador vê uma faixa (ex.: 12–18) que estreita conforme o scout observa o jogador por mais semanas. Isso cria risco real na contratação de jovens.

## 6. Draft

O draft segue o Captain's Mode real, com heróis reais e força vinda do meta. Quem decide cada pick é o capitão (IA), e o manager escolhe o quanto interfere. Interferir melhora o draft se o manager for bom, mas tem custo na moral.

### 6.1 Ordem de picks e bans

A ordem fica em `draft-order.json`, nunca no código, porque a Valve muda as regras de draft em patches grandes. O patch atual é o 7.42 (18/11/2026), com hotfix 7.42a em 24/11. A última mudança no Captain's Mode foi no 7.40, que alterou a 1ª e a 3ª fase de bans e manteve a ordem dos picks ([fonte](https://esports.ru/dota-2/news/v-dota-2-v-patche-7-40-izmenili-poryadok-banov-v-captains-mode/)). Nas notas do 7.42 não achei mudança de draft.

Sequência (F = time do first pick, S = second pick). A fase 2 não está confirmada: vem do 7.34 e deve ser conferida na Liquipedia.

| Fase | Ação | Ordem | Status |
| --- | --- | --- | --- |
| 1 | 7 bans | F, F, S, S, F, S, S | Confirmado (7.40) |
| 1 | 2 picks | F, S | Confirmar |
| 2 | 3 bans | F, F, S | Confirmar |
| 2 | 6 picks | S, F, F, S, S, F | Confirmar |
| 3 | 4 bans | F, S, F, S | Confirmado (7.40) |
| 3 | 2 picks | F, S | Confirmar |

Total: 7 bans e 5 picks por time (F 3+2+2 bans, S 4+1+2).

Formato do arquivo: lista de passos `{ "team": "A"|"B", "action": "ban"|"pick" }`, mais `firstPick` decidido por sorteio no jogo 1 da série e pelo perdedor do jogo anterior nos seguintes. O lado do mapa (Radiant/Dire) é cosmético no MVP.

### 6.2 Níveis de interferência

| Nível | Como funciona | Efeito na moral do capitão |
| --- | --- | --- |
| Livre | O capitão decide tudo | +1 por série |
| Diretrizes | O manager define até 3 bans prioritários e um estilo (luta, push, late game, pick-off); o capitão segue quando possível | 0 |
| Ao vivo | O manager faz cada pick e ban; a IA sugere as 3 melhores opções | −2 por jogo; −4 se o capitão tiver o traço Teimoso ou Líder nato |

Se o manager perder 3 jogos seguidos no modo ao vivo, o capitão gera um evento no inbox pedindo autonomia. Recusar custa −10 de moral para ele.

### 6.3 Avaliação de um draft (usada pela IA e pelo motor)

Para cada time, o valor do draft é:

```latex
DraftScore = \sum_{i=1}^{5} HP_i^{ef} + 100 \times \left(\sum Sinergia + \sum Counter_{vs\,inimigo}\right) + Composi\c{c}\tilde{a}o
```

- `HP_ef` = HeroPower × (0,5 + Domínio/200) × (0,8 + FamiliaridadeMeta/500), usando o domínio do jogador que vai jogar o herói.
- Sinergia: soma dos 10 pares do próprio time. Counter: soma dos 25 pares contra o time inimigo.
- **Composição** (bônus ou penalidade fixos): sem herói com role Initiator, −8; sem Disabler, −6; três ou mais heróis sem role Carry nem Nuker, −5; dano 100% físico ou 100% mágico, −4; herói jogado fora de posição viável, −10 por herói.

### 6.4 IA de draft (capitão)

Em cada passo, a IA gera candidatos e escolhe com ruído proporcional ao Draft IQ do capitão:

1. **Ban:** pontuar heróis do inimigo por presença no pool dele × HeroPower, com peso extra para heróis assinatura (usa o scouting, se feito).
2. **Pick:** para cada herói disponível e cada jogador ainda sem herói, calcular o ganho marginal no DraftScore. Picks cedo pesam mais HeroPower e flexibilidade (herói viável em 2+ posições); picks tarde pesam mais counter.
3. **Escolha:** ordenar os candidatos. Com Draft IQ 20, escolhe o 1º; com Draft IQ 10, sorteia entre os 4 primeiros com pesos 50/25/15/10; com Draft IQ 5, entre os 6 primeiros.
4. O capitão respeita as diretrizes do manager se o candidato estiver no top 5. Fora disso, ignora.

O limite de tempo para a IA é de 200 ms por passo, então pré-calcular as matrizes de counter e sinergia do snapshot em memória.

### 6.5 Tela de draft ao vivo

Mostra os 10 slots, os bans, o tier de cada herói disponível (filtro por posição), o domínio de cada jogador no herói selecionado, as 3 sugestões da IA com motivo ("counter de Faceless Void: +4%") e uma barra comparando o DraftScore dos dois times. Sem cronômetro no MVP.

## 7. Motor de simulação da partida

O motor simula uma partida como uma sequência de eventos em 3 fases, mantendo estado de ouro, XP, torres, Roshan e momentum. Cada evento é resolvido por uma disputa entre duas forças com uma curva logística. Ele é determinístico dado um seed, para permitir replays, testes e debug. Este é o componente mais importante do jogo: implementar e calibrar antes de qualquer tela bonita.

### 7.1 Estado da partida

`MatchState`: minuto atual; ouro e XP por jogador; diferença de patrimônio (NW) entre os times; torres (11 por time), barracks (6 por time), Aegis (dono, expiração); placar de kills; buyback disponível por jogador; momentum (−1 a +1); log de eventos.

### 7.2 Curva de potência do herói

Cada herói tem um multiplicador por fase (early, mid, late). Fonte preferida: winrate pro do herói por faixa de duração via `explorer` (< 25 min, 25–40, > 40), normalizado em torno de 1,0. Fallback por roles: Carry 0,85 / 1,0 / 1,2; Pusher 1,15 / 1,05 / 0,85; Nuker 1,1 / 1,05 / 0,9; Support 1,05 / 1,0 / 0,95.

### 7.3 Rating efetivo do jogador no evento

```latex
R = Atr_{evento} \times \frac{HP^{ef}}{50} \times Curva_{fase} \times (1 - Penalidade_{fadiga}) \times (1 + 0{,}02 \times Forma) + \epsilon
```

- `Atr_evento`: média dos atributos relevantes para o tipo de evento (tabela 7.5), escala 1–20.
- `ε`: ruído normal com desvio `(21 − Consistência) × 0,15`.
- Compostura: em jogo decisivo (jogo 3 de BO3, jogos 4 e 5 de BO5) ou com o time atrás mais de 8k de NW, somar `(Compostura − 10) × 0,1` ao `Atr_evento`.

### 7.4 Força do time e resolução de uma disputa

```latex
S = \sum_{j \in envolvidos} R_j \times (1 + 0{,}003 \times Teamplay) \times (1 + 0{,}04 \times \frac{\Delta NW}{1000})^{\pm} + Draft_{b\hat{o}nus}
```

```latex
P(A\ vence) = \frac{1}{1 + e^{-(S_A - S_B)/k}}, \quad k = 6
```

A vantagem de NW tem teto de ±30% para manter comebacks possíveis. `Draft_bônus` = (DraftScore próprio − DraftScore inimigo) × 0,05, só nos eventos de luta. O valor de `k` é o principal botão de calibração (seção 7.8).

### 7.5 Fases e eventos

| Fase | Minutos | Eventos | Atributos usados |
| --- | --- | --- | --- |
| Laning | 0–12 | 3 duelos de lane (safe: 1+5 vs 3+4; mid: 2 vs 2; off: 3+4 vs 1+5), 1 a 3 tentativas de gank do pos 4, runas do mid | Laning, Last hit, Reação (alvo do gank), Leitura de mapa (roamer) |
| Mid game | 12–30 | 5 a 9 eventos: luta em time, pick-off, push de torre, Roshan, smoke gank | Mecânica, Posicionamento, Comunicação, Tomada de decisão |
| Late game | 30+ | Lutas decisivas, tentativa de high ground, Roshan com Aegis, buyback | Tomada de decisão, Compostura, Posicionamento |

**Laning:** cada duelo gera um ganho de ouro e XP proporcional a `P(vence) − 0,5`, de até ±1.500 de ouro por lane aos 12 minutos. Lane perdida por mais de 0,25 de margem tem 50% de chance de perder a T1.

**Escolha do próximo evento (mid e late):** pesos por estilo do time e estado. Exemplos: time na frente em NW → mais push e Roshan; estilo "pick-off" → mais smoke gank; time de late game atrás → mais farm (evento "farm seguro", que reduz o déficit de NW sem luta). Intervalo entre eventos: 2 a 5 minutos de jogo.

**Luta em time:** o vencedor mata de 1 a 5 heróis (distribuição pela margem da vitória); o perdedor mata de 0 a 2. Os mortos são sorteados com peso inverso ao Posicionamento. Uma vitória com 3 ou mais kills dá um objetivo (torre ou Roshan) e +0,2 de momentum.

**Fim de jogo:** o time precisa derrubar pelo menos 1 barracks e depois o Ancient. Uma tentativa de high ground com chance abaixo de 45% é adiada pela IA, a menos que a Tomada de decisão do capitão seja baixa (forma de "throw"). Duração-alvo: média de 38 minutos, de 22 a 65.

### 7.6 Narração

Cada evento gera 1 ou 2 linhas em PT-BR a partir de templates com variáveis (herói, nick, minuto, item da build típica). Exemplo: "\[23:41\] Smoke da Vortex Gaming pega o Invoker (Mirrow) sozinho no jungle. Dire ganha 2 kills e a T2 do meio." Ter 5 a 10 variantes por tipo de evento para não repetir.

### 7.7 Explicação da derrota (pilar 3)

Durante a partida, registrar o quanto cada fator moveu a chance de vitória: draft, lanes, lutas, fadiga, compostura, sorte (ruído). No pós-jogo, mostrar o fator com maior impacto e uma frase. Exemplo: "Fator decisivo: draft. Vocês ficaram sem iniciador contra uma comp de push (−11% de chance de vitória)".

### 7.8 Calibração

Criar um harness `SimRunner` que roda 10.000 partidas entre times sintéticos e confere estas metas:

| Cenário | Meta de winrate do time A |
| --- | --- |
| Times idênticos | 50% ± 2 |
| A com overall médio +2 | 62–68% |
| A com overall médio +5 | 78–85% |
| Mesmos jogadores, A com draft tier S e B com tier C | 60–66% |
| A com fadiga média de 80 | 38–44% |
| Duração média | 34–42 minutos |

Rodar o harness no CI a cada mudança no motor. Se uma meta quebrar, o build falha.

Os valores desta tabela são provisórios. Assim que o DataLab rodar (seção 11), duração e demais estatísticas da partida passam a vir de `calibration-targets.json`, medido em campeonatos reais.

## 8. Gestão

A gestão fecha o ciclo: o dinheiro vem de prêmios e patrocínio, vai para salários e staff, e limita quem você pode contratar. Moeda única no jogo: dólar fictício (US$).

### 8.1 Mercado de jogadores

- **Valor de mercado:** `base × (overall/10)^3 × f_idade × f_meta`, em que `f_meta` = 0,8 a 1,2 conforme o HeroPower médio do hero pool do jogador no patch atual. Patch novo muda o valor de mercado: esse é o efeito do pilar 1.
- **Agentes livres:** contratação direta, só com proposta de salário e duração.
- **Jogadores com contrato:** proposta ao time dono (taxa de transferência). A IA aceita se a oferta for ≥ 110% do valor, ou ≥ 90% se o jogador estiver insatisfeito.
- **Aceite do jogador:** pontua salário (vs. o atual), força do time, tempo de jogo prometido (titular ou reserva) e traços (Mercenário pesa só salário).
- **Janelas:** só nas semanas 1–2, 10 e 14–16 (seção 2). Agentes livres podem ser contratados a qualquer momento.
- **Elenco:** mínimo de 5 e máximo de 7 jogadores.

### 8.2 Contratos

Campos: salário semanal, duração (1 a 3 temporadas), multa rescisória, papel prometido (titular ou reserva) e bônus por título. Rescindir custa 50% dos salários restantes. Quebrar a promessa de titular por 3 semanas derruba a moral em −15.

### 8.3 Finanças (por semana)

| Entrada | Valor-base no MVP |
| --- | --- |
| Patrocínio principal | US$ 8.000 a 30.000 por semana, conforme o prestígio do time |
| Prêmio da liga regional | 1º US$ 200 mil, 2º US$ 100 mil, 3º–4º US$ 50 mil, 5º–8º US$ 10 mil |
| Prêmio do The International | 1º US$ 1,5 milhão, 2º US$ 600 mil, 3º US$ 350 mil, 4º US$ 250 mil, 5º–8º US$ 120 mil, 9º–16º US$ 50 mil (valores fictícios) |
| Venda de jogadores | Taxa de transferência |

| Saída | Valor-base no MVP |
| --- | --- |
| Salários | US$ 1.000 a 15.000 por jogador por semana |
| Coach | US$ 1.500 a 8.000 por semana |
| Bootcamp (opcional, fase 2) | US$ 20.000 por semana; zera a fadiga de viagem e dá +20% de ganho de treino |

O caixa inicial depende da dificuldade: US$ 150 mil (difícil), 300 mil (normal) ou 600 mil (fácil). Caixa negativo por 4 semanas derruba a confiança da diretoria em −20 (seção 2).

### 8.4 Staff

No MVP, só o **coach**, com 3 atributos de 1 a 20: Qualidade de treino (entra no `f_coach`), Draft (sugestões melhores no draft ao vivo) e Gestão de pessoas (reduz em 30% a perda de moral por interferência no draft). Na fase 2: analista (scouting e relatório de adversário), psicólogo (fadiga e tilt) e scout (estreita a faixa de potencial mais rápido).

### 8.5 Prestígio e patrocínio

O **prestígio** do time vai de 0 a 100 e sobe com vitórias e títulos. Ele define o patrocínio, a atratividade para jogadores e a meta da diretoria. Patrocinadores entram no inbox com contratos de 1 temporada e uma meta (ex.: "top 4" ou "vencer 5 jogos seguidos") que paga bônus.

### 8.6 Torneios e times da IA

- **Regiões (MVP):** 6 regiões inspiradas nas reais (Europa Ocidental, Europa Oriental, China, Sudeste Asiático, América do Norte, América do Sul), cada uma com 8 times e liga em turno e returno. O jogador escolhe a região ao criar a carreira.
- **Partidas de outras regiões:** rodam no mesmo motor, mas sem narração nem log detalhado, para manter o avanço de semana abaixo de 2 s (cerca de 24 séries por semana).
- **Rebaixamento:** o último de cada região troca de lugar com um time gerado da segunda divisão.
- **The International:** usa o nome real (projeto de fã, mesma premissa dos heróis). Tela própria com chaveamento, e o campeão ganha o Aegis no histórico do time e do manager. Ser campeão dá +25 de prestígio; chegar ao top 8 dá +8.
- **Fase 2:** Majors no meio da temporada valendo pontos de circuito, e segunda divisão jogável.
- **Times da IA** seguem a mesma lógica do jogador: compram quando um titular tem overall abaixo da média da liga, vendem quando o caixa fica negativo e treinam com um plano fixo por perfil (equilibrado, agressivo ou focado em draft).
- **Força das regiões:** cada região tem um modificador de geração de talento (ex.: Europa Ocidental e China com overall médio mais alto) para que o TI não seja um sorteio entre regiões equivalentes.
- Nomes de times e organizações são gerados e fictícios, sem reproduzir marcas reais (Team Liquid, OG, etc.).

## 9. Arquitetura técnica

A stack é toda .NET: ASP.NET Core Web API, front em Blazor WebAssembly, EF Core com SQLite no MVP e deploy no Fly.io. O motor de simulação é uma biblioteca pura, sem I/O, para ser testável e rodar igual no servidor, no CI e no harness de calibração.

```mermaid
flowchart TD
  Web[DotaManager.Web<br/>Blazor WebAssembly] -->|HTTP/JSON| Api[DotaManager.Api<br/>REST e autenticação]
  Api --> App[Application<br/>casos de uso da semana]
  Api --> Infra[Infrastructure<br/>EF Core e MetaSyncJob]
  App --> Sim[Simulation<br/>motor e IA, sem I/O]
  App --> Dom[Domain<br/>entidades e regras]
  Infra --> Meta[Meta<br/>cálculo do snapshot]
  Infra --> DB[(SQLite<br/>volume no Fly.io)]
  Meta -->|HTTPS, 1 req/s| OD[[OpenDota API]]
```

A Simulation só enxerga o Domain e um snapshot do meta já carregado em memória, então roda igual no servidor, no CI e no SimRunner.

### 9.1 Solução (.NET 10)

| Projeto | Responsabilidade | Depende de |
| --- | --- | --- |
| `DotaManager.Domain` | Entidades, enums, regras de negócio puras (contrato, moral, finanças) | — |
| `DotaManager.Simulation` | Draft AI, motor de partida, treino, geração de jogadores; RNG com seed | Domain |
| `DotaManager.Meta` | Cliente OpenDota, cálculo do MetaSnapshot (seção 3) | Domain |
| `DotaManager.Application` | Casos de uso: `AdvanceWeek`, `MakeOffer`, `SetTrainingPlan`, `SubmitDraftAction` | Domain, Simulation |
| `DotaManager.Infrastructure` | EF Core, repositórios, jobs (`BackgroundService`) | Application, Meta |
| `DotaManager.Api` | Endpoints REST, autenticação | Application, Infrastructure |
| `DotaManager.Web` | Blazor WebAssembly | Api (via HTTP) |
| `DotaManager.SimRunner` | Console de calibração (seção 7.8) | Simulation |
| `DotaManager.Tests` | xUnit: unidade, motor, calibração rápida | todos |

### 9.2 Modelo de dados (tabelas principais)

- `MetaSnapshot` (Id, Patch, CreatedAt, Source) → `HeroMeta` (HeroId, Name, ImgUrl, Roles, PrimaryAttr, HeroPower, Tier, CurveEarly/Mid/Late, PositionDistribution JSON) → `HeroPair` (HeroA, HeroB, Synergy, Counter).
- `Career` (Id, UserId, Seed, CurrentSeason, CurrentWeek, Difficulty, MetaSnapshotId, BoardConfidence).
- `Team` (Id, CareerId, Name, Tag, IsHuman, Cash, Prestige, Teamplay, MetaFamiliarity, AiProfile).
- `Player` (Id, CareerId, TeamId nulável, Nick, Age, Position, 12 atributos, Potential, Morale, Fatigue, Form, Traits) → `PlayerHero` (PlayerId, HeroId, Mastery, IsSignature).
- `Contract`, `Staff`, `TrainingPlan` (TeamId, Week, Slots JSON).
- `Region (Id, Name, TalentModifier), Tournament (Id, Season, Type: Liga/Playoff/Qualificatório/TI, RegionId nulável, Format), CircuitPoints (TeamId, Season, Points), Fixture (TournamentId, Season, Week, HomeTeam, AwayTeam, BestOf, Stage)` → `Match` (FixtureId, GameNumber, Seed, Winner, DurationMin, DraftLog JSON, EventLog JSON, KeyFactor).
- `InboxMessage`, `Transfer`, `FinanceEntry`.

Cada carreira copia o `MetaSnapshotId` vigente. Um patch novo só entra quando a carreira chega a uma janela (seção 3.5), então salvar o jogo nunca quebra no meio de uma temporada.

### 9.3 API (REST, prefixo `/api/careers/{careerId}`)

| Método e rota | O que faz |
| --- | --- |
| `POST /api/careers` | Cria carreira (dificuldade, nome do time); gera liga e jogadores |
| `GET /dashboard` | Semana, caixa, próximo adversário, inbox não lido |
| `GET /players?free=true&position=2` | Mercado com filtros |
| `POST /offers` | Proposta de contrato ou transferência |
| `PUT /training` | Plano de treino da semana |
| `PUT /draft-instructions` | Nível de interferência, bans prioritários, estilo |
| `POST /advance` | Avança a semana; retorna resumo |
| `GET /draft/{matchId}` e `POST /draft/{matchId}/action` | Draft ao vivo, passo a passo |
| `GET /matches/{id}` | Relatório completo: draft, eventos, fator decisivo |
| `GET /api/meta/heroes` | Tier list do snapshot vigente |

### 9.4 Jobs e operação

- `MetaSyncJob` (`BackgroundService`): diário às 05:00 UTC; respeita o rate limit com `Polly` (retry exponencial, 1 requisição por segundo).
- A resolução de uma semana roda síncrona no `POST /advance`: alvo de menos de 2 s para 4 séries BO3.
- Deploy: 1 máquina pequena no Fly.io com volume persistente para o SQLite e backup diário do arquivo. Migrar para Postgres só se surgir o multiplayer.
- Autenticação no MVP: ASP.NET Core Identity com e-mail e senha, ou nenhuma, rodando local.

## 10. Roadmap e instruções para o Claude Code

A ordem de construção é de dentro para fora: primeiro o meta e o motor, testados sem interface; a tela vem por último. Cada fase só termina quando o critério de saída dela passa.

### 10.1 Fases

1. **Fase 0 — Fundação.** Solução com os projetos, CI rodando os testes, `seed-meta.json` gerado a partir do OpenDota.
   - Saída: `dotnet test` verde; o seed tem todos os heróis com HeroPower, tier e curva.
2. **Fase 1 — Meta.** Cliente OpenDota, cálculo de HeroPower, counters, sinergia, posições; `MetaSyncJob`.
   - Saída: tier list gerada bate de forma razoável com a percepção do meta atual (revisão manual sua); testes com respostas da API gravadas.
3. **Fase 1.5 — Dados reais.** `DotaManager.DataLab`: download de partidas de campeonatos premium, `calibration-targets.json`, `draft-priors-{patch}.json`, `team-styles.json` (seção 11).
   - Saída: os três arquivos gerados com pelo menos 300 partidas; os números conferidos manualmente contra algumas partidas conhecidas.
4. **Fase 2 — Motor.** Geração de jogadores, IA de draft com priors reais, simulação de partida, narração, fator decisivo, `SimRunner`, backtest.
   - Saída: o `SimRunner` passa nas metas de `calibration-targets.json`; o backtest acerta entre 52% e 62%; 20 partidas lidas por você parecem Dota.
5. **Fase 3 — Carreira.** Calendário, regiões, liga, TI, treino, fadiga, moral, mercado, contratos, finanças, IA dos times.
   - Saída: simular 3 temporadas seguidas sem intervenção, sem exceção, com economia estável (nenhum time da IA falido ou com caixa infinito).
6. **Fase 4 — API e front.** Endpoints da seção 9.3 e telas: dashboard, elenco, mercado, treino, draft ao vivo, relatório da partida, tabela, chaveamento do TI.
   - Saída: uma temporada inteira jogável no navegador, até a final do TI.
7. **Fase 5 — Deploy e polimento.** Fly.io, backup, balanceamento com base nas suas partidas.

Depois do MVP, em ordem de valor: scrims e analista; segunda divisão e torneio internacional; multiplayer assíncrono (liga entre amigos, uma rodada por dia).

### 10.2 Como usar este documento no Claude Code

1. Exporte este doc em Markdown e salve na raiz do repositório como `docs/DESIGN.md`.
2. Crie um `CLAUDE.md` na raiz com o conteúdo abaixo.
3. Peça uma fase por vez, nunca "faça o jogo todo". Revise e rode os testes antes de passar para a próxima.

Conteúdo sugerido para o `CLAUDE.md`:

```markdown
# Dota Manager

Jogo de navegador de gestão de equipe de Dota 2. Especificação completa em docs/DESIGN.md: leia a seção relevante antes de implementar qualquer coisa.

## Regras
- .NET 10, C#, nullable habilitado, warnings como erro.
- DotaManager.Simulation não faz I/O: nada de HttpClient, DbContext, DateTime.Now ou Random sem seed.
- Toda aleatoriedade passa por IRandomSource com seed explícito.
- Constantes de balanceamento ficam em arquivos JSON em /data (position-weights.json, draft-order.json, balance.json), nunca hard-coded.
- Nenhum nome real de jogador profissional ou time real. Heróis reais via MetaSnapshot.
- Mudou o motor: rode o SimRunner e confira as metas da seção 7.8 antes de dar a tarefa por concluída.
- Testes xUnit para toda regra nova. Nomes de testes em português são aceitos.

## Comandos
- dotnet build
- dotnet test
- dotnet run --project src/DotaManager.SimRunner -- --matches 10000
```

Primeiro prompt sugerido: "Leia docs/DESIGN.md. Implemente a Fase 0 e a Fase 1 da seção 10.1. Antes de codar, me mostre o plano e as decisões em aberto."

### 10.3 Decisões em aberto

- Front em Blazor WebAssembly ou React? Blazor mantém tudo em C#; React tem mais bibliotecas de UI.
- O draft ao vivo deve ter cronômetro (mais tensão) ou não (mais acessível)?
- Pesos e constantes deste documento são chutes iniciais. Ajuste depois da Fase 2 com base no `SimRunner`, não antes.

## 11. Calibração com campeonatos reais

Partidas pro reais servem para três coisas: tirar as metas de calibração do motor (no lugar dos chutes da seção 7.8), treinar a IA de draft com o comportamento real dos capitães e fazer backtest do motor contra resultados conhecidos. Tudo roda offline, em uma ferramenta separada, e gera arquivos JSON versionados por patch. Times e jogadores reais nunca aparecem dentro do jogo.

### 11.1 Ferramenta e dados

Novo projeto `DotaManager.DataLab` (console), fora do deploy. Ele baixa, guarda o JSON bruto em `data/real-matches/{patch}/` e calcula os arquivos derivados.

| Endpoint | Para quê | Campos usados |
| --- | --- | --- |
| `GET /leagues` | Escolher campeonatos | `leagueid`, `name`, `tier` (usar só `premium` e `professional`) |
| `GET /leagues/{id}/matches` | Lista de partidas de um campeonato | `match_id`, `start_time` |
| `GET /proMatches` | Partidas pro recentes, paginadas por `less_than_match_id` | `match_id`, `leagueid`, `radiant_win`, `duration` |
| `GET /matches/{id}` | Detalhe da partida | `picks_bans` (`is_pick`, `hero_id`, `team`, `order`), `duration`, `radiant_win`, `radiant_score`, `dire_score`, `radiant_gold_adv` (por minuto, só em partidas analisadas), `objectives`, `players` (`kills`, `deaths`, `gold_per_min`, `lane_role`) |
| `GET /teams/{id}/matches` | Perfil de estilo de um time real | `duration`, `radiant_win`, `opposing_team_id` |
| `GET /explorer?sql=` | Alternativa em lote: uma consulta SQL no lugar de centenas de chamadas | Verificar se a tabela `picks_bans` está disponível no explorer |

**Volume:** de 300 a 1.000 partidas por patch. A 1 requisição por segundo, 1.000 partidas levam cerca de 17 minutos. Patch recente com poucas partidas (caso do 7.42 agora): usar o patch anterior completo e misturar conforme a regra da seção 3.5.

### 11.2 Metas do motor (calibration-targets.json)

O DataLab mede estas estatísticas e grava em `data/calibration-targets.json`. O `SimRunner` passa a comparar o motor com elas, com tolerância definida no próprio arquivo.

| Métrica | Como calcular | O que calibra no motor |
| --- | --- | --- |
| Duração (média, p10, p90) | `duration` | Intervalo entre eventos e regra de high ground (7.5) |
| Kills por partida (média e desvio) | `radiant_score + dire_score` | Kills por luta em time |
| NW aos 10 minutos (distribuição) | `radiant_gold_adv[10]` | Ganho máximo por lane (hoje ±1.500) |
| Taxa de virada | P(vitória \| 10k+ atrás aos 20 min) | Teto da vantagem de NW (hoje ±30%) |
| Winrate do first pick | `picks_bans` + `radiant_win` | Vantagem estrutural da ordem do draft |
| Primeiro Roshan (minuto médio) | `objectives` | Peso do evento Roshan no mid game |
| Partidas que terminam antes de 25 min | `duration` | Curva de potência early e eventos de push |

### 11.3 IA de draft treinada com drafts reais

A partir dos `picks_bans` do patch, calcular para cada herói:

- frequência de ban na fase 1, na fase 2 e na fase 3;
- frequência de pick em cada fase (pick cedo = prioridade; pick tardio = counter-pick);
- taxa de first pick (o primeiro pick do draft).

Gravar em `data/draft-priors-{patch}.json`. A IA (seção 6.4) passa a pontuar cada candidato assim:

```latex
Score = \Delta DraftScore + \lambda \times \ln(0{,}01 + Freq_{fase}(herói))
```

Com `λ` em torno de 2, a IA fica parecida com um capitão real (banir o que o cenário bane, pegar flex cedo). O `λ` alto deixa todos os drafts iguais; o baixo, pouco realistas. Ajustar no backtest. Capitães com Draft IQ alto usam `λ` menor: seguem menos a manada e exploram mais counters.

### 11.4 Times reais como molde de estilo

Para dar personalidade aos times da IA sem usar marcas reais, o DataLab calcula um perfil de estilo para alguns times reais: duração média, kills por minuto, tamanho do hero pool, frequência de heróis de push e de late game. Esses perfis viram `AiProfile` em `data/team-styles.json`, sem nome nem ID do time de origem. Cada time fictício recebe um perfil sorteado, que define os pesos de escolha de evento (7.5) e o estilo de draft.

### 11.5 Backtest

Para cada partida de um campeonato real:

1. Montar dois times fictícios idênticos (mesmos atributos), porque o jogo não sabe os atributos dos jogadores reais.
2. Aplicar o draft real da partida.
3. Simular 1.000 vezes e registrar a probabilidade prevista do Radiant.
4. Comparar com o resultado real: acerto, Brier score e curva de calibração.

**Meta:** acerto entre 52% e 62%. Com times idênticos, só o draft diferencia os lados, e draft sozinho explica pouco do resultado real. Acima de 65%, o motor está dando peso demais ao draft. Abaixo de 50%, as fórmulas de counter ou sinergia estão invertidas ou quebradas.

Rodar o backtest a cada patch novo e a cada mudança no motor, junto com o `SimRunner`.

## 12. Realismo: o que entra e em que ordem

Realismo aqui quer dizer resultados que um fã de Dota acredita, não quantidade de detalhe. A lista abaixo está em ordem de impacto no realismo por esforço. Detalhe que o jogador não vê nem sente na decisão é custo sem retorno.

| Prioridade | Feature | Por que deixa mais real |
| --- | --- | --- |
| 1 | Motor calibrado com dados reais (seção 11) | Duração, kills e viradas com a cara do cenário pro |
| 2 | Draft da IA com priors reais (11.3) | Bans e first picks iguais aos que o público vê nos campeonatos |
| 3 | Patch real dentro do jogo (seção 3) | O meta muda quando o Dota muda |
| 4 | Roster lock | Elenco travado para o TI a partir do qualificatório; troca só com stand-in e perda de pontos de circuito |
| 5 | Reshuffle pós-TI | Na off-season, times da IA trocam de 1 a 3 jogadores com chance maior quando a campanha foi ruim |
| 6 | Stand-in | Jogador doente, sem visto ou em burnout fica fora; o manager escala um reserva ou um stand-in temporário do mercado |
| 7 | LAN x online | Liga regional online; qualificatório e TI em LAN, onde Compostura pesa o dobro |
| 8 | Bootcamp e viagem | Viagem para o TI dá fadiga; bootcamp antes reduz e soma Teamplay |
| 9 | Narração com builds reais | Itens da build típica do patch (`itemPopularity`) nas linhas de narração |
| 10 | Editor de banco de dados | O jogador renomeia times, jogadores e torneios localmente (ver abaixo) |

**Nomes reais via editor local.** O jogo sai com nomes fictícios. Um editor permite renomear times, jogadores e torneios, salvando um arquivo `names-override.json` só na carreira de quem editou. É o mesmo modelo dos arquivos de nomes reais que a comunidade usa em jogos de futebol: o jogo não distribui nomes reais, mas quem joga pode usar os que quiser. O arquivo nunca entra no repositório nem no deploy público.

## Fontes

- [OpenDota API](https://docs.opendota.com/) — documentação oficial dos endpoints
- [Limites do plano gratuito do OpenDota](https://codeclimate.com/github/vergilet/open_dota_api/README.md/source)
- [Campos do endpoint heroStats](https://anything.notte.cc/marketplace/f146e503-8289-4660-bf2b-773d88fd4d81)
- [Ordem de draft do Captain's Mode no 7.34](https://guildorder.com/hi/games/dota2/guides/draft-theory-and-meta)
- [Mudança no draft do Captain's Mode no 7.40](https://hawk.live/posts/valve-have-finally-impacted-the-dota-2-pro-scene-by-changing-the-draft-rules)
