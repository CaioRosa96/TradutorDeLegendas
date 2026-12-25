using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tdl.Adapters.Translation.Providers;
using Tdl.Adapters.Translation.Serialization;

namespace Tdl.Adapters.Translation.AniList;

/// <summary>
/// Cliente GraphQL do AniList para busca de obras, extração ordenada de personagens e persistência de glossário.
/// </summary>
public sealed partial class ServicoAniListGraphQl
{
    public const string AniListUrl = "https://graphql.anilist.co";

    private const string QueryBuscarAnime = """
        query ($search: String) {
          Page(page: 1, perPage: 10) {
            media(search: $search, type: ANIME) {
              id
              title {
                romaji
                english
              }
            }
          }
        }
        """;

    private const string QueryBuscarPersonagens = """
        query ($id: Int) {
          Media(id: $id) {
            characters(page: 1, perPage: 50, sort: [ROLE, RELEVANCE, ID]) {
              nodes {
                name {
                  first
                  last
                  full
                }
              }
            }
          }
        }
        """;

    private readonly HttpClient _http;

    public ServicoAniListGraphQl(HttpClient? httpClient = null)
    {
        _http = httpClient ?? MotorTraducaoGoogle.CriarHttpClientPadrao(TimeSpan.FromSeconds(10));
    }

