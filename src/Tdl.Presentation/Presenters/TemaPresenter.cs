using Tdl.Presentation.Themes;

namespace Tdl.Presentation.Presenters;

/// <summary>
/// Descreve um cartão de tema renderizável com chaves i18n e tokens de cor.
/// </summary>
public sealed record ItemTemaUi(
    string Chave,
    string ChaveNomeI18n,
    string ChaveDescI18n,
    bool Ativo,
    string ChaveBotaoI18n,
    string TokenFundo,
    string TokenBorda,
    string TokenBotao,
    string TokenBotaoHover,
    string PesoFonte)
{
    public string FormatarRotulo(string nomeExibicao) =>
        $"{(Ativo ? "* " : "  ")}{nomeExibicao}";
}

/// <summary>
/// Presenter puro (Zero-GUI) do seletor de temas visuais.
/// </summary>
public static class TemaPresenter
{
    public static readonly string[] OrdemExibicao = ["escuro", "claro", "alto_contraste", "ms_dos"];
    public const string ModoPadrao = "Dark";

    public static IReadOnlyList<ItemTemaUi> Listar(string temaAtivo, IEnumerable<string> temasDisponiveis)
    {
        var unicos = new List<string>();
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in temasDisponiveis)
        {
            if (vistos.Add(t))
                unicos.Add(t);
        }

        var ordenados = OrdemExibicao.Where(c => vistos.Contains(c)).ToList();
        ordenados.AddRange(unicos
            .Where(c => !OrdemExibicao.Contains(c, StringComparer.OrdinalIgnoreCase))
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase));

        return ordenados.Select(c => CriarItem(c, string.Equals(c, temaAtivo, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    public static bool ValidarChave(string? chave, IReadOnlyDictionary<string, PaletaTema> temas) =>
        !string.IsNullOrWhiteSpace(chave) && temas.ContainsKey(chave);

    public static string ResolverModoAparencia(string? chave, IReadOnlyDictionary<string, PaletaTema> temas)
    {
        if (string.IsNullOrWhiteSpace(chave) || !temas.TryGetValue(chave, out var paleta))
            return ModoPadrao;

        return paleta.ModoAparencia is "Dark" or "Light" or "System"
            ? paleta.ModoAparencia
            : ModoPadrao;
    }

    private static ItemTemaUi CriarItem(string chave, bool ativo) =>
        new(
            Chave: chave,
            ChaveNomeI18n: $"tema_{chave}_nome",
            ChaveDescI18n: $"tema_{chave}_desc",
            Ativo: ativo,
            ChaveBotaoI18n: ativo ? "tema_btn_ativo" : "tema_btn_aplicar",
            TokenFundo: ativo ? "bg_card_hover" : "bg_card",
            TokenBorda: ativo ? "destaque_azul" : "borda_card",
            TokenBotao: ativo ? "destaque_verde" : "destaque_azul",
            TokenBotaoHover: ativo ? "destaque_verde_hover" : "destaque_azul_hover",
            PesoFonte: ativo ? "bold" : "normal");
}
