using Tdl.Domain.Contracts;
using Tdl.Domain.Localization;
using Tdl.Domain.Text;
using Tdl.Domain.Versioning;
using Tdl.Domain.Whisper;

namespace Tdl.Domain.Tests;

public sealed class DomainCoreTests
{
    [Fact]
    public void InfoVersao_MantemFonteUnica()
    {
        Assert.Equal("3.0.0", InfoVersao.Numero);
        Assert.Equal("v3.0.0", InfoVersao.Tag());
        Assert.Contains("3.0.0", InfoVersao.FormatarRotuloSobre("Versão {0}"));
        Assert.Equal("Tradutor — v3.0.0", InfoVersao.TituloJanela("Tradutor"));
    }

    [Theory]
    [InlineData("eng", "en")]
    [InlineData("jpn", "ja")]
    [InlineData("por", "pt")]
    [InlineData("pt-br", "pt")]
    [InlineData("zh", "zh-cn")]
    [InlineData("und", "auto")]
    [InlineData("zxx", "auto")]
    [InlineData("", "auto")]
    public void Idiomas_ParaGoogle_MapeiaCorretamente(string entrada, string esperado)
    {
        Assert.Equal(esperado, Idiomas.ParaGoogle(entrada));
    }

    [Theory]
    [InlineData("pt-br", "pt")]
    [InlineData("Português (pt)", "pt")]
    [InlineData("English (en)", "en")]
    [InlineData("por", "pt")]
    [InlineData("auto", null)]
    [InlineData("invalido_xyz", null)]
    public void Idiomas_NormalizarDestino_SanitizaCorretamente(string entrada, string? esperado)
    {
        Assert.Equal(esperado, Idiomas.NormalizarDestino(entrada));
    }

    [Fact]
    public void Idiomas_DestinoParaMkv_EAbreviacaoLocalizada()
    {
        Assert.Equal(("por", "Português (Brasil)"), Idiomas.DestinoParaMkv("pt-br"));
        Assert.Equal("ING", Idiomas.AbreviarDestino("en", "pt-br"));
        Assert.Equal("英", Idiomas.AbreviarDestino("en", "ja"));
        Assert.Equal("en", Idiomas.NomeParaCodigoDestino("英語 (英)"));
        Assert.Equal("jpn", Idiomas.NomeParaCodigoOrigem("日本語 (日)"));
    }

    [Fact]
    public void ParticionadorTexto_PreservaPontuacaoERecompoe()
    {
        var part = new ParticionadorTexto(limiteCaracteres: 35);
        const string texto = "Primeira frase? Segunda frase! Terceira frase.";
        var blocos = part.Particionar(texto);

        Assert.True(blocos.Count >= 2);
        Assert.All(blocos, b => Assert.True(b.Length <= 35));
        Assert.Contains("?", blocos[0]);

        var traduzidos = blocos.Select(b => $"[{b}]").ToList();
        var recomposto = part.RecomporTexto(texto, blocos, traduzidos);
        Assert.Equal("[Primeira frase? Segunda frase!] [Terceira frase.]", recomposto);
    }

    [Fact]
    public void LimparQuebrasHelper_CompactaEspacosEmN()
    {
        Assert.Equal(@"Ola\NMundo\nFim", LimparQuebrasHelper.Compactar(@"Ola \ N Mundo \ n Fim"));
    }

    [Fact]
    public void ArvoreRecomendacaoWhisper_AjustaMediumParaSmallQuandoVramLimitada()
    {
        var perfil = new PerfilHardwareMidia(
            DuracaoSegundos: 120,
            IdiomaAudio: "jpn",
            CanaisAudio: 6,
            PossuiFundoMusical: true,
            ProporcaoSilencio: 0.02,
            RamLivreGb: 12.0,
            PodeUsarGpu: true,
            VramLivreMb: 1500);

        var (rec, alt, motivo) = ArvoreRecomendacaoWhisper.DecidirModeloPerfil(perfil);
        Assert.Equal("small", rec);
        Assert.Equal("medium", alt);
        Assert.Equal("diag_motivo_gpu_ajuste_vram", motivo);
    }
}
