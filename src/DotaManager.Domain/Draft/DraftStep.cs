namespace DotaManager.Domain.Draft;

/// <summary>Um passo da ordem de draft (data/draft-order.json). Team "A" = quem faz o first pick.</summary>
public sealed record DraftStep(int Phase, string Team, string Action)
{
    public bool IsPick => Action == "pick";
    public bool IsTeamA => Team == "A";
    public string Code => Team + (IsPick ? "P" : "B");
}

/// <summary>Estilo pedido pelo manager nas diretrizes de draft (seção 6.2).</summary>
public enum DraftStyle { Nenhum, Luta, Push, LateGame, PickOff }

/// <summary>Nível de interferência do manager no draft (seção 6.2).</summary>
public enum DraftInterference { Livre, Diretrizes, AoVivo }
