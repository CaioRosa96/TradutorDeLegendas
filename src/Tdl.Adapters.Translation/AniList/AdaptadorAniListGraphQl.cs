using Tdl.Domain.Ports;

namespace Tdl.Adapters.Translation.AniList;

/// <summary>
/// Adaptador de busca de entidades que consome a API GraphQL pública do AniList.
/// </summary>
public sealed class AdaptadorAniListGraphQl : IBuscadorEntidadesPort
{
    private readonly ServicoAniListGraphQl _servico;
    private readonly string? _pastaDestino;
    private readonly bool _persistirArquivo;

    public AdaptadorAniListGraphQl(
        string? pastaDestino = null,
        bool persistirArquivo = false,
        ServicoAniListGraphQl? servico = null)
    {
        _pastaDestino = pastaDestino;
        _persistirArquivo = persistirArquivo;
        _servico = servico ?? new ServicoAniListGraphQl();
    }

    public async Task<IReadOnlyList<string>> BuscarNomesPropriosAsync(string tituloObra, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tituloObra))
            return [];

        var nomeLimpo = ServicoAniListGraphQl.LimparNomeAnime(tituloObra);
        if (string.IsNullOrWhiteSpace(nomeLimpo))
            nomeLimpo = tituloObra.Trim();
        if (string.IsNullOrWhiteSpace(nomeLimpo))
            return [];

        try
        {
            var animes = await _servico.BuscarAnimeAsync(nomeLimpo, ct).ConfigureAwait(false);
            if (animes.Count == 0)
                return [];

            var anime = animes[0];
            if (anime.Id <= 0)
                return [];

            var personagens = await _servico.BuscarPersonagensAsync(anime.Id, ct).ConfigureAwait(false);
            if (personagens.Count == 0)
                return [];

            var nomes = ServicoAniListGraphQl.ExtrairNomesOrdenados(personagens);
            if (_persistirArquivo && !string.IsNullOrWhiteSpace(_pastaDestino) && nomes.Count > 0)
            {
                try
                {
                    var titulo = anime.Title?.Romaji ?? anime.Title?.English ?? nomeLimpo;
                    ServicoAniListGraphQl.SalvarGlossarioArquivo(_pastaDestino, titulo, anime.Id, nomeLimpo, nomes);
                }
                catch (IOException)
                {
                }
            }

            return nomes;
        }
        catch (Exception)
        {
            return [];
        }
    }
}