    public async Task<List<AniListMediaSummary>> BuscarAnimeAsync(string nome, CancellationToken ct = default)
    {
        try
        {
            var payload = new AniListGraphQlRequest<AniListSearchVariables>(QueryBuscarAnime, new AniListSearchVariables(nome));
            using var resp = await _http.PostAsJsonAsync(
                AniListUrl, payload, TranslationJsonContext.Default.AniListGraphQlRequestAniListSearchVariables, ct)
                .ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var parsed = JsonSerializer.Deserialize(json, TranslationJsonContext.Default.AniListSearchResponse);
            return parsed?.Data?.Page?.Media ?? [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    public async Task<List<AniListCharacterNode>> BuscarPersonagensAsync(int animeId, CancellationToken ct = default)
    {
        try
        {
            var payload = new AniListGraphQlRequest<AniListIdVariables>(QueryBuscarPersonagens, new AniListIdVariables(animeId));
            using var resp = await _http.PostAsJsonAsync(
                AniListUrl, payload, TranslationJsonContext.Default.AniListGraphQlRequestAniListIdVariables, ct)
                .ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var parsed = JsonSerializer.Deserialize(json, TranslationJsonContext.Default.AniListCharactersResponse);
            return parsed?.Data?.Media?.Characters?.Nodes ?? [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static string LimparNomeAnime(string nomeArquivo)
    {
        var limpo = (nomeArquivo ?? string.Empty).Trim().TrimEnd('/', '\\');
        var normalizado = limpo.Replace('\\', '/');
        var baseName = Path.GetFileName(normalizado);
        var idxPonto = baseName.LastIndexOf('.');
        var nome = idxPonto > 0 ? baseName[..idxPonto] : baseName;

        nome = PadraoTagsColchetes().Replace(nome, string.Empty);
        nome = PadraoTemporadaEpisodio().Replace(nome, string.Empty);
        nome = PadraoEpisodioFinal().Replace(nome, string.Empty);
        nome = nome.Replace('_', ' ').Replace('-', ' ').Trim();
        return PadraoEspacosMultiplos().Replace(nome, " ");
    }

    public static List<string> ExtrairNomesOrdenados(IEnumerable<AniListCharacterNode> personagens)
    {
        var nomes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ch in personagens)
        {
            var n = ch.Name;
            if (n is null)
                continue;
            if (!string.IsNullOrWhiteSpace(n.Full))
                nomes.Add(n.Full.Trim());
            if (!string.IsNullOrWhiteSpace(n.First))
                nomes.Add(n.First.Trim());
            if (!string.IsNullOrWhiteSpace(n.Last))
                nomes.Add(n.Last.Trim());
        }

        return nomes.OrderByDescending(static s => s.Length).ToList();
    }

    public static string SanitizarNomeArquivo(string? nome)
    {
        if (string.IsNullOrEmpty(nome))
            return "Anime_Desconhecido";
        var sb = new StringBuilder(nome.Length);
        foreach (var c in nome)
        {
            if (char.IsLetterOrDigit(c) || " -_()".Contains(c, StringComparison.Ordinal))
                sb.Append(c);
        }
        var limpo = sb.ToString().Trim();
        return limpo.Length > 0 ? limpo : "Anime_Desconhecido";
    }

    public static string? SalvarGlossarioArquivo(
        string pastaDestino,
        string titulo,
        int animeId,
        string nomeLimpo,
        IReadOnlyList<string> nomes)
    {
        if (nomes.Count == 0)
            return null;

        var nomeArquivo = SanitizarNomeArquivo(titulo);
        if (string.IsNullOrEmpty(nomeArquivo))
            nomeArquivo = $"Anime_{animeId}";

        if (!string.IsNullOrWhiteSpace(pastaDestino))
            Directory.CreateDirectory(pastaDestino);

        var caminho = string.IsNullOrWhiteSpace(pastaDestino)
            ? $"{nomeArquivo}.txt"
            : Path.Combine(pastaDestino, $"{nomeArquivo}.txt");

        var aliasCandidato = !string.IsNullOrWhiteSpace(nomeLimpo)
            && !nomeLimpo.Contains(nomeArquivo, StringComparison.OrdinalIgnoreCase)
            ? nomeLimpo
            : null;

        if (File.Exists(caminho))
        {
            AtualizarGlossarioExistente(caminho, nomes, aliasCandidato);
        }
        else
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# --- {titulo} ---");
            if (aliasCandidato is not null)
                sb.AppendLine($"# Alias: {aliasCandidato}");
            sb.AppendLine("# Personagens extraídos via auto_alimentar");
            sb.AppendLine();
            foreach (var n in nomes)
            {
                if (!string.IsNullOrEmpty(n))
                    sb.AppendLine(n);
            }
            File.WriteAllText(caminho, sb.ToString(), new UTF8Encoding(false));
        }

        return caminho;
    }

    public async Task<string?> AutoAlimentarAsync(
        string? nomeVideo,
        string? pastaDestino = null,
        string? animeTitle = null,
        int? anilistId = null,
        CancellationToken ct = default)
    {
        var aliasVideo = !string.IsNullOrWhiteSpace(nomeVideo) ? LimparNomeAnime(nomeVideo) : string.Empty;
        var nomeLimpo = !string.IsNullOrWhiteSpace(animeTitle) ? animeTitle.Trim() : aliasVideo;

        if (string.IsNullOrEmpty(nomeLimpo) && anilistId is null)
            return null;

        int animeId;
        string titulo;
        if (anilistId is not null)
        {
            animeId = anilistId.Value;
            titulo = !string.IsNullOrWhiteSpace(animeTitle) ? animeTitle : (!string.IsNullOrEmpty(nomeLimpo) ? nomeLimpo : $"Anime_{animeId}");
        }
        else
        {
            var animes = await BuscarAnimeAsync(nomeLimpo, ct).ConfigureAwait(false);
            if (animes.Count == 0)
                return null;
            var anime = animes[0];
            animeId = anime.Id;
            titulo = !string.IsNullOrWhiteSpace(animeTitle)
                ? animeTitle
                : anime.Title?.Romaji ?? anime.Title?.English ?? nomeLimpo;
        }

        var personagens = await BuscarPersonagensAsync(animeId, ct).ConfigureAwait(false);
        if (personagens.Count == 0)
            return null;

        var listaOrdenada = ExtrairNomesOrdenados(personagens);
        var destino = pastaDestino ?? Path.Combine(AppContext.BaseDirectory, "glossarios");

        return SalvarGlossarioArquivo(
            destino,
            titulo,
            animeId,
            string.IsNullOrEmpty(aliasVideo) ? nomeLimpo : aliasVideo,
            listaOrdenada);
    }

    private static void AtualizarGlossarioExistente(
        string caminhoArquivo,
        IReadOnlyList<string> listaOrdenada,
        string? aliasCandidato)
    {
        var linhas = File.ReadAllLines(caminhoArquivo, Encoding.UTF8).ToList();
        var termosExistentes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var aliasesExistentes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int? indiceAlias = null;

        for (var i = 0; i < linhas.Count; i++)
        {
            var limpa = linhas[i].Trim();
            if (limpa.Length == 0)
                continue;
            if (limpa.StartsWith('#'))
            {
                if (limpa.StartsWith("# alias:", StringComparison.OrdinalIgnoreCase))
                {
                    indiceAlias = i;
                    var bruto = limpa[(limpa.IndexOf(':') + 1)..];
                    foreach (var a in bruto.Split(','))
                    {
                        var al = a.Trim();
                        if (al.Length > 0)
                            aliasesExistentes.Add(al);
                    }
                }
                continue;
            }

            termosExistentes.Add(limpa);
            var idxIgual = limpa.IndexOf('=');
            if (idxIgual >= 0)
                termosExistentes.Add(limpa[..idxIgual].Trim());
        }

        if (aliasCandidato is not null && !aliasesExistentes.Contains(aliasCandidato))
        {
            if (indiceAlias is not null)
            {
                var atual = linhas[indiceAlias.Value].TrimEnd();
                var sufixo = atual.EndsWith(':') ? aliasCandidato : $", {aliasCandidato}";
                linhas[indiceAlias.Value] = $"{atual}{sufixo}";
            }
            else
            {
                var pos = linhas.Count > 0 && linhas[0].TrimStart().StartsWith("# ---", StringComparison.Ordinal) ? 1 : 0;
                linhas.Insert(pos, $"# Alias: {aliasCandidato}");
            }
        }

        while (linhas.Count > 0 && string.IsNullOrWhiteSpace(linhas[^1]))
            linhas.RemoveAt(linhas.Count - 1);

        foreach (var nome in listaOrdenada)
        {
            if (!string.IsNullOrEmpty(nome) && !termosExistentes.Contains(nome))
                linhas.Add(nome);
        }

        File.WriteAllText(caminhoArquivo, string.Join('\n', linhas) + "\n", new UTF8Encoding(false));
    }

    [GeneratedRegex(@"\[.*?\]|\(.*?\)", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoTagsColchetes();

    [GeneratedRegex(@"(?:[-_ ]+|\b)S\d+\s*E\d+(?:v\d+)?(?![a-zA-Z0-9]).*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoTemporadaEpisodio();

    [GeneratedRegex(@"[-_]\s*\d+.*$", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoEpisodioFinal();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoEspacosMultiplos();
}
