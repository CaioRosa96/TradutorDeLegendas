using System.Collections.Frozen;

namespace Tdl.Presentation.Themes;

/// <summary>
/// Paleta visual imutável com paridade total aos tokens de tradutor/ui/tema.py.
/// </summary>
public sealed record PaletaTema(
    string Chave,
    string Nome,
    string ModoAparencia,
    string BgJanela,
    string BgSidebar,
    string BgCard,
    string BgCardHover,
    string BordaCard,
    int BordaLargura,
    int RaioCard,
    string FonteUi,
    string DestaqueAzul,
    string DestaqueAzulHover,
    string DestaqueVerde,
    string DestaqueVerdeHover,
    string DestaqueVermelho,
    string DestaqueVermelhoHover,
    string BtnDestaqueTxt,
    string TextoPrincipal,
    string TextoSecundario,
    string TextoEscuro,
    string BgConsole,
    string ComboBg,
    string ComboBtn,
    string ProgressbarBg,
    string BadgeExtMkvBg,
    string BadgeExtMkvTxt,
    string BadgeExtOutrosBg,
    string BadgeExtOutrosTxt,
    string BadgeFluxoBg,
    string BadgeFluxoTxt)
{
    public string ObterCorPorToken(string tokenSnakeCase) => tokenSnakeCase switch
    {
        "bg_janela" => BgJanela,
        "bg_sidebar" => BgSidebar,
        "bg_card" => BgCard,
        "bg_card_hover" => BgCardHover,
        "borda_card" => BordaCard,
        "destaque_azul" => DestaqueAzul,
        "destaque_azul_hover" => DestaqueAzulHover,
        "destaque_verde" => DestaqueVerde,
        "destaque_verde_hover" => DestaqueVerdeHover,
        "destaque_vermelho" => DestaqueVermelho,
        "destaque_vermelho_hover" => DestaqueVermelhoHover,
        "btn_destaque_txt" => BtnDestaqueTxt,
        "texto_principal" => TextoPrincipal,
        "texto_secundario" => TextoSecundario,
        "texto_escuro" => TextoEscuro,
        "bg_console" => BgConsole,
        "combo_bg" => ComboBg,
        "combo_btn" => ComboBtn,
        "progressbar_bg" => ProgressbarBg,
        "badge_ext_mkv_bg" => BadgeExtMkvBg,
        "badge_ext_mkv_txt" => BadgeExtMkvTxt,
        "badge_ext_outros_bg" => BadgeExtOutrosBg,
        "badge_ext_outros_txt" => BadgeExtOutrosTxt,
        "badge_fluxo_bg" => BadgeFluxoBg,
        "badge_fluxo_txt" => BadgeFluxoTxt,
        _ => TextoPrincipal,
    };
}

/// <summary>
/// Catálogo central dos 4 temas visuais (incluindo MS-DOS fósforo verde).
/// </summary>
public static class CatalogoTemas
{
    private static readonly object LockEstado = new();
    private static string _temaAtivo = "escuro";

