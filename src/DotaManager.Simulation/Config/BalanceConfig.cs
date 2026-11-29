using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotaManager.Simulation.Config;

/// <summary>
/// Constantes de balanceamento do motor e do draft (DESIGN.md seções 6 e 7). O arquivo de verdade é
/// data/balance.json; os padrões aqui são os valores do documento, usados quando o arquivo omite um campo.
/// </summary>
public sealed record BalanceConfig
{
    public MatchBalance Match { get; init; } = new();
    public DraftBalance Draft { get; init; } = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static BalanceConfig FromJson(string json) =>
        JsonSerializer.Deserialize<BalanceConfig>(json, Json) ?? new BalanceConfig();

    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

public sealed record MatchBalance
{
    // --- Resolução de disputa (7.3 e 7.4) ---
    /// <summary>Escala da logística P = 1/(1+e^(−ΔS/k)). Principal botão de calibração.</summary>
    public double K { get; init; } = 6;
    public double TeamplayCoef { get; init; } = 0.003;
    /// <summary>Ganho de força por 1.000 de vantagem de patrimônio.</summary>
    public double NetWorthCoefPer1000 { get; init; } = 0.04;
    /// <summary>Teto da vantagem de NW (±30%).</summary>
    public double NetWorthCap { get; init; } = 0.30;
    /// <summary>
    /// Vantagem de NW como termo próprio em logit (independe de k). Separa "quem joga melhor" (k) de
    /// "quem está na frente" (economia), para calibrar winrate por nível e taxa de virada ao mesmo tempo.
    /// 0 = só o multiplicador da seção 7.4.
    /// </summary>
    public double NetWorthLogitPer1000 { get; init; }
    public double NetWorthLogitCap { get; init; } = 1.5;
    /// <summary>Draft_bônus = (DraftScore próprio − inimigo) × este valor, só em lutas.</summary>
    public double DraftBonusCoef { get; init; } = 0.05;
    /// <summary>Desvio do ruído: (21 − Consistência) × este valor.</summary>
    public double ConsistencyNoise { get; init; } = 0.15;
    public double ComposureCoef { get; init; } = 0.1;
    /// <summary>Déficit de NW a partir do qual a Compostura entra.</summary>
    public double ComposureDeficit { get; init; } = 8000;
    public double TilterPenalty { get; init; } = 3;
    /// <summary>Liderança do capitão: (Liderança − 10) × este valor soma na compostura do time em jogo difícil.</summary>
    public double LeadershipCoef { get; init; } = 0.05;
    public double LeaderBonus { get; init; } = 3;
    public double FatigueThreshold { get; init; } = 40;
    /// <summary>Perda de desempenho a cada 10 pontos de fadiga acima do limiar.</summary>
    public double FatiguePer10 { get; init; } = 0.02;
    public double FormCoef { get; init; } = 0.02;
    /// <summary>
    /// Quanto da força do herói entra no rating: fator = 1 + peso × (HP_ef/50 × curva − 1).
    /// 1,0 é a fórmula da seção 7.3 sem mudança; menos que 1 evita que o herói pese mais que o jogador.
    /// </summary>
    public double HeroPowerWeight { get; init; } = 1.0;
    public double EgoMechanicsBonus { get; init; } = 2;
    /// <summary>Bônus em logit para o time com momentum máximo.</summary>
    public double MomentumLogit { get; init; } = 0.3;
    /// <summary>
    /// Vantagem estrutural da ordem do draft, em logit nas lutas, para o time do first pick.
    /// Calibrada pelo winrate real do first pick (calibration-targets.json). Conta como fator "draft".
    /// </summary>
    public double FirstPickLogit { get; init; }
    public double MomentumPerBigFight { get; init; } = 0.2;
    public double MomentumDecay { get; init; } = 0.85;

