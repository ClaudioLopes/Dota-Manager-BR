namespace DotaManager.Domain.Players;

/// <summary>Os 12 atributos de 1 a 20 (DESIGN.md 4.1).</summary>
public enum Attribute
{
    LastHit, Mechanics, Positioning, Reaction,
    Laning, MapReading, DecisionMaking, DraftIq,
    Communication, Leadership, Composure, Consistency,
}

/// <summary>Traços de personalidade (DESIGN.md 4.3).</summary>
public enum Trait { EgoAlto, Profissional, Tilter, LiderNato, Teimoso, Versatil, Mercenario, Mentor }

/// <summary>
/// Atributos como double: o treino acumula frações (seção 5.2); o valor exibido é o arredondado para baixo.
/// </summary>
public sealed class PlayerAttributes
{
    public const double Min = 1, Max = 20;
    private readonly double[] _values = new double[12];

    public PlayerAttributes() { }

    public PlayerAttributes(double all) => Array.Fill(_values, Math.Clamp(all, Min, Max));

    /// <summary>Os 12 valores na ordem do enum, para salvar e carregar a carreira.</summary>
    [System.Text.Json.Serialization.JsonInclude]
    public double[] Values
    {
        get => _values;
        private set => Array.Copy(value, _values, Math.Min(value.Length, _values.Length));
    }

    public double this[Attribute a]
    {
        get => _values[(int)a];
        set => _values[(int)a] = Math.Clamp(value, Min, Max);
    }

    public int Display(Attribute a) => (int)Math.Floor(this[a]);

    public double Average(params Attribute[] attrs) => attrs.Length == 0 ? 0 : attrs.Average(a => this[a]);

    public PlayerAttributes Clone()
    {
        var c = new PlayerAttributes();
        _values.CopyTo(c._values, 0);
        return c;
    }

    public static IReadOnlyList<Attribute> All { get; } = Enum.GetValues<Attribute>();
}

/// <summary>Domínio de um jogador num herói (seção 4.2).</summary>
public sealed class PlayerHero
{
    public int HeroId { get; set; }
    /// <summary>0 a 100.</summary>
    public double Mastery { get; set; }
    public bool IsSignature { get; set; }
}

public sealed class Player
{
    public const double OutOfPoolMastery = 25;
    public const double SignatureBonus = 3;

    public int Id { get; set; }
    public required string Nick { get; set; }
    public string RealName { get; set; } = "";
    public string Nationality { get; set; } = "";
    public int Age { get; set; }
    /// <summary>Posição principal, 1 a 5.</summary>
    public int Position { get; set; }
    public string Archetype { get; set; } = "";
    public PlayerAttributes Attributes { get; set; } = new(10);
    /// <summary>1 a 20, escondido (só o scouting estima).</summary>
    public double Potential { get; set; }
    public double Morale { get; set; } = 70;
    public double Fatigue { get; set; }
    /// <summary>−5 a +5, média móvel das últimas 5 partidas.</summary>
    public double Form { get; set; }
    public List<Trait> Traits { get; set; } = [];
    public List<PlayerHero> HeroPool { get; set; } = [];

    public bool Has(Trait t) => Traits.Contains(t);

    public double MasteryOf(int heroId) =>
        HeroPool.Find(h => h.HeroId == heroId)?.Mastery ?? OutOfPoolMastery;

    public bool InPool(int heroId) => HeroPool.Exists(h => h.HeroId == heroId);

    [System.Text.Json.Serialization.JsonIgnore]
    public PlayerHero? Signature => HeroPool.Find(h => h.IsSignature);
}
