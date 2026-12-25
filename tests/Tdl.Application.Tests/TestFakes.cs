using Tdl.Domain.Contracts;
using Tdl.Domain.Ports;
using Tdl.Domain.Subtitles;

namespace Tdl.Application.Tests;

internal sealed class FakeTradutor : ITradutor
{
    private readonly Func<string, string, string, string> _handler;

    public string IdentificadorCache { get; }
    public List<string> Chamadas { get; } = [];

    public FakeTradutor(Func<string, string, string, string>? handler = null, string idCache = "google")
    {
        _handler = handler ?? ((t, _, _) => $"[PT]{t}");
        IdentificadorCache = idCache;
    }

    public Task<string> TraduzirAsync(string texto, string srcLang, string destLang, CancellationToken ct = default)
    {
        Chamadas.Add(texto);
        return Task.FromResult(_handler(texto, srcLang, destLang));
    }
}

internal sealed class FakeCacheTraducao : ICacheTraducaoPort
{
    private readonly Dictionary<string, string> _store = new(StringComparer.Ordinal);
    public List<string> ChavesGravadas => _store.Keys.ToList();

    private static string Chave(string texto, string src, string dest, string prov) => $"{prov}|{src}|{dest}|{texto}";

    public string? Get(string texto, string srcLang, string destLang, string provedor = "google") =>
        _store.TryGetValue(Chave(texto, srcLang, destLang, provedor), out var v) ? v : null;

    public void Put(string texto, string srcLang, string destLang, string textoTraduzido, string provedor = "google") =>
        _store[Chave(texto, srcLang, destLang, provedor)] = textoTraduzido;

    public Dictionary<string, string> GetMany(IReadOnlyList<string> textos, string srcLang, string destLang, string provedor = "google")
    {
        var res = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var t in textos)
        {
            if (_store.TryGetValue(Chave(t, srcLang, destLang, provedor), out var v))
                res[t] = v;
        }
        return res;
    }

    public void PutMany(IReadOnlyDictionary<string, string> itens, string srcLang = "auto", string destLang = "pt", string provedor = "google")
    {
        foreach (var (k, v) in itens)
            _store[Chave(k, srcLang, destLang, provedor)] = v;
    }

    public long ContarTraducoes() => _store.Count;
    public long ObterTamanhoBytes() => _store.Count * 64L;
    public void LimparTudo() => _store.Clear();
    public int ObterVersaoSchema() => 1;
}

internal sealed class FakeLeitorLegendas : ILeitorLegendasPort
{
    public DocumentoLegenda Documento { get; set; }
    public string? UltimoDestinoSalvo { get; private set; }
    public int VezesSalvo { get; private set; }

    public FakeLeitorLegendas(DocumentoLegenda doc) => Documento = doc;

    public DocumentoLegenda Carregar(string caminho) => Documento;

    public void SalvarAtomico(DocumentoLegenda documento, string caminhoDestino)
    {
        UltimoDestinoSalvo = caminhoDestino;
        VezesSalvo++;
        File.WriteAllText(caminhoDestino, "FAKE_SUB_OUTPUT");
    }
}

internal sealed class FakeManipuladorMidia : IManipuladorMidiaPort
{
    public bool Disponivel { get; set; } = true;
    public int VezesEmbutido { get; private set; }
    public string? UltimoVideoSaida { get; private set; }

    public bool DependenciasDisponiveis() => Disponivel;
    public string? ObterCaminhoMkvToolNix() => Disponivel ? "C:/MKVToolNix" : null;
    public string? ObterCaminhoFfmpeg() => "C:/ffmpeg/ffmpeg.exe";
    public IReadOnlyList<TrilhaMidia> ListarTrilhas(string arquivo) => [new TrilhaMidia(0, "subtitles", "eng", "SRT", ".srt")];
    public IReadOnlyList<string> ListarIdiomasLegendas(IReadOnlyList<string> arquivos) => ["eng"];
    public HashSet<string> IdentificarVideosSemLegenda(IReadOnlyList<string> arquivos) => [];

    public (string CaminhoLegenda, string IdiomaReal) ExtrairLegenda(string video, string pastaDestino, string? idiomaPreferido, Action<string> logger)
    {
        var path = Path.Combine(pastaDestino, $"{Path.GetFileNameWithoutExtension(video)}_ORIGINAL.srt");
        Directory.CreateDirectory(pastaDestino);
        File.WriteAllText(path, "1\n00:00:01,000 --> 00:00:02,000\nHello\n");
        return (path, "eng");
    }

    public (string CaminhoAudio, string IdiomaReal) ExtrairAudio(string video, string pastaDestino, string? idiomaPreferido, Action<string> logger)
    {
        var path = Path.Combine(pastaDestino, $"{Path.GetFileNameWithoutExtension(video)}_ORIGINAL_AUDIO.wav");
        File.WriteAllBytes(path, [1, 2, 3]);
        return (path, "jpn");
    }

    public string EmbutirLegenda(string video, string legenda, string saida, string idiomaDestino, Action<string> logger)
    {
        VezesEmbutido++;
        UltimoVideoSaida = saida;
        File.WriteAllBytes(saida, [1, 2, 3]);
        return saida;
    }
}