    // --- Laning (0–12 min) ---
    public double LaningEndMinute { get; init; } = 12;
    /// <summary>Ganho máximo de ouro por lane aos 12 min.</summary>
    public double LaneMaxGold { get; init; } = 1500;
    /// <summary>Desvio do ruído somado à margem da lane.</summary>
    public double LaneNoise { get; init; } = 0.12;
    /// <summary>Margem acima da qual a lane conta como perdida feio.</summary>
    public double LaneLossMargin { get; init; } = 0.25;
    public double LaneLossT1Chance { get; init; } = 0.5;
    /// <summary>Kills esperadas por lane na fase de lanes (Poisson), mais o extra pela margem.</summary>
    public double LaneKillsBase { get; init; } = 0.8;
    public double LaneKillsPerMargin { get; init; } = 3.0;
    /// <summary>Peso dos counters entre os heróis que se enfrentam na lane (logit por unidade de counter).</summary>
    public double LaneCounterWeight { get; init; }
    /// <summary>Quanto o desempenho cai com o herói fora da posição principal (mesma fórmula do draft).</summary>
    public double PositionFitPenalty { get; init; }
    public double GankBaseLogit { get; init; } = -0.4;
    public double GankFailDeathChance { get; init; } = 0.3;
    public double RuneGold { get; init; } = 150;

    // --- Mid e late game ---
    public double EventIntervalMin { get; init; } = 2;
    public double EventIntervalMax { get; init; } = 5;
    public double LateGameMinute { get; init; } = 30;
    public double HardCapMinute { get; init; } = 90;
    public double RoshanFirstMinute { get; init; } = 15;
    public double RoshanRespawnMin { get; init; } = 8;
    public double RoshanRespawnMax { get; init; } = 11;
    public double AegisMinutes { get; init; } = 5;
    public double AegisLogit { get; init; } = 0.5;
    /// <summary>Vantagem em logit de quem defende o high ground.</summary>
    public double HighGroundDefenseLogit { get; init; } = 0.8;
    /// <summary>A IA adia o high ground com chance abaixo disto, salvo capitão de Tomada de decisão baixa.</summary>
    public double HighGroundMinChance { get; init; } = 0.45;
    public double ThrowDecisionThreshold { get; init; } = 8;
    public double EarlySiegeMinute { get; init; } = 25;
    public double EarlyHighGroundMinChance { get; init; } = 0.6;
    /// <summary>Espalha as torres entre lanes: peso da lane = (1 + torres já caídas)^−spread.</summary>
    public double TowerSpread { get; init; } = 1;
    public double LateSiegeMinute { get; init; } = 45;
    public double LateHighGroundMinChance { get; init; } = 0.35;
    /// <summary>Kills numa vitória de high ground para ir direto ao Ancient sem barracks prévias.</summary>
    public int AncientKillsNeeded { get; init; } = 5;
    public double BuybackCooldownMinutes { get; init; } = 8;
    public double PushBaseLogit { get; init; } = 0.3;
    /// <summary>Kills mínimas do vencedor de uma luta para ganhar um objetivo (torre ou Roshan).</summary>
    public int FightKillsForObjective { get; init; } = 3;
    /// <summary>Vantagem de NW a partir da qual um push bem-sucedido leva duas torres.</summary>
    public double DoublePushLead { get; init; } = 4000;
    public double PickOffBaseLogit { get; init; } = 0.2;
    public double RoshanContestChance { get; init; } = 0.4;
    /// <summary>Fração do déficit recuperada num evento de farm seguro, multiplicada pela curva late do time.</summary>
    public double SafeFarmRecovery { get; init; } = 0.15;
    /// <summary>Peso extra do farm seguro para time de late game atrás.</summary>
    public double SafeFarmWeight { get; init; } = 1.0;

    // --- Kills e ouro ---
    /// <summary>Kills do vencedor da luta: 1 + Binomial(4, q), q = base + slope × (P_vencedor − 0,5).</summary>
    public double FightWinnerKillsBase { get; init; } = 0.4;
    public double FightWinnerKillsSlope { get; init; } = 0.6;
    /// <summary>Kills do perdedor: Binomial(2, q).</summary>
    public double FightLoserKillsQ { get; init; } = 0.3;
    public double KillGoldBase { get; init; } = 150;
    public double KillGoldPerMinute { get; init; } = 8;
    public double[] TowerGold { get; init; } = [600, 800, 1000];
    public double BarracksGold { get; init; } = 1500;
    public double RoshanGold { get; init; } = 1200;
    /// <summary>GPM passivo por posição (1 a 5), só para o patrimônio individual exibido.</summary>
    public double[] PassiveGpm { get; init; } = [650, 600, 500, 350, 300];

