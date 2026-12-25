namespace Tdl.Presentation.Queue;

/// <summary>
/// Gerenciamento desacoplado (Zero-GUI) do estado da fila de arquivos e modelos Whisper por item.
/// </summary>
public sealed class GerenciadorFila
{
    public static readonly string[] ExtensoesSuportadas =
    [
        ".mkv", ".mp4", ".webm", ".avi", ".wmv", ".srt", ".ass", ".txt",
    ];

    private readonly List<string> _arquivos = [];
    private readonly HashSet<string> _arquivosSemLegenda = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _modelosIaPorArquivo = new(StringComparer.OrdinalIgnoreCase);

    public bool EmExecucao { get; set; }

    public IReadOnlyList<string> Arquivos => [.. _arquivos];

    public IReadOnlySet<string> ArquivosSemLegenda => new HashSet<string>(_arquivosSemLegenda, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> ModelosIaPorArquivo =>
        new Dictionary<string, string>(_modelosIaPorArquivo, StringComparer.OrdinalIgnoreCase);

    public int Count => _arquivos.Count;

    public bool PossuiItens => _arquivos.Count > 0;

    public static bool EhExtensaoValida(string? caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho))
            return false;

        foreach (var ext in ExtensoesSuportadas)
        {
            if (caminho.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public List<string> AdicionarArquivos(IEnumerable<string> caminhos)
    {
        var adicionados = new List<string>();
        foreach (var caminho in caminhos)
        {
            if (string.IsNullOrWhiteSpace(caminho) || !EhExtensaoValida(caminho))
                continue;
            if (!_arquivos.Contains(caminho, StringComparer.OrdinalIgnoreCase))
            {
                _arquivos.Add(caminho);
                adicionados.Add(caminho);
            }
        }
        return adicionados;
    }

    public bool RemoverArquivo(string caminho)
    {
        var idx = _arquivos.FindIndex(f => string.Equals(f, caminho, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
            return false;

        var removido = _arquivos[idx];
        _arquivos.RemoveAt(idx);
        _arquivosSemLegenda.Remove(removido);
        _modelosIaPorArquivo.Remove(removido);
        return true;
    }

    public void Limpar()
    {
        _arquivos.Clear();
        _arquivosSemLegenda.Clear();
        _modelosIaPorArquivo.Clear();
    }

    public void DefinirModeloWhisper(string caminho, string modelo)
    {
        if (!string.IsNullOrWhiteSpace(caminho))
            _modelosIaPorArquivo[caminho] = modelo;
    }

    public string? ObterModeloWhisper(string caminho) =>
        _modelosIaPorArquivo.TryGetValue(caminho, out var modelo) ? modelo : null;

    public void DefinirArquivosSemLegenda(IEnumerable<string> caminhos)
    {
        _arquivosSemLegenda.Clear();
        foreach (var c in caminhos)
        {
            if (!string.IsNullOrWhiteSpace(c))
                _arquivosSemLegenda.Add(c);
        }
    }

    public bool EhSemLegenda(string caminho) => _arquivosSemLegenda.Contains(caminho);

    public string? ResolverCaminhoPorNome(string nomeArquivo)
    {
        if (string.IsNullOrWhiteSpace(nomeArquivo))
            return null;
        if (File.Exists(nomeArquivo))
            return nomeArquivo;

        var alvo = Path.GetFileName(nomeArquivo);
        foreach (var f in _arquivos)
        {
            if (string.Equals(Path.GetFileName(f), alvo, StringComparison.OrdinalIgnoreCase))
                return f;
        }
        return null;
    }
}
