using System.Buffers.Binary;
using System.IO.Compression;

namespace Tdl.Adapters.Media.Whisper;

/// <summary>
/// Metadados de um modelo standalone Mozilla Whisperfile do catálogo oficial.
/// </summary>
public sealed record ModeloWhisperInfo(
    string Id,
    string Executavel,
    string TamanhoAprox,
    string Url,
    string ChaveNomeI18n,
    string NomePesoGgml);

/// <summary>
/// Gerencia catálogo, download atômico e extração de pesos ggml-*.bin (incluindo .llamafile PE+ZIP).
/// </summary>
public sealed class RepositorioModelosWhisper
{
    public static readonly IReadOnlyList<ModeloWhisperInfo> CatalogoModelos =
    [
        new("tiny", "whisper-tiny.exe", "83 MB", "https://huggingface.co/Mozilla/whisperfile/resolve/main/whisper-tiny.llamafile", "whisper_mod_tiny", "ggml-tiny.bin"),
        new("small", "whisper-small.exe", "474 MB", "https://huggingface.co/Mozilla/whisperfile/resolve/main/whisper-small.llamafile", "whisper_mod_small", "ggml-small.bin"),
        new("medium", "whisper-medium.exe", "1.7 GB", "https://huggingface.co/Mozilla/whisperfile/resolve/main/whisper-medium.llamafile", "whisper_mod_medium", "ggml-medium.bin"),
        new("large-v3", "whisper-large-v3.exe", "3.1 GB", "https://huggingface.co/Mozilla/whisperfile/resolve/main/whisper-large-v3.llamafile", "whisper_mod_large", "ggml-large-v3.bin"),
    ];

    public static readonly string[] NomesPadrao =
    [
        "whisper-small.exe",
        "whisper-base.exe",
        "whisper-medium.exe",
        "whisper-large-v3.exe",
        "whisperfile.exe",
        "whisper-tiny.exe",
    ];

    private readonly string _diretorioExecucao;
    private readonly HttpClient _http;

    public RepositorioModelosWhisper(string? diretorioExecucao = null, HttpClient? httpClient = null)
    {
        _diretorioExecucao = diretorioExecucao ?? AppContext.BaseDirectory;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
    }

    public string ObterPastaBin() => Path.Combine(_diretorioExecucao, "bin");

    public static ModeloWhisperInfo? ObterInfoModelo(string? idModelo) =>
        CatalogoModelos.FirstOrDefault(m => string.Equals(m.Id, idModelo, StringComparison.OrdinalIgnoreCase));

    public string? CaminhoModelo(string idModelo)
    {
        var info = ObterInfoModelo(idModelo);
        if (info is null)
            return null;

        foreach (var sub in new[] { "bin", "mkvtoolnix" })
        {
            var cand = Path.Combine(_diretorioExecucao, sub, info.Executavel);
            if (File.Exists(cand) && new FileInfo(cand).Length > 1024)
                return Path.GetFullPath(cand);
        }
        return null;
    }

    public bool EstaModeloInstalado(string idModelo) => CaminhoModelo(idModelo) is not null;

    public string? CaminhoPesoGgml(string idModelo)
    {
        var info = ObterInfoModelo(idModelo);
        if (info is null)
            return null;

        foreach (var sub in new[] { "bin", "mkvtoolnix" })
        {
            var cand = Path.Combine(_diretorioExecucao, sub, info.NomePesoGgml);
            if (File.Exists(cand) && new FileInfo(cand).Length > 1024)
                return Path.GetFullPath(cand);
        }
        return null;
    }

    public string GarantirArquivoModeloGgml(string idModelo, Action<long, long>? progressoCb = null, CancellationToken ct = default)
    {
        var existente = CaminhoPesoGgml(idModelo);
        if (existente is not null)
            return existente;

        var info = ObterInfoModelo(idModelo)
            ?? throw new ArgumentException($"Modelo Whisperfile desconhecido: {idModelo}", nameof(idModelo));

        var caminhoExe = CaminhoModelo(idModelo)
            ?? throw new FileNotFoundException($"Executável do modelo '{idModelo}' não encontrado em bin/.");

        return ExtrairPesoGgmlDePacote(caminhoExe, info.NomePesoGgml, ObterPastaBin(), progressoCb, ct);
    }