    public static readonly FrozenDictionary<string, PaletaTema> Temas =
        new Dictionary<string, PaletaTema>(StringComparer.OrdinalIgnoreCase)
        {
            ["escuro"] = new PaletaTema(
                Chave: "escuro", Nome: "Escuro (Grafite)", ModoAparencia: "Dark",
                BgJanela: "#141414", BgSidebar: "#1c1c1c", BgCard: "#222222", BgCardHover: "#2c2c2c",
                BordaCard: "#333333", BordaLargura: 1, RaioCard: 2, FonteUi: "Segoe UI",
                DestaqueAzul: "#2d6cdf", DestaqueAzulHover: "#2458b8",
                DestaqueVerde: "#287d4e", DestaqueVerdeHover: "#1f633d",
                DestaqueVermelho: "#c93b3b", DestaqueVermelhoHover: "#a62e2e",
                BtnDestaqueTxt: "#ffffff",
                TextoPrincipal: "#e8e8e8", TextoSecundario: "#a0a0a0", TextoEscuro: "#707070",
                BgConsole: "#0f0f0f", ComboBg: "#181818", ComboBtn: "#2c2c2c", ProgressbarBg: "#262626",
                BadgeExtMkvBg: "#1a2636", BadgeExtMkvTxt: "#9ec5fe",
                BadgeExtOutrosBg: "#262626", BadgeExtOutrosTxt: "#d4d4d4",
                BadgeFluxoBg: "#18261f", BadgeFluxoTxt: "#7ee2a8"),
            ["claro"] = new PaletaTema(
                Chave: "claro", Nome: "Claro (Utilitário)", ModoAparencia: "Light",
                BgJanela: "#eaeaea", BgSidebar: "#f5f5f5", BgCard: "#ffffff", BgCardHover: "#e4e4e4",
                BordaCard: "#c8c8c8", BordaLargura: 1, RaioCard: 2, FonteUi: "Segoe UI",
                DestaqueAzul: "#1f5cc7", DestaqueAzulHover: "#174699",
                DestaqueVerde: "#1f6f43", DestaqueVerdeHover: "#175432",
                DestaqueVermelho: "#b82e2e", DestaqueVermelhoHover: "#942222",
                BtnDestaqueTxt: "#ffffff",
                TextoPrincipal: "#141414", TextoSecundario: "#525252", TextoEscuro: "#6e6e6e",
                BgConsole: "#ffffff", ComboBg: "#ffffff", ComboBtn: "#dcdcdc", ProgressbarBg: "#d4d4d4",
                BadgeExtMkvBg: "#dde8f8", BadgeExtMkvTxt: "#153e75",
                BadgeExtOutrosBg: "#e6e6e6", BadgeExtOutrosTxt: "#262626",
                BadgeFluxoBg: "#ddf0e4", BadgeFluxoTxt: "#14532d"),
            ["alto_contraste"] = new PaletaTema(
                Chave: "alto_contraste", Nome: "Alto Contraste", ModoAparencia: "Dark",
                BgJanela: "#000000", BgSidebar: "#000000", BgCard: "#080808", BgCardHover: "#1f1f1f",
                BordaCard: "#ffffff", BordaLargura: 2, RaioCard: 2, FonteUi: "Segoe UI",
                DestaqueAzul: "#00e5ff", DestaqueAzulHover: "#00b4d8",
                DestaqueVerde: "#00ff66", DestaqueVerdeHover: "#00cc55",
                DestaqueVermelho: "#ff4d4d", DestaqueVermelhoHover: "#cc0000",
                BtnDestaqueTxt: "#000000",
                TextoPrincipal: "#ffffff", TextoSecundario: "#ffff00", TextoEscuro: "#ffffff",
                BgConsole: "#000000", ComboBg: "#080808", ComboBtn: "#1f1f1f", ProgressbarBg: "#1f1f1f",
                BadgeExtMkvBg: "#00e5ff", BadgeExtMkvTxt: "#000000",
                BadgeExtOutrosBg: "#ffff00", BadgeExtOutrosTxt: "#000000",
                BadgeFluxoBg: "#ffff00", BadgeFluxoTxt: "#000000"),
            ["ms_dos"] = new PaletaTema(
                Chave: "ms_dos", Nome: "MS-DOS Retrô", ModoAparencia: "Dark",
                BgJanela: "#000000", BgSidebar: "#020a02", BgCard: "#041204", BgCardHover: "#0a2a0a",
                BordaCard: "#1c7a1c", BordaLargura: 2, RaioCard: 0, FonteUi: "Consolas",
                DestaqueAzul: "#26c426", DestaqueAzulHover: "#1c9a1c",
                DestaqueVerde: "#33ff33", DestaqueVerdeHover: "#26c426",
                DestaqueVermelho: "#ff5555", DestaqueVermelhoHover: "#cc0000",
                BtnDestaqueTxt: "#000000",
                TextoPrincipal: "#33ff33", TextoSecundario: "#22b822", TextoEscuro: "#168a16",
                BgConsole: "#000300", ComboBg: "#010d01", ComboBtn: "#0a2a0a", ProgressbarBg: "#0a2a0a",
                BadgeExtMkvBg: "#33ff33", BadgeExtMkvTxt: "#000000",
                BadgeExtOutrosBg: "#26c426", BadgeExtOutrosTxt: "#000000",
                BadgeFluxoBg: "#0a2a0a", BadgeFluxoTxt: "#33ff33"),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static void Inicializar(string? chaveSalva)
    {
        var chave = !string.IsNullOrWhiteSpace(chaveSalva) && Temas.ContainsKey(chaveSalva)
            ? chaveSalva.Trim().ToLowerInvariant()
            : "escuro";
        DefinirTema(chave);
    }

    public static string ObterTemaAtivo()
    {
        lock (LockEstado)
            return _temaAtivo;
    }

    public static PaletaTema ObterPaletaAtiva()
    {
        lock (LockEstado)
            return Temas.TryGetValue(_temaAtivo, out var paleta) ? paleta : Temas["escuro"];
    }

    public static PaletaTema DefinirTema(string chave, Action<string>? persistirPreferencia = null)
    {
        PaletaTema paleta;
        var norm = (chave ?? string.Empty).Trim().ToLowerInvariant();
        if (Temas.TryGetValue(norm, out var encontrada))
        {
            lock (LockEstado)
                _temaAtivo = norm;
            paleta = encontrada;
            persistirPreferencia?.Invoke(norm);
        }
        else
        {
            paleta = ObterPaletaAtiva();
        }
        return paleta;
    }
}
