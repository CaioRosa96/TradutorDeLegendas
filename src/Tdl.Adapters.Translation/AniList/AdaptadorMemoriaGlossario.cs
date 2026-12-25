using Tdl.Domain.Ports;

namespace Tdl.Adapters.Translation.AniList;

/// <summary>
/// Adaptador em memória de entidades para injeção direta pelo Omnime ou testes unitários.
/// </summary>
public sealed class AdaptadorMemoriaGlossario : IBuscadorEntidadesPort
{
    private readonly Dictionary<string, List<string>> _mapaObras = new(StringComparer.Ordinal);
    private readonly List<string> _termosDiretos = [];

    public AdaptadorMemoriaGlossario(IEnumerable<string>? termosDiretos = null)
    {
        if (termosDiretos is not null)
            _termosDiretos.AddRange(termosDiretos);
    }

    public AdaptadorMemoriaGlossario(IReadOnlyDictionary<string, IEnumerable<string>> mapaObras)
    {
        foreach (var (chave, termos) in mapaObras)
            _mapaObras[chave.Trim().ToLowerInvariant()] = termos.ToList();
    }

    public void CadastrarObra(string tituloObra, IEnumerable<string> nomes) =>
        _mapaObras[tituloObra.Trim().ToLowerInvariant()] = nomes.ToList();

    public Task<IReadOnlyList<string>> BuscarNomesPropriosAsync(string tituloObra, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tituloObra))
            return Task.FromResult<IReadOnlyList<string>>(_termosDiretos.ToList());

        var tituloNorm = Normalizar(tituloObra);
        foreach (var (chave, termos) in _mapaObras)
        {
            if (Normalizar(chave) == tituloNorm)
                return Task.FromResult<IReadOnlyList<string>>(termos.ToList());
        }

        foreach (var (chave, termos) in _mapaObras)
        {
            var chaveNorm = Normalizar(chave);
            if (tituloNorm.Contains(chaveNorm, StringComparison.Ordinal)
                || chaveNorm.Contains(tituloNorm, StringComparison.Ordinal))
            {
                return Task.FromResult<IReadOnlyList<string>>(termos.ToList());
            }
        }

        return Task.FromResult<IReadOnlyList<string>>(_termosDiretos.Count > 0 ? _termosDiretos.ToList() : []);
    }

    private static string Normalizar(string s) => s.Trim().ToLowerInvariant().Replace('_', ' ').Replace('-', ' ');
}
