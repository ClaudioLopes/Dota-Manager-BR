# Dota Manager

Jogo de navegador de gestão de equipe de Dota 2. Especificação completa em docs/DESIGN.md: leia a seção relevante antes de implementar qualquer coisa.

## Regras
- .NET 10, C#, nullable habilitado, warnings como erro (Directory.Build.props).
- DotaManager.Simulation não faz I/O: nada de HttpClient, DbContext, DateTime.Now ou Random sem seed.
- Toda aleatoriedade passa por IRandomSource com seed explícito.
- Constantes de balanceamento ficam em arquivos JSON em /data (position-weights.json, draft-order.json, balance.json), nunca hard-coded.
- Nenhum nome real de jogador profissional ou time real. Heróis reais via MetaSnapshot.
- Mudou o motor: rode o SimRunner e confira as metas da seção 7.8 antes de dar a tarefa por concluída.
- Testes xUnit para toda regra nova. Nomes de testes em português são aceitos.
- OpenDota: o plano gratuito limita ~60 chamadas/minuto. O OpenDotaClient respeita X-Rate-Limit-Remaining-Minute; não faça chamadas à API em testes (use tests/DotaManager.Tests/Fixtures).

## Comandos
- dotnet build
- dotnet test
- dotnet run --project src/DotaManager.SimRunner -c Release -- --matches 10000   (cenários 7.8 + metas reais + backtest; sai com 1 se algo falhar)
- dotnet run --project src/DotaManager.SimRunner -c Release -- --career 3 [--seed 1] [--watch "Nome do Time"]   (critério da Fase 3: N temporadas no piloto automático, economia estável)
- SimRunner: --only scenarios|targets|backtest, --set match.k=45 (muda uma constante só na execução; --set career.ai.x=1 para o career.json), --save-balance (grava o balance com os --set), --sample 20 --out samples.md (partidas narradas para leitura)
- dotnet run --project src/DotaManager.DataLab -- sync-meta   (regera data/seed-meta.json a partir do OpenDota, ~3 min)
- dotnet run --project src/DotaManager.DataLab -- tier-list
- dotnet run --project src/DotaManager.DataLab -- real-data [--offline]   (calibration-targets.json, draft-priors-{patch}.json, team-styles.json; ~10 consultas ao explorer)
- dotnet run --project src/DotaManager.DataLab -- verify --sample 5   (confere o explorer contra GET /matches/{id})
- dotnet run --project src/DotaManager.DataLab -- reserved-nicks   (hashes dos nicks de pros reais em data/reserved-nicks.json; o gerador evita esses nicks)
- dotnet run --project src/DotaManager.Api --urls http://localhost:5199 --Meta:SyncEnabled=false   (o jogo: API + front Blazor na mesma origem; abra http://localhost:5199)