    // --- Pesos de evento (multiplicados pelo estilo do time) ---
    public EventBaseWeights Events { get; init; } = new();

    // --- Fator decisivo (7.7) ---
    public FactorWeights FactorWeights { get; init; } = new();

    // --- Chamadas táticas do manager durante a partida ao vivo ---
    public StanceBalance Stances { get; init; } = new();
}

/// <summary>
/// Postura tática pedida pelo manager: muda só a frequência dos eventos que o próprio time busca (não a força),
/// então cada postura é boa numa situação e ruim em outra.
/// </summary>
public sealed record StanceBalance
{
    /// <summary>Chamadas por jogo.</summary>
    public int MaxCalls { get; init; } = 3;
    /// <summary>Lutar: mais lutas e caçadas, menos push e farm.</summary>
    public double FightTeamfight { get; init; } = 1.8;
    public double FightPickOff { get; init; } = 1.3;
    public double FightPush { get; init; } = 0.8;
    public double FightFarm { get; init; } = 0.4;
    /// <summary>Objetivos: mais push, Roshan e high ground (aceita cerco com chance um pouco menor), menos caçadas.</summary>
    public double ObjectivePush { get; init; } = 2.0;
    public double ObjectiveRoshan { get; init; } = 2.0;
    public double ObjectiveSiege { get; init; } = 1.5;
    public double ObjectiveSiegeMinChanceDelta { get; init; } = -0.08;
    public double ObjectiveTeamfight { get; init; } = 0.8;
    public double ObjectivePickOff { get; init; } = 0.7;
    /// <summary>Farmar: farm seguro mesmo sem estar atrás, menos lutas e high ground adiado.</summary>
    public double FarmFarm { get; init; } = 2.5;
    public double FarmTeamfight { get; init; } = 0.5;
    public double FarmPickOff { get; init; } = 0.6;
    public double FarmPush { get; init; } = 0.7;
    public double FarmRoshan { get; init; } = 0.8;
    public double FarmSiege { get; init; } = 0.5;
    /// <summary>Moral do capitão por chamada (Teimoso perde o dobro).</summary>
    public double CaptainMoralePerCall { get; init; } = -1;
}

public sealed record EventBaseWeights
{
    public double Teamfight { get; init; } = 3;
    public double PickOff { get; init; } = 1.5;
    public double Push { get; init; } = 2;
    public double Roshan { get; init; } = 1.2;
    public double SmokeGank { get; init; } = 1;
    public double SafeFarm { get; init; } = 0.8;
    public double Siege { get; init; } = 3;
}

/// <summary>Peso de cada tipo de disputa no cálculo do fator decisivo.</summary>
public sealed record FactorWeights
{
    public double LaneDuel { get; init; } = 0.6;
    public double Gank { get; init; } = 0.3;
    public double Teamfight { get; init; } = 1.0;
    public double Siege { get; init; } = 1.5;
    public double PickOff { get; init; } = 0.5;
    public double Push { get; init; } = 0.5;
    public double Roshan { get; init; } = 0.8;
}

public sealed record DraftBalance
{
    /// <summary>Peso dos priors reais: Score = ΔDraftScore + λ × ln(0,01 + freq) (seção 11.3).</summary>
    public double Lambda { get; init; } = 2;
    public double SynergyCounterScale { get; init; } = 100;
    public double NoInitiatorPenalty { get; init; } = -8;
    public double NoDisablerPenalty { get; init; } = -6;
    public double FewDamagePenalty { get; init; } = -5;
    public double SingleDamageTypePenalty { get; init; } = -4;
    public double OffPositionPenalty { get; init; } = -10;
    /// <summary>Bônus para herói viável em 2+ posições nos picks iniciais.</summary>
    public double FlexBonus { get; init; } = 3;
    /// <summary>Quanto HP_ef cai com o herói fora da posição principal: × (1 − penalidade × (1 − encaixe)).</summary>
    public double PositionFitPenalty { get; init; }
    public double SignatureBanBonus { get; init; } = 15;
    /// <summary>Candidatos considerados para seguir diretriz do manager (seção 6.4, item 4).</summary>
    public int GuidelineTopN { get; init; } = 5;
    public double StyleBonus { get; init; } = 4;
}
