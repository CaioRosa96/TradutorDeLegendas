using System.Collections.Frozen;

namespace Tdl.Domain.Localization;

/// <summary>
/// Mapeamento centralizado de códigos ISO-639-2 (MKV), códigos Google Translate e rótulos localizados.
/// </summary>
public static class Idiomas
{
    private static readonly FrozenDictionary<string, string> MkvParaGoogle =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["eng"] = "en", ["fra"] = "fr", ["fre"] = "fr", ["jpn"] = "ja", ["spa"] = "es",
            ["ger"] = "de", ["deu"] = "de", ["ita"] = "it", ["por"] = "pt", ["rus"] = "ru",
            ["chi"] = "zh-cn", ["zho"] = "zh-cn", ["kor"] = "ko", ["ara"] = "ar", ["tha"] = "th",
            ["pol"] = "pl", ["nld"] = "nl", ["dut"] = "nl", ["tur"] = "tr", ["ces"] = "cs",
            ["cze"] = "cs", ["swe"] = "sv", ["hin"] = "hi", ["vie"] = "vi", ["ind"] = "id",
            ["ukr"] = "uk", ["ell"] = "el", ["gre"] = "el", ["hun"] = "hu", ["ron"] = "ro",
            ["rum"] = "ro", ["dan"] = "da", ["fin"] = "fi", ["nor"] = "no", ["bul"] = "bg",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> ValoresGoogle =
        MkvParaGoogle.Values.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> Indefinidos =
        new[] { "auto", "und", "mis", "mul", "zxx" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, (string CodigoMkv, string NomeTrilha)> DestinoParaMkvMap =
        new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["pt"] = ("por", "Português (Brasil)"),
            ["en"] = ("eng", "English"),
            ["es"] = ("spa", "Español"),
            ["fr"] = ("fra", "Français"),
            ["de"] = ("ger", "Deutsch"),
            ["it"] = ("ita", "Italiano"),
            ["ru"] = ("rus", "Русский"),
            ["ja"] = ("jpn", "日本語"),
            ["ko"] = ("kor", "한국어"),
            ["zh-cn"] = ("chi", "中文 (简体)"),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static readonly string[] DestinosSuportados =
        ["pt", "en", "es", "fr", "de", "it", "ru", "ja", "ko", "zh-cn"];

    private static readonly FrozenSet<string> DestinosSuportadosSet =
        DestinosSuportados.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> VariantesRegionais =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["pt-br"] = "pt", ["pt_br"] = "pt", ["por"] = "pt",
            ["en-us"] = "en", ["en_us"] = "en", ["en-gb"] = "en", ["en_gb"] = "en", ["eng"] = "en",
            ["es-es"] = "es", ["es_es"] = "es", ["es-419"] = "es", ["es_419"] = "es", ["spa"] = "es",
            ["fr-fr"] = "fr", ["fr_fr"] = "fr", ["fra"] = "fr", ["fre"] = "fr",
            ["de-de"] = "de", ["de_de"] = "de", ["ger"] = "de", ["deu"] = "de",
            ["it-it"] = "it", ["it_it"] = "it", ["ita"] = "it",
            ["ru-ru"] = "ru", ["ru_ru"] = "ru", ["rus"] = "ru",
            ["ja-jp"] = "ja", ["ja_jp"] = "ja", ["jpn"] = "ja",
            ["ko-kr"] = "ko", ["ko_kr"] = "ko", ["kor"] = "ko",
            ["zh"] = "zh-cn", ["zh-cn"] = "zh-cn", ["zh_cn"] = "zh-cn", ["zh-hans"] = "zh-cn", ["chi"] = "zh-cn", ["zho"] = "zh-cn",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, IReadOnlyDictionary<string, string>> NomesDestinoMulti =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["pt-br"] = new Dictionary<string, string>
            {
                ["pt"] = "Português (pt)", ["en"] = "Inglês (ing)", ["es"] = "Espanhol (esp)",
                ["ja"] = "Japonês (jap)", ["fr"] = "Francês (fra)", ["de"] = "Alemão (ale)",
                ["it"] = "Italiano (ita)", ["ru"] = "Russo (rus)", ["ko"] = "Coreano (cor)", ["zh-cn"] = "Chinês (chi)",
            },
            ["en"] = new Dictionary<string, string>
            {
                ["en"] = "English (en)", ["pt"] = "Portuguese (pt)", ["es"] = "Spanish (es)",
                ["ja"] = "Japanese (ja)", ["fr"] = "French (fr)", ["de"] = "German (de)",
                ["it"] = "Italian (it)", ["ru"] = "Russian (ru)", ["ko"] = "Korean (ko)", ["zh-cn"] = "Chinese (zh)",
            },
            ["es"] = new Dictionary<string, string>
            {
                ["es"] = "Español (esp)", ["pt"] = "Portugués (por)", ["en"] = "Inglés (ing)",
                ["ja"] = "Japonés (jap)", ["fr"] = "Francés (fra)", ["de"] = "Alemán (ale)",
                ["it"] = "Italiano (ita)", ["ru"] = "Ruso (rus)", ["ko"] = "Coreano (cor)", ["zh-cn"] = "Chino (chi)",
            },
            ["ja"] = new Dictionary<string, string>
            {
                ["ja"] = "日本語 (日)", ["pt"] = "ポルトガル語 (葡)", ["en"] = "英語 (英)",
                ["es"] = "スペイン語 (西)", ["fr"] = "フランス語 (仏)", ["de"] = "ドイツ語 (独)",
                ["it"] = "イタリア語 (伊)", ["ru"] = "ロシア語 (露)", ["ko"] = "韓国語 (韓)", ["zh-cn"] = "中国語 (中)",
            },
            ["zh-cn"] = new Dictionary<string, string>
            {
                ["zh-cn"] = "中文 (中)", ["pt"] = "葡萄牙语 (葡)", ["en"] = "英语 (英)",
                ["es"] = "西班牙语 (西)", ["ja"] = "日语 (日)", ["fr"] = "法语 (法)",
                ["de"] = "德语 (德)", ["it"] = "意大利语 (意)", ["ru"] = "俄语 (俄)", ["ko"] = "韩语 (韩)",
            },
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, IReadOnlyDictionary<string, string>> NomesOrigemMulti =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["pt-br"] = new Dictionary<string, string>
            {
                ["auto"] = "Automático (auto)", ["und"] = "Indefinido no vídeo (ind)",
                ["jpn"] = "Japonês (jap)", ["eng"] = "Inglês (ing)",
                ["por"] = "Português (por)", ["spa"] = "Espanhol (esp)", ["fra"] = "Francês (fra)",
                ["deu"] = "Alemão (ale)", ["ger"] = "Alemão (ale)", ["ita"] = "Italiano (ita)",
                ["rus"] = "Russo (rus)", ["kor"] = "Coreano (cor)", ["chi"] = "Chinês (chi)", ["zho"] = "Chinês (chi)",
            },
            ["en"] = new Dictionary<string, string>
            {
                ["auto"] = "Auto (auto)", ["und"] = "Undefined in video (und)",
                ["jpn"] = "Japanese (jpn)", ["eng"] = "English (eng)",
                ["por"] = "Portuguese (por)", ["spa"] = "Spanish (spa)", ["fra"] = "French (fra)",
                ["deu"] = "German (ger)", ["ger"] = "German (ger)", ["ita"] = "Italian (ita)",
                ["rus"] = "Russian (rus)", ["kor"] = "Korean (kor)", ["chi"] = "Chinese (chi)", ["zho"] = "Chinese (chi)",
            },
            ["es"] = new Dictionary<string, string>
            {
                ["auto"] = "Automático (auto)", ["und"] = "Indefinido en vídeo (ind)",
                ["jpn"] = "Japonés (jap)", ["eng"] = "Inglés (ing)",
                ["por"] = "Portugués (por)", ["spa"] = "Español (esp)", ["fra"] = "Francés (fra)",
                ["deu"] = "Alemán (ale)", ["ger"] = "Alemán (ale)", ["ita"] = "Italiano (ita)",
                ["rus"] = "Ruso (rus)", ["kor"] = "Coreano (cor)", ["chi"] = "Chino (chi)", ["zho"] = "Chino (chi)",
            },
            ["ja"] = new Dictionary<string, string>
            {
                ["auto"] = "自動検出 (自動)", ["und"] = "動画内で未定義 (未定)",
                ["jpn"] = "日本語 (日)", ["eng"] = "英語 (英)",
                ["por"] = "ポルトガル語 (葡)", ["spa"] = "スペイン語 (西)", ["fra"] = "フランス語 (仏)",
                ["deu"] = "ドイツ語 (独)", ["ger"] = "ドイツ語 (独)", ["ita"] = "イタリア語 (伊)",
                ["rus"] = "ロシア語 (露)", ["kor"] = "韓国語 (韓)", ["chi"] = "中国語 (中)", ["zho"] = "中国語 (中)",
            },
            ["zh-cn"] = new Dictionary<string, string>
            {
                ["auto"] = "自动检测 (自动)", ["und"] = "视频未定义语言 (未定)",
                ["chi"] = "中文 (中)", ["zho"] = "中文 (中)",
                ["eng"] = "英语 (英)", ["jpn"] = "日语 (日)", ["por"] = "葡萄牙语 (葡)",
                ["spa"] = "西班牙语 (西)", ["fra"] = "法语 (法)", ["deu"] = "德语 (德)",
                ["ger"] = "德语 (德)", ["ita"] = "意大利语 (意)", ["rus"] = "俄语 (俄)", ["kor"] = "韩语 (韩)",
            },
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] CodigosOrigemPadrao =
        ["auto", "por", "eng", "jpn", "spa", "fra", "deu", "ita", "rus", "kor", "chi"];