## Estado
- Fases 0 a 5 implementadas. Deploy pronto (Dockerfile, fly.toml, docs/DEPLOY.md), falta o dono rodar `flyctl deploy` na conta dele. Balanceamento com base nas partidas jogadas fica para depois de jogar.
- Escritório do manager (Simulation/Career/ManagerOffice.cs, constantes em career.json "office"): renovação do time humano só no último ano do contrato (aviso na semana 20 e 26); propostas da IA pelos jogadores do humano chegam nas semanas de janela e valem só aquela semana (RNG próprio, não rodam no piloto automático); mercado de coaches por temporada (luvas + rescisão de 4 semanas); 3 patrocínios por temporada (fixo, equilibrado, agressivo), escolha até a semana 2, bônus pago na virada se a meta do contrato foi cumprida; faixa de potencial estreita com Career.ScoutWeeks (elenco, lista de observação de até 5, adversários enfrentados); relatório do adversário (picks e bans guardados no GameSummary) exige 1 slot de Scouting.
- Pôr à venda (IncomingOffers.ListForSale, Career.ForSale, POST sale/{playerId}?list=): na janela, até office.saleMaxOffers times com vaga, caixa e ganho >= saleMinGain propõem entre saleFeeMin e saleFeeMax do valor (RNG próprio por jogador e semana; não repete se já há proposta pendente). Fora da janela, as propostas chegam no Generate da próxima janela.
- Troca (Simulation/Career/Trades.cs, GET trade/quote, POST trade): jogador do humano por jogador da IA na janela; a IA pede valor dele × TransferAcceptRatio − valor do seu × tradeValueFactor (negativo = ela paga); recusa se o recebido fica abaixo de tradeMinGain do melhor dela na posição ou se o salário não cabe. Contratos seguem iguais.
- Aceite em propostas (Offers.ClubPrice / PlayerAccepts, constantes em economy): titular no clube dono custa transferAcceptRatio + starterFeeBonus, quer starterLeavePremium a mais de salário e não aceita ser reserva; prestígio abaixo da referência (clube atual, ou a mediana da liga para agente livre, que conta metade) soma prestigePremiumPer10 a cada 10 pontos, até prestigePremiumMax. Na troca, o jogador que chega avalia com o salário que já tem.
- Partida ao vivo (desvio da "regra de ouro do avanço" da seção 2, pedido do dono): com interferência AoVivo, o fim do draft não simula o jogo; LiveGame.DraftDone liga a partida ao vivo (Web/Pages/LiveMatch.razor, /c/{id}/ao-vivo; API match/live, /advance, /stance, /finish). O jogo é refeito com o mesmo seed a cada consulta com as chamadas (MatchSetup.Orders, StanceOrder vale para eventos depois do minuto), então o que já foi mostrado não muda. Posturas (MatchStance: Equilibrado, Lutar, Objetivos, Farmar) só mudam a frequência dos eventos do próprio lado, não a força; constantes em balance.json match.stances (maxCalls 3, moral do capitão por chamada). Sem chamadas o motor é idêntico (metas do SimRunner intactas). Career.WatchLive (padrão ligado, PUT watch-live, caixa no Painel): a semana pausa em todo jogo do humano mesmo sem draft ao vivo; aí os dois capitães fazem o draft na hora (LiveGame.HumanDrafted = false, sem custo de moral do draft). Placar/ouro dos eventos (MatchEvent.Score/NetWorthDiff) são recontados pelo minuto no BuildResult, porque as kills da fase de rotas são narradas juntas no fim dela.
- Competições (Web/Pages/Competitions.razor, /c/{id}/competicoes): ligas de todas as regiões (+ segunda divisão), playoffs e qualificatório por região, ranking do circuito (GET circuit, com a situação de cada time quanto ao TI).
- Assistir ao vivo (Web/Pages/Watch.razor, /c/{id}/assistir/{reportId}): reprise do draft na ordem (MatchReport.DraftLog) e da partida com relógio, placar e ouro (ReportEvent.KillsR/KillsD/NetWorth, gravados no Narrate do motor). Relatórios antigos não têm esses dados: pulam o draft e mostram o placar só no fim. No draft ao vivo, as escolhas do adversário aparecem uma de cada vez. Inbox: clicar abre a mensagem e marca como lida (POST inbox/{index}/read).
- Treino Scrim (último valor do enum TrainingType): decisão e compostura a meia taxa, teamplay, familiaridade e domínio do herói principal dos titulares. Código de acesso (a chave do navegador) na tela inicial para recuperar carreiras em outro aparelho. Notícia de patch inclui heróis novos e o impacto nos heróis principais do elenco.
- Repositório: github.com/ClaudioLopes/Dota-Manager-BR (branch master).
- CI: .github/workflows/ci.yml roda build, testes, SimRunner --matches 10000 e --career 3 a cada push (backtest pulado: data/real-matches fica fora do git).
- Segunda divisão (SecondDivision.cs): 8 times só na região do humano (Team.Division = 2, torneio SegundaDivisao, fases "D2 Rn"). Na virada o campeão troca com o último da liga regional (humano incluído) e o último da D2 dá lugar a um time novo; nas outras regiões o último segue trocado por time gerado. Meta da diretoria na D2: SubirDeDivisao (Board.Met). Carreira antiga ganha a D2 na virada (Ensure). Novos valores de enum sempre no fim.
- Contas: ASP.NET Core Identity (/api/auth/* via MapIdentityApi, cookie dm-auth), tabelas AspNet* na migration Contas. Dono = "user:{id}" quando logado, senão X-Owner-Key; POST /api/account/claim passa as carreiras da chave para a conta (aí a chave não abre mais). Chaves do cookie em keys/ ao lado do SQLite (no Fly, /data/keys). Sem envio de e-mail: não há recuperação de senha.
- Fase 5: migrations do EF (Persistence/Migrations; banco antigo sem histórico é copiado para *.legacy-*.db e recriado); carreira pertence a uma chave de navegador (cabeçalho X-Owner-Key, gerada no localStorage pelo front); cada carreira guarda MetaSnapshotId e só adota o snapshot mais recente na virada (GameServices.ApplyLatestMeta, com notícia de patch e familiaridade 40); backup diário com VACUUM INTO (Backup:Path, últimos 7); /healthz; job do meta checa também 1 min após subir (a máquina do Fly dorme).
- Nova migration: dotnet-ef migrations add Nome -p src/DotaManager.Infrastructure -s src/DotaManager.Infrastructure -o Persistence/Migrations
- Fase 4: Api serve o Blazor WASM (UseBlazorFrameworkFiles) e os endpoints da seção 9.3 (CareerEndpoints.cs). DTOs em DotaManager.Contracts (o front não referencia o motor).
- Carreira persistida como um documento JSON por linha (tabela Careers, EfCareerStore com cache em memória e trava por carreira), não nas tabelas relacionais da seção 9.2. A tabela é criada com CREATE TABLE IF NOT EXISTS; trocar por migrations do EF no deploy.
- Semana retomável: CareerEngine.AdvanceWeek abre a semana (decisões, treino), joga, e com interferência "AoVivo" pausa no jogo do humano (Career.LiveGame + Career.PendingWeek salvos). ApplyLiveAction aplica a escolha, o capitão adversário responde e, no fim do draft, o jogo é simulado. Cada jogo tem seed próprio (carreira, série, jogo), então a pausa não muda o resultado.
- Teste de aceite da Fase 4: tests/.../Api/FullSeasonApiTests joga uma temporada inteira pela API (com drafts ao vivo) até a final do TI.
- Carreira (Simulation/Career): WorldGenerator, Competition (liga, playoffs, qualificatório, TI suíço + dupla eliminação), SeriesPlayer, WeeklyCare (treino, fadiga, moral), AiManager (escalação, mercado, renovações), OffSeason, Board, CareerEngine.AdvanceWeek. Constantes em data/career.json.
- Application/Career/CareerService: comandos do manager (treino, escalação, draft, propostas, rescisão) validados.
- Economia (decisões da calibração, todas em career.json): curva de salário mais baixa que o "1k–15k" sugere (mediano ~US$ 3,5 mil); teto de folha da IA = patrocínio × 1,05 + (caixa − reserva) / 2 temporadas, limitado a +100% do patrocínio; compras pagas com excesso de caixa têm contrato de 1 temporada; 50% dos prêmios vão para o elenco; time rico melhora o coach, endividado troca por interino; endividado vende com 20% de desconto.
- Economia longa: estável em 12 temporadas (seeds 4–6). A quebra vinha da virada: contratos vencidos contavam como agentes livres, nasciam poucos novatos e quem completava o elenco por último só achava veteranos caros. Newgens garante oferta de baratos (world.cheapFreeAgentSalary) e FillRoster reserva orçamento para as vagas restantes.
- Constantes do motor e do draft: data/balance.json (calibrado). Os padrões no código (BalanceConfig) são os do DESIGN.md; o arquivo é a fonte de verdade.
- Desvios do DESIGN.md decididos na calibração (todos controlados pelo balance.json):
  - HeroPowerWeight: só parte da força do herói entra no rating; com a fórmula pura, um herói tier S valia mais que +5 de atributo.
  - Vantagem de NW entra como termo próprio em logit (NetWorthLogitPer1000), não multiplicando a força: assim k controla "quem joga melhor" e o NW controla as viradas, separadamente.
  - k bem maior que 6, e ganho por lane maior que ±1.500 (as metas reais de ouro aos 10 min pedem isso).
- Counters e sinergias usam como força esperada o winrate do próprio conjunto de dados (matchups ou partidas do explorer), não o WR pro do patch: senão herói forte hoje ficava com counter negativo contra todos.
- Narração tem RNG próprio: ligar/desligar a narração não muda o resultado (há teste para isso).
- Posições 1–5 (seção 3.4) saem do lane_role + GPM dentro da lane (safe: pos 1/5, off: pos 3/4), não do ranking de GPM puro, que trocava carry e offlaner. Teste Seed_HeroiNaoEhViavelEmPosicaoAbsurda guarda os casos óbvios.
- Encaixe na posição (MetaContext.PositionFit) pesa no HP_ef do draft e do motor (PositionFitPenalty); a IA só escolhe herói viável na posição livre, e o prior real é ponderado pelo encaixe.
- Duelo de lane soma os counters entre os heróis que se enfrentam (LaneCounterWeight). Peso maior que ~0,5 infla o backtest, porque os counters saem das mesmas partidas pro (vazamento).
- data/real-matches/ é JSON bruto baixado: fica fora do git (regerar com real-data).
- Virada com 10k+ atrás aos 20 min quase não existe no cenário real (~1%); para calibrar o teto de NW use ComebackRate5kAt20.
