using System.Text.Json;
using DotaManager.Domain.Career;

namespace DotaManager.Simulation.Config;

/// <summary>
/// Constantes da carreira (DESIGN.md seções 2, 5 e 8). O arquivo de verdade é data/career.json;
/// os padrões aqui são os valores do documento.
/// </summary>
public sealed record CareerConfig
{
    public CalendarConfig Calendar { get; init; } = new();
    public WorldConfig World { get; init; } = new();
    public EconomyConfig Economy { get; init; } = new();
    public TrainingConfig Training { get; init; } = new();
    public WellbeingConfig Wellbeing { get; init; } = new();
    public BoardConfig Board { get; init; } = new();
    public AgingConfig Aging { get; init; } = new();
    public AiConfig Ai { get; init; } = new();
    public OfficeConfig Office { get; init; } = new();

    public static CareerConfig FromJson(string json) =>
        JsonSerializer.Deserialize<CareerConfig>(json, BalanceConfig.Json) ?? new CareerConfig();

    public string ToJson() => JsonSerializer.Serialize(this, BalanceConfig.Json);
}

/// <summary>Seção 2: 28 semanas por temporada.</summary>
public sealed record CalendarConfig
{
    public int SeasonWeeks { get; init; } = 28;
    public int[] LeagueFirstHalf { get; init; } = [3, 4, 5, 6, 7, 8, 9];
    public int[] LeagueSecondHalf { get; init; } = [11, 12, 13, 14, 15, 16, 17];
    public int PlayoffSemisWeek { get; init; } = 18;
    public int PlayoffFinalWeek { get; init; } = 19;
    public int[] QualifierWeeks { get; init; } = [20, 21];
    public int[] TiSwissWeeks { get; init; } = [22, 23];
    public int[] TiPlayoffWeeks { get; init; } = [24, 25];
    public int OffSeasonStart { get; init; } = 26;
    /// <summary>Janelas de transferência (seção 8.1) mais a off-season. Agentes livres: qualquer semana.</summary>
    public int[] TransferWindows { get; init; } = [1, 2, 10, 14, 15, 16, 26, 27, 28];
    public int LeagueBestOf { get; init; } = 3;
    public int PlayoffFinalBestOf { get; init; } = 5;
    public int TiFinalBestOf { get; init; } = 5;
}

public sealed record RegionConfig(string Code, string Name, double TalentModifier);

public sealed record WorldConfig
{
    public RegionConfig[] Regions { get; init; } =
    [
        new("WEU", "Europa Ocidental", 0.8),
        new("EEU", "Europa Oriental", 0.5),
        new("CN", "China", 0.8),
        new("SEA", "Sudeste Asiático", 0.0),
        new("NA", "América do Norte", -0.2),
        new("SA", "América do Sul", -0.1),
    ];
    public int TeamsPerRegion { get; init; } = 8;
    public int ReservesPerTeam { get; init; } = 1;
    /// <summary>Agentes livres mantidos por região (repostos na off-season com novos talentos).</summary>
    public int FreeAgentsPerRegion { get; init; } = 14;
    /// <summary>Desvio da força entre times de uma região (em pontos de atributo).</summary>
    public double TeamStrengthSpread { get; init; } = 1.2;
    /// <summary>Times que sobem da segunda divisão (rebaixamento) vêm um pouco mais fracos.</summary>
    public double PromotedTeamShift { get; init; } = -0.8;
    /// <summary>Novos talentos saem com força da região menos isto (crescem com treino e idade).</summary>
    public double NewgenShiftPenalty { get; init; } = 0.7;
    /// <summary>Agente livre "barato" (salário pedido até isto): a virada garante oferta deles para as vagas abertas.</summary>
    public double CheapFreeAgentSalary { get; init; } = 2000;
    /// <summary>Segunda divisão (só na região do time humano): times mais fracos e com menos prestígio.</summary>
    public double SecondDivisionShift { get; init; } = -1.2;
    public double SecondDivisionPrestigeMin { get; init; } = 8;
    public double SecondDivisionPrestigeMax { get; init; } = 25;
    public string[] TeamNameFirst { get; init; } =
        ["Vortex", "Aurora", "Nightfall", "Iron", "Cobalt", "Solar", "Granite", "Neon", "Crimson", "Silent", "Golden", "Frost",
         "Ember", "Obsidian", "Azure", "Storm", "Phantom", "Lunar", "Titan", "Velvet", "Arcane", "Savage", "Northern", "Echo",
         "Radiant", "Hollow", "Wild", "Prism", "Onyx", "Scarlet", "Ivory", "Thunder", "Mystic", "Shadow", "Royal", "Rapid"];
    public string[] TeamNameSecond { get; init; } =
        ["Gaming", "Five", "Esports", "Lotus", "Wolves", "Drift", "Owls", "Tide", "Ravens", "Legion", "Squad", "Collective",
         "Vanguard", "Dynasty", "Syndicate", "Pulse", "Order", "Union", "Club", "Division", "Rogues", "Herons", "Foxes", "Lynx"];
}

