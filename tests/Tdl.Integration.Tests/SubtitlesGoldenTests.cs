using System.Text;
using System.Text.Json;
using Tdl.Adapters.Media.Subtitles;
using Tdl.Domain.Subtitles;

namespace Tdl.Integration.Tests;

public sealed class SubtitlesGoldenTests
{
    public sealed record EventoGolden(
        string Type,
        long StartMs,
        long EndMs,
        string Style,
        string Name,
        int MarginL,
        int MarginR,
        int MarginV,
        string Effect,
        string Text,
        int Layer);

    public sealed record SubtitleGolden(
        string Arquivo,
        string FormatoPysubs2,
        List<EventoGolden> Eventos,
        string SaidaSerializada);

    [Theory]
    [InlineData("sample_complex.ass")]
    [InlineData("sample_complex.srt")]
    [InlineData("sample_tmp.txt")]
    public void LeitorLegendas_Reproduz100PorCentoPysubs2Golden(string nomeArquivo)
    {
        var pasta = Path.Combine(AppContext.BaseDirectory, "GoldenData", "subtitles_golden");
        var caminhoIn = Path.Combine(pasta, nomeArquivo);
        var caminhoGolden = Path.Combine(pasta, $"{nomeArquivo}.golden.json");

        var golden = JsonSerializer.Deserialize<SubtitleGolden>(
            File.ReadAllText(caminhoGolden, Encoding.UTF8),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;

        var leitor = new LeitorLegendasArquivo();
        var doc = leitor.Carregar(caminhoIn);

        Assert.Equal(golden.Eventos.Count, doc.Eventos.Count);
        for (var i = 0; i < golden.Eventos.Count; i++)
        {
            var esp = golden.Eventos[i];
            var obt = doc.Eventos[i];
            Assert.Equal(esp.Type, obt.Tipo);
            Assert.Equal(esp.StartMs, obt.InicioMs);
            Assert.Equal(esp.EndMs, obt.FimMs);
            Assert.Equal(esp.Style, obt.Estilo);
            Assert.Equal(esp.Name, obt.Nome);
            Assert.Equal(esp.Effect, obt.Efeito);
            Assert.Equal(esp.Text, obt.Texto);
            Assert.Equal(esp.Layer, obt.Camada);
        }

        var tmpOut = Path.Combine(Path.GetTempPath(), $"tdl_sub_golden_{Guid.NewGuid():N}{Path.GetExtension(nomeArquivo)}");
        try
        {
            leitor.SalvarAtomico(doc, tmpOut);
            var saidaObtida = File.ReadAllText(tmpOut, Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);
            var saidaEsperada = golden.SaidaSerializada.Replace("\r\n", "\n", StringComparison.Ordinal);
            Assert.Equal(saidaEsperada, saidaObtida);
        }
        finally
        {
            if (File.Exists(tmpOut)) File.Delete(tmpOut);
        }
    }

    [Fact]
    public void LeitorLegendas_FazFallbackWindows1252()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes1252 = Encoding.GetEncoding(1252).GetBytes("1\n00:00:01,000 --> 00:00:02,000\nAção e café!\n");
        var texto = LeitorLegendasArquivo.DecodificarComFallback(bytes1252);
        Assert.Contains("Ação e café!", texto);
        Assert.Equal(FormatoLegenda.Srt, LeitorLegendasArquivo.AutodetectarFormato(texto));
    }
}