    public static string ExtrairPesoGgmlDePacote(
        string caminhoPacote,
        string nomeGgml,
        string pastaDestino,
        Action<long, long>? progressoCb = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(pastaDestino);
        var destinoFinal = Path.Combine(pastaDestino, nomeGgml);
        var destinoPart = $"{destinoFinal}.part";

        try
        {
            using (var fs = new FileStream(caminhoPacote, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var baseOffset = DetectarOffsetZipEmPacoteHibrido(fs);
                using Stream zipStream = baseOffset > 0 ? new SubReadOnlyStream(fs, baseOffset) : fs;
                using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);

                var entrada = archive.Entries.FirstOrDefault(e =>
                    !string.IsNullOrEmpty(e.Name)
                    && (string.Equals(e.FullName, nomeGgml, StringComparison.Ordinal)
                        || e.FullName.EndsWith($"/{nomeGgml}", StringComparison.Ordinal)));

                if (entrada is null)
                    throw new FileNotFoundException($"Peso '{nomeGgml}' não encontrado dentro de '{Path.GetFileName(caminhoPacote)}'.");

                var total = entrada.Length;
                long copiados = 0;
                var buffer = new byte[1024 * 1024];

                using var origem = entrada.Open();
                using var destino = new FileStream(destinoPart, FileMode.Create, FileAccess.Write, FileShare.None);

                int lidos;
                while ((lidos = origem.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    destino.Write(buffer, 0, lidos);
                    copiados += lidos;
                    if (total > 0)
                        progressoCb?.Invoke(copiados, total);
                }
                destino.Flush(flushToDisk: true);
            }

            File.Move(destinoPart, destinoFinal, overwrite: true);
            return Path.GetFullPath(destinoFinal);
        }
        catch
        {
            if (File.Exists(destinoPart))
            {
                try { File.Delete(destinoPart); } catch (IOException) { }
            }
            throw;
        }
    }

    public async Task<string> BaixarModeloAsync(
        string idModelo,
        Action<long, long>? progressoCb = null,
        CancellationToken ct = default)
    {
        var info = ObterInfoModelo(idModelo)
            ?? throw new ArgumentException($"Modelo Whisperfile desconhecido: {idModelo}", nameof(idModelo));

        var pastaBin = ObterPastaBin();
        Directory.CreateDirectory(pastaBin);
        var destinoFinal = Path.Combine(pastaBin, info.Executavel);
        var destinoPart = $"{destinoFinal}.part";

        try
        {
            using var resp = await _http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            var total = resp.Content.Headers.ContentLength ?? 0L;
            long baixados = 0;
            var buffer = new byte[256 * 1024];

            await using (var origem = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var destino = new FileStream(destinoPart, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                int lidos;
                while ((lidos = await origem.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await destino.WriteAsync(buffer.AsMemory(0, lidos), ct).ConfigureAwait(false);
                    baixados += lidos;
                    if (total > 0)
                        progressoCb?.Invoke(baixados, total);
                }
                await destino.FlushAsync(ct).ConfigureAwait(false);
            }

            File.Move(destinoPart, destinoFinal, overwrite: true);
            return Path.GetFullPath(destinoFinal);
        }
        catch
        {
            if (File.Exists(destinoPart))
            {
                try { File.Delete(destinoPart); } catch (IOException) { }
            }
            throw;
        }
    }

    private static long DetectarOffsetZipEmPacoteHibrido(FileStream fs)
    {
        const int maxTail = 65535 + 22;
        var tailLen = (int)Math.Min(fs.Length, maxTail);
        if (tailLen < 22)
            return 0;

        fs.Seek(-tailLen, SeekOrigin.End);
        var tail = new byte[tailLen];
        var read = fs.Read(tail, 0, tailLen);
        var tailStart = fs.Length - read;

        for (var i = read - 22; i >= 0; i--)
        {
            if (tail[i] == 0x50 && tail[i + 1] == 0x4B && tail[i + 2] == 0x05 && tail[i + 3] == 0x06)
            {
                var eocdPos = tailStart + i;
                var cdSize = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i + 12, 4));
                var cdOffset = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i + 16, 4));
                var baseOffset = eocdPos - cdSize - cdOffset;
                return baseOffset > 0 && baseOffset < fs.Length ? baseOffset : 0;
            }
        }

        return 0;
    }

    private sealed class SubReadOnlyStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _baseOffset;

        public SubReadOnlyStream(Stream inner, long baseOffset)
        {
            _inner = inner;
            _baseOffset = baseOffset;
            _inner.Position = baseOffset;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => Math.Max(0, _inner.Length - _baseOffset);
        public override long Position
        {
            get => _inner.Position - _baseOffset;
            set => _inner.Position = _baseOffset + value;
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin)
        {
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => Position + offset,
                SeekOrigin.End => Length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };
            Position = target;
            return Position;
        }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
