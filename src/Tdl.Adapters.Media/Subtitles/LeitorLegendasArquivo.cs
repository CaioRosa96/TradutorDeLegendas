using System.Text;
using Tdl.Domain.Ports;
using Tdl.Domain.Subtitles;

namespace Tdl.Adapters.Media.Subtitles;

/// <summary>
/// Adaptador de leitura com fallback de encoding (UTF-8 BOM/UTF-16 -> UTF-8 estrito -> Windows-1252)
/// e gravação atômica UTF-8 sem BOM compatível com pysubs2.
/// </summary>
public sealed class LeitorLegendasArquivo : ILeitorLegendasPort
{
    private static readonly UTF8Encoding Utf8Estrito = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding Utf8SemBom = new(encoderShouldEmitUTF8Identifier: false);

    static LeitorLegendasArquivo()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public DocumentoLegenda Carregar(string caminho)
    {
        var bytes = File.ReadAllBytes(caminho);
        var conteudo = DecodificarComFallback(bytes);
        var formato = AutodetectarFormato(conteudo, Path.GetExtension(caminho));

        return formato switch
        {
            FormatoLegenda.Ass => AssSsaSubtitleCodec.Parse(conteudo, FormatoLegenda.Ass),
            FormatoLegenda.Ssa => AssSsaSubtitleCodec.Parse(conteudo, FormatoLegenda.Ssa),
            FormatoLegenda.Srt => SrtSubtitleCodec.Parse(conteudo),
            FormatoLegenda.Tmp => TmpSubtitleCodec.Parse(conteudo),
            FormatoLegenda.MicroDvd => MicroDvdAndMpl2Codecs.ParseMicroDvd(conteudo),
            FormatoLegenda.Mpl2 => MicroDvdAndMpl2Codecs.ParseMpl2(conteudo),
            _ => throw new NotSupportedException($"Formato de legenda não suportado: {caminho}"),
        };
    }

    public void SalvarAtomico(DocumentoLegenda documento, string caminhoDestino)
    {
        var dirPai = Path.GetDirectoryName(Path.GetFullPath(caminhoDestino));
        var ext = Path.GetExtension(caminhoDestino);
        var extEfetiva = string.IsNullOrEmpty(ext) ? ".srt" : ext;
        var baseSemExt = caminhoDestino[..^ext.Length];
        var destinoTmp = $"{baseSemExt}.tmp_{Environment.ProcessId}_{Environment.CurrentManagedThreadId}{extEfetiva}";

        if (!string.IsNullOrWhiteSpace(dirPai))
            Directory.CreateDirectory(dirPai);

        var conteudo = SerializarPorExtensao(documento, extEfetiva);

        try
        {
            using (var fs = new FileStream(destinoTmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(fs, Utf8SemBom))
            {
                writer.Write(conteudo);
                writer.Flush();
                fs.Flush(flushToDisk: true);
            }

            File.Move(destinoTmp, caminhoDestino, overwrite: true);
        }
        catch
        {
            if (File.Exists(destinoTmp))
            {
                try
                {
                    File.Delete(destinoTmp);
                }
                catch (IOException)
                {
                }
            }
            throw;
        }
    }

    public static string SerializarPorExtensao(DocumentoLegenda doc, string extensao) =>
        extensao.ToLowerInvariant() switch
        {
            ".ass" => AssSsaSubtitleCodec.Serialize(doc, FormatoLegenda.Ass),
            ".ssa" => AssSsaSubtitleCodec.Serialize(doc, FormatoLegenda.Ssa),
            ".srt" => SrtSubtitleCodec.Serialize(doc),
            ".txt" => TmpSubtitleCodec.Serialize(doc),
            ".sub" => MicroDvdAndMpl2Codecs.SerializeMicroDvd(doc),
            _ => SrtSubtitleCodec.Serialize(doc),
        };

    public static FormatoLegenda AutodetectarFormato(string conteudo, string? extensaoHint = null)
    {
        if (AssSsaSubtitleCodec.PareceFormato(conteudo))
            return string.Equals(extensaoHint, ".ssa", StringComparison.OrdinalIgnoreCase)
                ? FormatoLegenda.Ssa
                : FormatoLegenda.Ass;
        if (SrtSubtitleCodec.PareceFormato(conteudo))
            return FormatoLegenda.Srt;
        if (TmpSubtitleCodec.PareceFormato(conteudo))
            return FormatoLegenda.Tmp;
        if (MicroDvdAndMpl2Codecs.PareceMicroDvd(conteudo))
            return FormatoLegenda.MicroDvd;
        if (MicroDvdAndMpl2Codecs.PareceMpl2(conteudo))
            return FormatoLegenda.Mpl2;

        return extensaoHint?.ToLowerInvariant() switch
        {
            ".ass" => FormatoLegenda.Ass,
            ".ssa" => FormatoLegenda.Ssa,
            ".txt" => FormatoLegenda.Tmp,
            ".sub" => FormatoLegenda.MicroDvd,
            _ => FormatoLegenda.Srt,
        };
    }

    public static string DecodificarComFallback(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        try
        {
            return Utf8Estrito.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }
}