public sealed record EconomyConfig
{
    public double StartingCashFacil { get; init; } = 600_000;
    public double StartingCashNormal { get; init; } = 300_000;
    public double StartingCashDificil { get; init; } = 150_000;
    /// <summary>Caixa inicial dos times da IA: base + prestígio × por ponto.</summary>
    public double AiStartingCashBase { get; init; } = 150_000;
    public double AiStartingCashPerPrestige { get; init; } = 6000;
    public double SponsorMin { get; init; } = 8000;
    public double SponsorMax { get; init; } = 30_000;
    /// <summary>Prêmio da liga por colocação final (1º a 8º).</summary>
    public double[] LeaguePrizes { get; init; } = [200_000, 100_000, 50_000, 50_000, 10_000, 10_000, 10_000, 10_000];
    /// <summary>Prêmio do TI por colocação (1º a 16º).</summary>
    public double[] TiPrizes { get; init; } =
        [1_500_000, 600_000, 350_000, 250_000, 120_000, 120_000, 120_000, 120_000,
         50_000, 50_000, 50_000, 50_000, 50_000, 50_000, 50_000, 50_000];
    /// <summary>
    /// Parte do prêmio que vai para os jogadores (bônus por título, seção 8.2). No cenário pro a maior parte
    /// do prêmio é do elenco; sem isso, quem ganha o TI acumula caixa sem limite.
    /// </summary>
    /// <summary>Prêmios da segunda divisão por colocação.</summary>
    public double[] SecondDivisionPrizes { get; init; } = [60_000, 30_000, 15_000, 15_000, 5_000, 5_000, 5_000, 5_000];
    public double PrizeShareToPlayers { get; init; } = 0.5;
    public double CircuitPointsPerSeriesWin { get; init; } = 100;
    public double PlayoffCircuitMultiplier { get; init; } = 2;
    /// <summary>
    /// Salário semanal pedido: base + (overall − offset)^expoente × fator, até o máximo (faixa da seção 8.3:
    /// US$ 1 mil a 15 mil). A curva deixa o jogador mediano (overall ~13) perto de US$ 4 mil e só a estrela no teto,
    /// para a folha caber no patrocínio de US$ 8 a 30 mil.
    /// </summary>
    public double SalaryBase { get; init; } = 1000;
    public double SalaryOffset { get; init; } = 10;
    public double SalaryExponent { get; init; } = 2.2;
    public double SalaryPerOverallSq { get; init; } = 150;
    public double SalaryMax { get; init; } = 15_000;
    public double MercenarySalaryMultiplier { get; init; } = 1.2;
    /// <summary>Valor de mercado: base × (overall/10)³ × f_idade × f_meta (seção 8.1).</summary>
    public double MarketValueBase { get; init; } = 50_000;
    public double CoachSalaryMin { get; init; } = 1500;
    public double CoachSalaryMax { get; init; } = 8000;
    /// <summary>Clube aceita proposta com taxa ≥ este múltiplo do valor (≥ unhappy se o jogador está insatisfeito).</summary>
    public double TransferAcceptRatio { get; init; } = 1.1;
    public double TransferAcceptRatioUnhappy { get; init; } = 0.9;
    /// <summary>Titular no clube dono: a taxa mínima sobe este tanto (1,1 vira 1,3).</summary>
    public double StarterFeeBonus { get; init; } = 0.2;
    /// <summary>Titular no clube atual quer este tanto a mais de salário para sair.</summary>
    public double StarterLeavePremium { get; init; } = 0.1;
    /// <summary>A cada 10 pontos de prestígio a menos que a referência, o jogador quer este tanto a mais (até o máximo).</summary>
    public double PrestigePremiumPer10 { get; init; } = 0.05;
    public double PrestigePremiumMax { get; init; } = 0.3;
    /// <summary>Rescindir custa esta fração dos salários restantes.</summary>
    public double ReleaseCostRatio { get; init; } = 0.5;
    public int RosterMin { get; init; } = 5;
    public int RosterMax { get; init; } = 7;
}

