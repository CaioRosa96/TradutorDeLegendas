namespace Tdl.Domain.Config;

/// <summary>
/// Constantes operacionais compartilhadas do pipeline de tradução.
/// </summary>
public static class ConstantesPipeline
{
    public const int TamanhoLote = 40;
    public const int LimiteCaracteresLote = 3500;
    public const int MaxConcorrente = 5;
    public const int MaxRetentativas = 3;
    public const double PausaFallbackSegundos = 0.5;
    public const int PausaFallbackMs = 500;
    public const int ChunkParametrosSqlite = 500;
    public const int SchemaVersionCache = 1;
}
