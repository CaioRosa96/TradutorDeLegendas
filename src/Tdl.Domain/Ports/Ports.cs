using Tdl.Domain.Contracts;
using Tdl.Domain.Subtitles;

namespace Tdl.Domain.Ports;

/// <summary>
/// Contrato abstrato para motores plugáveis de tradução.
/// </summary>
public interface ITradutor
{
    string IdentificadorCache { get; }

    Task<string> TraduzirAsync(string texto, string srcLang, string destLang, CancellationToken ct = default);
}

/// <summary>
/// Contrato abstrato para motores locais de transcrição de áudio (ASR).
/// </summary>
public interface ITranscritor
{
    bool EstaDisponivel();

    Task<ResultadoTranscricao> TranscreverAsync(string caminhoAudio, string idioma = "auto", CancellationToken ct = default);
}

/// <summary>
/// Porta do escudo anti-alucinação (tags ASS/HTML e termos do glossário).
/// </summary>
public interface IEscudoTagsPort
{
    LinhaProtegida Proteger(string texto, int idLinha = 0);

    string Restaurar(string textoTraduzido, LinhaProtegida payload);
}

/// <summary>
/// Porta para persistência e recuperação de cache de traduções.
/// </summary>
public interface ICacheTraducaoPort
{
    string? Get(string texto, string srcLang, string destLang, string provedor = "google");

    void Put(string texto, string srcLang, string destLang, string textoTraduzido, string provedor = "google");

    Dictionary<string, string> GetMany(IReadOnlyList<string> textos, string srcLang, string destLang, string provedor = "google");

    void PutMany(IReadOnlyDictionary<string, string> itens, string srcLang = "auto", string destLang = "pt", string provedor = "google");

    long ContarTraducoes();

    long ObterTamanhoBytes();

    void LimparTudo();

    int ObterVersaoSchema();
}

/// <summary>
/// Porta formal para interação com o usuário (diálogos, confirmações e progresso).
/// </summary>
public interface IInteracaoUsuarioPort
{
    void Log(string mensagem);

    void Progresso(int atual, int total);

    bool ConfirmarSobrescrita(string nomesArquivos);

    string EscolherFormatoSaida(string nomeArquivo, string extensao);

    bool SolicitarDependencias();

    bool AutorizarWhisper(string nomeArquivo);

    void AoConcluir();
}

/// <summary>
/// Porta de busca de entidades e nomes próprios para enriquecimento de glossários.
/// </summary>
public interface IBuscadorEntidadesPort
{
    Task<IReadOnlyList<string>> BuscarNomesPropriosAsync(string tituloObra, CancellationToken ct = default);
}

/// <summary>
/// Porta para inspeção, extração e multiplexação de contêineres multimídia.
/// </summary>
public interface IManipuladorMidiaPort
{
    bool DependenciasDisponiveis();

    string? ObterCaminhoMkvToolNix();

    string? ObterCaminhoFfmpeg();

    IReadOnlyList<TrilhaMidia> ListarTrilhas(string arquivo);

    IReadOnlyList<string> ListarIdiomasLegendas(IReadOnlyList<string> arquivos);

    HashSet<string> IdentificarVideosSemLegenda(IReadOnlyList<string> arquivos);

    (string CaminhoLegenda, string IdiomaReal) ExtrairLegenda(
        string video,
        string pastaDestino,
        string? idiomaPreferido,
        Action<string> logger);

    (string CaminhoAudio, string IdiomaReal) ExtrairAudio(
        string video,
        string pastaDestino,
        string? idiomaPreferido,
        Action<string> logger);

    string EmbutirLegenda(
        string video,
        string legenda,
        string saida,
        string idiomaDestino,
        Action<string> logger);
}

/// <summary>
/// Porta para leitura e escrita atômica de arquivos de legenda.
/// </summary>
public interface ILeitorLegendasPort
{
    DocumentoLegenda Carregar(string caminho);

    void SalvarAtomico(DocumentoLegenda documento, string caminhoDestino);
}

/// <summary>
/// Porta para detecção de hardware GPU e validação de orçamento VRAM.
/// </summary>
public interface IDetectorHardwareGpuPort
{
    InfoGpu Detectar();

    (bool Cabe, string Motivo) CabeNaVram(string modeloId, InfoGpu infoGpu);
}
