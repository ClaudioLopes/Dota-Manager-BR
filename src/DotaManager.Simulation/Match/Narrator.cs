using DotaManager.Simulation.Random;

namespace DotaManager.Simulation.Match;

/// <summary>
/// Narração em PT-BR por templates (seção 7.6). Tem RNG próprio: ligar ou desligar a narração não muda a partida.
/// Variáveis: {time}, {enemy}, {hero}, {nick}, {player} (= "Herói (nick)"), {victim}, {lane}, {tier}, {n}, {gold}.
/// </summary>
public sealed class Narrator(IRandomSource rng)
{
    private static readonly Dictionary<MatchEventKind, string[]> Templates = new()
    {
        [MatchEventKind.FirstBlood] =
        [
            "First blood! {player} abre o placar em cima de {victim}.",
            "{player} pega o first blood: {victim} se expôs demais na lane.",
            "Primeiro sangue para a {time}: {player} derruba {victim}.",
            "{victim} cai cedo. First blood de {player}.",
            "Abertura agressiva da {time}: first blood de {player} em {victim}.",
        ],
        [MatchEventKind.LaneKill] =
        [
            "{player} pune {victim} no {lane}.",
            "{victim} é pego no {lane} por {player}.",
            "Kill no {lane}: {player} em {victim}.",
            "{player} acerta tudo e derruba {victim} no {lane}.",
            "{victim} errou o posicionamento e {player} não perdoou.",
        ],
        [MatchEventKind.LaneResult] =
        [
            "Fase de lanes no {lane}: a {time} saiu na frente por {gold} de ouro.",
            "O {lane} foi da {time}: {gold} de vantagem quando as lanes acabaram.",
            "A {time} dominou o {lane} ({gold} de ouro a mais).",
            "Lane do {lane} vencida pela {time}, com {gold} de diferença.",
            "No {lane}, a {time} sobrou: {gold} de ouro de vantagem aos 12 minutos.",
        ],
        [MatchEventKind.Gank] =
        [
            "Rotação de {player} dá certo: {victim} cai no {lane}.",
            "{player} aparece no {lane} e mata {victim}.",
            "Gank perfeito de {player} em {victim}.",
            "{victim} não viu {player} chegando pelo rio. Kill para a {time}.",
            "Smoke curto de {player} no {lane} e {victim} vai para a fonte.",
            "{player} lê o mapa e pega {victim} sozinho.",
        ],
        [MatchEventKind.GankFail] =
        [
            "{player} tenta o gank no {lane}, mas {victim} escapa.",
            "Rotação de {player} chega tarde: {victim} já tinha recuado.",
            "{victim} reage na hora e o gank de {player} não sai.",
            "Gank frustrado: {victim} tinha visão e saiu limpo.",
            "{player} gasta tempo no {lane} e volta de mãos vazias.",
        ],
        [MatchEventKind.Rune] =
        [
            "{player} garante a runa do meio.",
            "Runa de poder para {player}, que já pressiona o meio.",
            "{player} chega primeiro na runa.",
            "Briga de runa vencida por {player}.",
            "{player} pega a runa e força o adversário a recuar.",
        ],
        [MatchEventKind.Tower] =
        [
            "A {time} derruba a {tier} do {lane}.",
            "Cai a {tier} do {lane}: ponto para a {time}.",
            "{tier} do {lane} no chão. A {time} abre o mapa.",
            "Pressão no {lane} rende a {tier} para a {time}.",
            "A {time} converte a vantagem na {tier} do {lane}.",
        ],
        [MatchEventKind.Teamfight] =
        [
            "Luta grande perto do rio: a {time} vence {n} a {m}.",
            "Teamfight vencida pela {time} ({n} kills contra {m}). Destaque para {player}.",
            "{player} inicia e a {time} leva a luta por {n} a {m}.",
            "A {time} sai melhor da troca: {n} kills contra {m}.",
            "Luta caótica no meio do mapa, e a {time} fica com ela ({n}x{m}).",
            "Que luta! {player} decide e a {time} vence {n} a {m}.",
            "A {time} pega a {enemy} desorganizada: {n} a {m} na luta.",
        ],
        [MatchEventKind.PickOff] =
        [
            "{victim} é pego sozinho no jungle. Kill para a {time}.",
            "Pick-off: a {time} cerca {victim} e não deixa sair.",
            "{player} encontra {victim} fora de posição e a {time} aproveita.",
            "{victim} fica isolado e a {time} cai em cima.",
            "Caça bem feita da {time}: {victim} morre antes de qualquer reação.",
        ],
        [MatchEventKind.PickOffFail] =
        [
            "A {time} tenta pegar {victim}, mas ele escapa por pouco.",
            "{victim} sobrevive com pouca vida e a {time} perde tempo.",
            "Emboscada da {time} não funciona: {victim} usa a mobilidade e foge.",
            "A {time} vai atrás de {victim} e paga caro pela insistência.",
            "{victim} lê a jogada e a investida da {time} não dá em nada.",
        ],
        [MatchEventKind.Smoke] =
        [
            "Smoke da {time} pega {victim} sozinho no jungle. {n} kill(s) e mais pressão no mapa.",
            "A {time} entra de smoke e encontra {victim}: {n} kill(s).",
            "Smoke perfeito da {time}. {victim} não teve chance.",
            "A {time} some do mapa e reaparece em cima de {victim}.",
            "Smoke gank da {time} rende {n} kill(s), começando por {victim}.",
        ],
        [MatchEventKind.SmokeFail] =
        [
            "Smoke da {time} é visto por um ward e a jogada se desfaz.",
            "A {time} entra de smoke, mas a {enemy} estava esperando.",
            "Smoke mal sucedido: a {time} perde {player} na volta.",
            "A {enemy} percebe o smoke e a {time} recua no prejuízo.",
            "Smoke longo da {time} não encontra ninguém e custa tempo.",
        ],
        [MatchEventKind.Push] =
        [
            "A {time} junta os cinco e derruba a {tier} do {lane}.",
            "Push organizado da {time}: cai a {tier} do {lane}.",
            "A {enemy} não consegue defender e perde a {tier} do {lane}.",
            "A {time} troca farm por estrutura: {tier} do {lane} no chão.",
            "Ritmo alto da {time}, que leva a {tier} do {lane}.",
        ],
        [MatchEventKind.PushFail] =
        [
            "A {time} força o push no {lane}, mas a {enemy} defende bem.",
            "Defesa sólida da {enemy}: a {time} recua sem a torre do {lane}.",
            "A {time} insiste no {lane} e perde {n} herói(s) na defesa da {enemy}.",
            "Push da {time} é quebrado no {lane}.",
            "A {enemy} segura a {tier} do {lane} com uma defesa no limite.",
        ],
        [MatchEventKind.Roshan] =
        [
            "A {time} faz o Roshan. Aegis com {player}.",
            "Roshan para a {time}; {player} carrega o Aegis.",
            "A {time} entra no pit e sai com o Aegis em {player}.",
            "Roshan derrubado pela {time}. {player} ganha uma segunda vida.",
            "Aegis para {player}: a {time} controla o Roshan.",
        ],
        [MatchEventKind.SafeFarm] =
        [
            "A {time} evita lutas e farma para diminuir a diferença.",
            "Jogo paciente da {time}: farm seguro e o déficit cai.",
            "A {time} se esconde no próprio jungle e recupera ouro.",
            "Sem pressa, a {time} aposta no late game e farma.",
            "A {time} divide o mapa e reduz a vantagem da {enemy}.",
        ],
        [MatchEventKind.Barracks] =
        [
            "A {time} sobe o high ground do {lane} e derruba as barracks.",
            "Barracks do {lane} no chão! A {time} ganha megas de um lado.",
            "High ground do {lane} vencido pela {time}.",
            "A {time} quebra a base pelo {lane}.",
            "Investida no high ground do {lane}: barracks destruídas pela {time}.",
        ],
        [MatchEventKind.SiegeFail] =
        [
            "A {time} tenta o high ground e é repelida ({n} mortes).",
            "Defesa heroica da {enemy}: o high ground da {time} falha.",
            "A {time} sobe cedo demais e perde {n} heróis na base inimiga.",
            "High ground mal feito: a {enemy} limpa a {time} e respira.",
            "A {time} esbarra na defesa e recua com {n} baixas.",
        ],
        [MatchEventKind.Buyback] =
        [
            "Buyback da {time}! {player} volta e salva o Ancient.",
            "{player} compra a volta e a {time} segura a base por mais um pouco.",
            "Buybacks em sequência: a {time} defende o Ancient no limite.",
            "A {time} queima o buyback e expulsa a {enemy} da base.",
            "{player} dá buyback e a partida continua.",
        ],
        [MatchEventKind.Throw] =
        [
            "Decisão arriscada: a {time} sobe o high ground mesmo em desvantagem.",
            "O capitão da {time} manda subir. Parece cedo.",
            "A {time} força a base sem estar pronta.",
            "Aposta da {time}: high ground com chance baixa.",
            "A {time} ignora o Roshan e vai direto para a base inimiga.",
        ],
        [MatchEventKind.Ancient] =
        [
            "O Ancient cai! Vitória da {time}.",
            "GG. A {time} derruba o Ancient e vence a partida.",
            "Fim de jogo: a {time} destrói o Ancient da {enemy}.",
            "A {time} fecha a partida. Ancient no chão.",
            "Vitória da {time}! A {enemy} digita GG.",
        ],
    };

    public static int VariantCount(MatchEventKind kind) => Templates[kind].Length;

    public string Line(MatchEventKind kind, IReadOnlyDictionary<string, string> vars)
    {
        var options = Templates[kind];
        var text = options[rng.Next(0, options.Length)];
        foreach (var (k, v) in vars) text = text.Replace("{" + k + "}", v);
        return text;
    }
}