/// <summary>Seção 5: treino e evolução.</summary>
public sealed record TrainingConfig
{
    public double GainPerSlot { get; init; } = 0.12;
    public double AgeFactorUpTo21 { get; init; } = 1.4;
    public double AgeFactor22To26 { get; init; } = 1.0;
    public double AgeFactor27To29 { get; init; } = 0.6;
    public double AgeFactor30Plus { get; init; } = 0.3;
    public double FatigueFactorMid { get; init; } = 0.7;
    public double FatigueFactorHigh { get; init; } = 0.4;
    public double ProfessionalMultiplier { get; init; } = 1.15;
    public double MentorMultiplier { get; init; } = 1.10;
    public double ProfessionalFatigueMultiplier { get; init; } = 0.9;
    /// <summary>Fadiga por slot de cada tipo de treino (seção 5.1).</summary>
    public Dictionary<TrainingType, double> FatiguePerSlot { get; init; } = new()
    {
        [TrainingType.LastHitMecanica] = 6, [TrainingType.Laning] = 6, [TrainingType.ReplayReview] = 3,
        [TrainingType.TeamfightDrills] = 7, [TrainingType.PoolDeHeroi] = 4, [TrainingType.EstrategiaDraft] = 2,
        [TrainingType.Scouting] = 0, [TrainingType.Descanso] = 0, [TrainingType.Scrim] = 5,
    };
    public double RestFatigue { get; init; } = -15;
    public double RestMorale { get; init; } = 3;
    public double MasteryPerSlotMin { get; init; } = 6;
    public double MasteryPerSlotMax { get; init; } = 10;
    public double TeamplayPerDrillSlot { get; init; } = 1.5;
    public double FamiliarityPerDraftSlot { get; init; } = 2.5;
    public double DraftIqPerDraftSlot { get; init; } = 0.12;
    /// <summary>Teamplay sobe com semanas jogando juntos e cai a cada troca de titular (seção 5.4).</summary>
    public double TeamplayPerWeekTogether { get; init; } = 2;
    public double TeamplayPerStarterChange { get; init; } = -15;
    public double FamiliarityPerGame { get; init; } = 1;
    public double FamiliarityOnPatch { get; init; } = 40;
    public double MasteryDecayPerWeek { get; init; } = 1;
    public double MasteryFloor { get; init; } = 40;
    public double MasteryFloorThreshold { get; init; } = 70;
    public double MasteryPerGamePlayed { get; init; } = 2;
    /// <summary>Scrim: treino misto. Ganho de decisão e compostura a uma fração do treino dedicado, um pouco de
    /// teamplay e familiaridade com o meta, e domínio no herói principal de cada titular.</summary>
    public double ScrimGainFactor { get; init; } = 0.5;
    public double ScrimTeamplayPerSlot { get; init; } = 1;
    public double ScrimFamiliarityPerSlot { get; init; } = 1;
    public double ScrimMasteryPerSlot { get; init; } = 3;
}

/// <summary>Seção 5.3: fadiga, moral, forma e burnout.</summary>
public sealed record WellbeingConfig
{
    public double FatigueRecoveryPerWeek { get; init; } = 10;
    public double FatiguePerGame { get; init; } = 5;
    public double BurnoutThreshold { get; init; } = 85;
    public double BurnoutChance { get; init; } = 0.15;
    public int BurnoutWeeks { get; init; } = 2;
    public double BurnoutMorale { get; init; } = -20;
    public double MoraleSeriesWin { get; init; } = 5;
    public double MoraleSeriesLoss { get; init; } = -5;
    public double MoraleReservePerWeek { get; init; } = -2;
    public double MoraleReserveEgo { get; init; } = -5;
    public double MoraleLowSalary { get; init; } = -1;
    /// <summary>Salário abaixo desta fração da média do elenco desanima.</summary>
    public double LowSalaryRatio { get; init; } = 0.7;
    public double MoraleDriftTarget { get; init; } = 70;
    public double MoraleDriftPerWeek { get; init; } = 1;
    public double MoraleBrokenPromise { get; init; } = -15;
    public int BrokenPromiseWeeks { get; init; } = 3;
    public double TransferRequestBelow { get; init; } = 30;
    public double RefuseRenewBelow { get; init; } = 15;
    /// <summary>Forma = média das últimas N partidas, de −5 a +5.</summary>
    public int FormWindow { get; init; } = 5;
}