    public static string ParaGoogle(string? codigo)
    {
        if (string.IsNullOrWhiteSpace(codigo))
            return "auto";
        var limpo = codigo.Trim().ToLowerInvariant();
        if (Indefinidos.Contains(limpo))
            return "auto";
        if (VariantesRegionais.TryGetValue(limpo, out var variante))
            return variante;
        if (ValoresGoogle.Contains(limpo))
            return limpo;
        return MkvParaGoogle.TryGetValue(limpo, out var mapeado) ? mapeado : "auto";
    }

    public static string? NormalizarDestino(string? codigo)
    {
        if (string.IsNullOrWhiteSpace(codigo))
            return null;
        var limpo = codigo.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(limpo) || Indefinidos.Contains(limpo))
            return null;
        if (DestinosSuportadosSet.Contains(limpo))
            return limpo;

        var codUi = NomeParaCodigoDestino(limpo);
        if (DestinosSuportadosSet.Contains(codUi))
            return codUi;

        var codGoogle = ParaGoogle(limpo);
        return DestinosSuportadosSet.Contains(codGoogle) ? codGoogle : null;
    }

    public static bool EhDestinoSuportado(string? codigo) => NormalizarDestino(codigo) is not null;

    public static (string CodigoMkv, string NomeTrilha) DestinoParaMkv(string? codigoGoogle)
    {
        var norm = NormalizarDestino(codigoGoogle) ?? (codigoGoogle?.Trim().ToLowerInvariant() ?? string.Empty);
        if (DestinoParaMkvMap.TryGetValue(norm, out var info))
            return info;
        return (string.IsNullOrEmpty(norm) ? "und" : norm, string.IsNullOrEmpty(norm) ? "Legenda" : norm.ToUpperInvariant());
    }

    public static IReadOnlyList<string> OpcoesOrigemPadrao() => CodigosOrigemPadrao;

    public static IReadOnlyList<string> OpcoesDestinoExibicao(string? idiomaUi = null)
    {
        var mapa = ObterMapaDestino(idiomaUi);
        return mapa.Values.ToList();
    }

    public static string RotularDestino(string? codigo, string? idiomaUi = null)
    {
        var cod = (string.IsNullOrWhiteSpace(codigo) ? "pt" : codigo).Trim().ToLowerInvariant();
        var mapa = ObterMapaDestino(idiomaUi);
        return mapa.TryGetValue(cod, out var rotulo) ? rotulo : $"{cod.ToUpperInvariant()} ({cod})";
    }

    public static string AbreviarDestino(string? codigo, string? idiomaUi = null)
    {
        var rotulo = RotularDestino(codigo, idiomaUi);
        var idxIni = rotulo.LastIndexOf('(');
        var idxFim = rotulo.IndexOf(')', idxIni + 1);
        if (idxIni >= 0 && idxFim > idxIni)
            return rotulo[(idxIni + 1)..idxFim].Trim().ToUpperInvariant();
        return (string.IsNullOrWhiteSpace(codigo) ? "PT" : codigo).ToUpperInvariant();
    }

    public static string NomeParaCodigoDestino(string? nomeOuCodigo) =>
        ResolverCodigoPorRotulo(nomeOuCodigo, NomesDestinoMulti, "pt");

    public static string RotularOrigem(string? codigoMkv, string? idiomaUi = null)
    {
        var cod = (string.IsNullOrWhiteSpace(codigoMkv) ? "auto" : codigoMkv).Trim().ToLowerInvariant();
        var mapa = NomesOrigemMulti.TryGetValue(idiomaUi ?? "pt-br", out var m)
            ? m
            : NomesOrigemMulti["pt-br"];
        return mapa.TryGetValue(cod, out var rotulo) ? rotulo : $"{cod.ToUpperInvariant()} ({cod})";
    }

    public static string NomeParaCodigoOrigem(string? nomeOuCodigo) =>
        ResolverCodigoPorRotulo(nomeOuCodigo, NomesOrigemMulti, "auto");

    private static IReadOnlyDictionary<string, string> ObterMapaDestino(string? idiomaUi) =>
        NomesDestinoMulti.TryGetValue(idiomaUi ?? "pt-br", out var m)
            ? m
            : NomesDestinoMulti["pt-br"];

    private static string ResolverCodigoPorRotulo(
        string? nomeOuCodigo,
        FrozenDictionary<string, IReadOnlyDictionary<string, string>> mapas,
        string padrao)
    {
        if (string.IsNullOrWhiteSpace(nomeOuCodigo))
            return padrao;
        var val = nomeOuCodigo.Trim();
        var lower = val.ToLowerInvariant();

        foreach (var mapa in mapas.Values)
        {
            foreach (var (cod, nome) in mapa)
            {
                if (val == nome || lower == cod)
                    return cod;
            }
        }

        var idxIni = val.LastIndexOf('(');
        var idxFim = val.IndexOf(')', idxIni + 1);
        if (idxIni >= 0 && idxFim > idxIni)
        {
            var abrev = val[(idxIni + 1)..idxFim].Trim().ToLowerInvariant();
            var sufixo = $"({abrev})";
            foreach (var mapa in mapas.Values)
            {
                foreach (var (cod, nome) in mapa)
                {
                    if (nome.EndsWith(sufixo, StringComparison.OrdinalIgnoreCase))
                        return cod;
                }
            }
            return abrev;
        }

        return lower;
    }
}
