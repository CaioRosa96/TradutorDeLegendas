using System.Collections.Frozen;

namespace Tdl.Domain.Contracts;

/// <summary>
/// Value Object imutável que vincula o texto original ao texto mascarado e seus tokens TKGLOSS.
/// </summary>
public sealed record LinhaProtegida
{
    public int IdLinha { get; init; }
    public string TextoOriginal { get; init; }
    public string TextoMascarado { get; init; }
    public IReadOnlyDictionary<string, string> MapaTokens { get; init; }

    public LinhaProtegida(
        int idLinha,
        string textoOriginal,
        string textoMascarado,
        IReadOnlyDictionary<string, string>? mapaTokens = null)
    {
        IdLinha = idLinha;
        TextoOriginal = textoOriginal;
        TextoMascarado = textoMascarado;
        MapaTokens = mapaTokens is null || mapaTokens.Count == 0
            ? FrozenDictionary<string, string>.Empty
            : mapaTokens.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public bool PossuiTokens => MapaTokens.Count > 0;
}
