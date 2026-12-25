namespace Tdl.Domain.Subtitles;

/// <summary>
/// Formatos de legenda suportados pelos codecs internos compatíveis com pysubs2.
/// </summary>
public enum FormatoLegenda
{
    Ass,
    Ssa,
    Srt,
    Tmp,
    MicroDvd,
    Mpl2,
}

/// <summary>
/// Evento individual de legenda (diálogo ou comentário) preservando metadados de origem.
/// </summary>
public sealed class EventoLegenda
{
    public string Tipo { get; set; } = "Dialogue";
    public int Camada { get; set; }
    public long InicioMs { get; set; }
    public long FimMs { get; set; }
    public string Estilo { get; set; } = "Default";
    public string Nome { get; set; } = string.Empty;
    public int MargemL { get; set; }
    public int MargemR { get; set; }
    public int MargemV { get; set; }
    public string Efeito { get; set; } = string.Empty;
    public string Texto { get; set; } = string.Empty;
    public bool Marcado { get; set; }

    public bool EhComentario => string.Equals(Tipo, "Comment", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Estilo ASS/SSA preservado sem perda de precisão para round-trip fiel ao pysubs2.
/// </summary>
public sealed record EstiloLegenda(
    string Nome,
    string LinhaBruta,
    bool Italico = false,
    bool Sublinhado = false,
    bool Tachado = false);

/// <summary>
/// Representação em memória de um arquivo de legenda agnóstico de formato.
/// </summary>
public sealed class DocumentoLegenda
{
    public FormatoLegenda Formato { get; set; } = FormatoLegenda.Srt;
    public double Fps { get; set; } = 23.976;
    public List<KeyValuePair<string, string>> Info { get; } = [];
    public List<KeyValuePair<string, string>> AegisubProject { get; } = [];
    public string LinhaFormatEstilos { get; set; } = string.Empty;
    public List<EstiloLegenda> Estilos { get; } = [];
    public Dictionary<string, EstiloLegenda> MapaEstilos { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, List<string>> FontesOpacas { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, List<string>> GraficosOpacos { get; } = new(StringComparer.Ordinal);
    public string LinhaFormatEventos { get; set; } = string.Empty;
    public List<EventoLegenda> Eventos { get; } = [];
    public string AvisoCabecalhoAss { get; set; } = string.Empty;

    public bool EhEstiloItalico(string nomeEstilo) =>
        MapaEstilos.TryGetValue(nomeEstilo, out var estilo) && estilo.Italico;

    public bool EhEstiloSublinhado(string nomeEstilo) =>
        MapaEstilos.TryGetValue(nomeEstilo, out var estilo) && estilo.Sublinhado;

    public bool EhEstiloTachado(string nomeEstilo) =>
        MapaEstilos.TryGetValue(nomeEstilo, out var estilo) && estilo.Tachado;
}