/// <summary>Seção 2 e 8.5: diretoria e prestígio.</summary>
public sealed record BoardConfig
{
    public double StartConfidence { get; init; } = 60;
    /// <summary>Demitido: quantas propostas de emprego, folga de prestígio acima do time antigo e confiança no time novo.</summary>
    public int JobOffers { get; init; } = 3;
    public double JobOfferPrestigeSlack { get; init; } = 5;
    public double RehireConfidence { get; init; } = 50;
    public double GoalMet { get; init; } = 15;
    public double GoalExceeded { get; init; } = 25;
    public double GoalMissed { get; init; } = -20;
    public int NegativeCashWeeks { get; init; } = 4;
    public double NegativeCashPenalty { get; init; } = -20;
    public double PrestigeSeriesWin { get; init; } = 0.6;
    public double PrestigeSeriesLoss { get; init; } = -0.4;
    public double PrestigeRegionalChampion { get; init; } = 5;
    public double PrestigeTiQualified { get; init; } = 3;
    public double PrestigeTiTop8 { get; init; } = 8;
    public double PrestigeTiChampion { get; init; } = 25;
    /// <summary>Na off-season o prestígio volta esta fração em direção a 40.</summary>
    public double PrestigeRegression { get; init; } = 0.1;
    public double PrestigeRelegated { get; init; } = -8;
    public double PrestigePromoted { get; init; } = 5;
}

/// <summary>Seção 4.5: evolução por idade (por temporada) e aposentadoria.</summary>
public sealed record AgingConfig
{
    public double MechanicalUpTo21 { get; init; } = 1.2;
    public double TacticalUpTo21 { get; init; } = 0.3;
    public double Mechanical22To26 { get; init; } = 0.3;
    public double Tactical22To26 { get; init; } = 0.6;
    public double Mechanical27To29 { get; init; } = 0;
    public double Tactical27To29 { get; init; } = 0.3;
    public double Mechanical30PlusMin { get; init; } = -1;
    public double Mechanical30PlusMax { get; init; } = -0.5;
    public int RetirementStartAge { get; init; } = 28;
    public double RetirementBaseChance { get; init; } = 0.10;
    public double RetirementChancePerYear { get; init; } = 0.10;
    public double RetirementOverallBelow { get; init; } = 8;
}

/// <summary>Seção 8.6: comportamento dos times da IA.</summary>
public sealed record AiConfig
{
    /// <summary>Compra quando um titular está abaixo da média da liga na posição por mais que isto.</summary>
    public double BuyWhenBelowAverage { get; init; } = 0.5;
    /// <summary>Reserva mínima de caixa, em semanas de despesa, antes de comprar.</summary>
    public double CashBufferWeeks { get; init; } = 12;
    /// <summary>Com caixa acima disto (em semanas de despesa), o time gasta para subir de nível.</summary>
    public double RichWeeks { get; init; } = 45;
    /// <summary>Chance de trocar jogadores na off-season, maior quando a campanha foi ruim (seção 12).</summary>
    public double ReshuffleBaseChance { get; init; } = 0.25;
    public double ReshuffleBadSeasonChance { get; init; } = 0.6;
    public int MaxTransfersPerWindowWeek { get; init; } = 1;
    /// <summary>Folha + coach aceitável em relação ao patrocínio semanal (prêmios cobrem a diferença).</summary>
    public double PayrollToSponsor { get; init; } = 1.05;
    /// <summary>Em quantas temporadas o caixa acima (ou abaixo) da reserva entra (ou sai) do teto de folha.</summary>
    public double ExcessSpendSeasons { get; init; } = 2;
    /// <summary>Teto do excesso de caixa no orçamento semanal, como fração do patrocínio.</summary>
    public double MaxExcessShare { get; init; } = 1.0;
    /// <summary>Time com caixa negativo vende por esta fração do valor de mercado.</summary>
    public double DistressedSaleRatio { get; init; } = 0.8;
    /// <summary>Semanas de caixa negativo até a IA trocar o coach por um interino barato.</summary>
    public int CoachCutAfterWeeks { get; init; } = 8;
    /// <summary>Time rico troca por um coach melhor (e mais caro) até esta qualidade.</summary>
    public double CoachUpgradeMaxQuality { get; init; } = 18;
    /// <summary>Acima do teto por esta margem, a IA corta custos na janela.</summary>
    public double OverBudgetMargin { get; init; } = 1.15;
}

/// <summary>
/// Escritório do manager humano: renovação, propostas recebidas, mercado de coaches (8.4), patrocínio com meta (8.5)
/// e scouting (5.5).
/// </summary>
public sealed record OfficeConfig
{
    /// <summary>Semana do aviso de contratos que acabam na temporada (outro aviso na abertura da off-season).</summary>
    public int RenewalWarningWeek { get; init; } = 20;
    /// <summary>Moral a partir da qual o jogador aceita renovar ganhando menos que o salário pedido.</summary>
    public double RenewHappyMorale { get; init; } = 70;
    public double RenewHappyRatio { get; init; } = 0.9;
    /// <summary>Insatisfeito (abaixo de TransferRequestBelow) só fica ganhando mais.</summary>
    public double RenewUnhappyRatio { get; init; } = 1.15;
    public double RenewStarterDiscount { get; init; } = 0.05;

    /// <summary>Chance por semana de janela de chegar uma proposta da IA por um jogador seu.</summary>
    public double IncomingOfferChance { get; init; } = 0.35;
    /// <summary>Chance extra se algum jogador pediu transferência.</summary>
    public double IncomingOfferUnhappyBonus { get; init; } = 0.3;
    /// <summary>Ganho mínimo de overall sobre o titular do comprador naquela posição.</summary>
    public double IncomingOfferMinGain { get; init; } = 0.8;
    public double IncomingOfferFeeMin { get; init; } = 1.0;
    public double IncomingOfferFeeMax { get; init; } = 1.35;
    public double IncomingOfferUnhappyFee { get; init; } = 0.9;
    /// <summary>Jogador posto à venda: aceita interessados um pouco piores que o titular deles (ganho mínimo negativo).</summary>
    public double SaleMinGain { get; init; } = -3;
    public int SaleMaxOffers { get; init; } = 3;
    /// <summary>Quem oferece o jogador recebe menos que numa proposta espontânea (fator sobre o valor de mercado).</summary>
    public double SaleFeeMin { get; init; } = 0.75;
    public double SaleFeeMax { get; init; } = 1.05;
    /// <summary>Troca: o time da IA conta o jogador que recebe por esta fração do valor de mercado.</summary>
    public double TradeValueFactor { get; init; } = 0.9;
    /// <summary>Troca: o jogador recebido não pode ser muito pior que o melhor que o time já tem na posição.</summary>
    public double TradeMinGain { get; init; } = -4;
    /// <summary>Recusar a saída de quem pediu transferência custa moral.</summary>
    public double RejectUnhappyMorale { get; init; } = -8;

    public int CoachMarketSize { get; init; } = 6;
    /// <summary>Contratar coach: luvas de N semanas do salário novo; demitir o atual: N semanas do salário dele.</summary>
    public double CoachSigningWeeks { get; init; } = 4;
    public double CoachSeveranceWeeks { get; init; } = 4;

    /// <summary>Até o fim desta semana o manager escolhe o patrocinador; depois fica o fixo.</summary>
    public int SponsorDeadlineWeek { get; init; } = 2;
    public double SponsorBalancedShare { get; init; } = 0.85;
    public double SponsorAmbitiousShare { get; init; } = 0.7;
    /// <summary>Bônus = (patrocínio fixo − semanal do contrato) × semanas × multiplicador.</summary>
    public double SponsorBalancedBonus { get; init; } = 2.0;
    public double SponsorAmbitiousBonus { get; init; } = 3.0;
    public string[] SponsorNames { get; init; } =
        ["Voltaica Energéticos", "Nébula Periféricos", "Ferrovia Telecom", "Cometa Banco Digital", "Arara Cloud", "Lótus Seguros",
         "Quartzo Hardware", "Maré Bebidas", "Bússola Viagens", "Faísca Delivery", "Granito Cadeiras", "Órbita Internet"];

    /// <summary>Potencial: meia-largura da faixa sem observação, e quantas semanas observadas estreitam 1 ponto.</summary>
    public double ScoutHalfWidth { get; init; } = 3;
    public double ScoutWeeksPerPoint { get; init; } = 4;
    /// <summary>Jogador do próprio elenco conta como já observado por N semanas.</summary>
    public int ScoutOwnBonusWeeks { get; init; } = 8;
    public int ScoutWatchMax { get; init; } = 5;
    public int ScoutReportTopHeroes { get; init; } = 6;
}
