using System.Net;
using System.Text;
using Tdl.Adapters.Translation.AniList;
using Tdl.Adapters.Translation.Configuration;
using Tdl.Adapters.Translation.Providers;
using Tdl.Adapters.Translation.Resilience;
using Tdl.Domain.Exceptions;

namespace Tdl.Integration.Tests;

public sealed class TranslationIntegrationTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
    {
        public int Chamadas { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Chamadas++;
            return Task.FromResult(fn(request));
        }
    }

    [Fact]
    public void ConfiguracaoAmbiente_SanitizaTodosOsPadroesDeSegredo()
    {
        const string bruto = "Authorization: Bearer abc123xyz DeepL-Auth-Key secret-key:fx x-goog-api-key: AIzaSyTest https://x?key=mysecret&a=1";
        var limpo = ConfiguracaoAmbienteSegura.SanitizarErroHttp(bruto, ["abc123xyz"]);

        Assert.DoesNotContain("abc123xyz", limpo);
        Assert.DoesNotContain("secret-key:fx", limpo);
        Assert.DoesNotContain("AIzaSyTest", limpo);
        Assert.DoesNotContain("mysecret", limpo);
        Assert.Contains("[REDACTED]", limpo);
    }

    [Fact]
    public void DisjuntorRede_SondaUnicaHalfOpenELiberacaoEmAborto()
    {
        var agora = DateTimeOffset.UtcNow;
        var cb = new DisjuntorRede(failureThreshold: 2, recoveryTimeout: TimeSpan.FromSeconds(10), clock: () => agora);

        cb.RegistrarFalha();
        cb.RegistrarFalha();
        Assert.True(cb.EstaAberto);
        Assert.Throws<ExcecaoDisjuntorAberto>(() => cb.Verificar());

        agora = agora.AddSeconds(11);
        Assert.True(cb.Verificar());
        Assert.Throws<ExcecaoDisjuntorAberto>(() => cb.Verificar());

        cb.LiberarSondaInterrompida();
        Assert.True(cb.EstaAberto);

        agora = agora.AddSeconds(11);
        Assert.True(cb.Verificar());
        cb.RegistrarSucesso();
        Assert.False(cb.EstaAberto);
        Assert.Equal(0, cb.ContagemFalhas);
    }

    [Fact]
    public async Task MotorGoogle_TraduzETrata401SemRetry()
    {
        var handlerOk = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""[[["Olá ","Hello ",null,null,1],["mundo","world",null,null,1]]]""", Encoding.UTF8, "application/json"),
        });
        var googleOk = new MotorTraducaoGoogle(httpClient: new HttpClient(handlerOk), delayFunc: _ => Task.CompletedTask);
        Assert.Equal("Olá mundo", await googleOk.TraduzirAsync("Hello world", "en", "pt"));

        var handler401 = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var google401 = new MotorTraducaoGoogle(maxRetries: 3, httpClient: new HttpClient(handler401), delayFunc: _ => Task.CompletedTask);
        await Assert.ThrowsAsync<ExcecaoAutenticacaoProvedor>(() => google401.TraduzirAsync("Hello", "en", "pt"));
        Assert.Equal(1, handler401.Chamadas);
    }

    [Fact]
    public async Task MotorDeepL_SelecionaEndpointFreeETraduz()
    {
        Uri? ultimaUri = null;
        var handler = new StubHandler(req =>
        {
            ultimaUri = req.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"translations":[{"text":"Olá DeepL"}]}""", Encoding.UTF8, "application/json"),
            };
        });
        var deepl = new MotorTraducaoDeepL(apiKey: "dummy-key:fx", httpClient: new HttpClient(handler), delayFunc: _ => Task.CompletedTask);
        Assert.Equal("Olá DeepL", await deepl.TraduzirAsync("Hello", "en", "pt-br"));
        Assert.Equal("api-free.deepl.com", ultimaUri?.Host);
    }

    [Fact]
    public async Task MotorGemini_E_OpenAiCompat_RetornamTraducaoEIdCacheParticionado()
    {
        var hGemini = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"candidates":[{"content":{"parts":[{"text":"Olá Gemini\n"}]}}]}""", Encoding.UTF8, "application/json"),
        });
        var gemini = new MotorTraducaoGemini(apiKey: "fake", modelo: "gemini-2.5-flash", httpClient: new HttpClient(hGemini), delayFunc: _ => Task.CompletedTask);
        Assert.Equal("gemini:gemini-2.5-flash", gemini.IdentificadorCache);
        Assert.Equal("Olá Gemini", await gemini.TraduzirAsync("Hello", "en", "pt"));

        var hOpenAi = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"choices":[{"message":{"role":"assistant","content":"Olá LLM\n"}}]}""", Encoding.UTF8, "application/json"),
        });
        var openAi = new MotorTraducaoOpenAiCompat(modelo: "llama3", httpClient: new HttpClient(hOpenAi), delayFunc: _ => Task.CompletedTask);
        Assert.Equal("openai_compat:llama3", openAi.IdentificadorCache);
        Assert.Equal("Olá LLM", await openAi.TraduzirAsync("Hello", "en", "pt"));
    }

    [Fact]
    public async Task ServicoAniList_LimpaNomesEAutoAlimentaComMergeAlias()
    {
        Assert.Equal("Bleach Thousand Year Blood War", ServicoAniListGraphQl.LimparNomeAnime(@"C:\Animes\Bleach\[SubsPlease] Bleach - Thousand-Year Blood War - 30 (1080p).mkv"));
        Assert.Equal("TenKen", ServicoAniListGraphQl.LimparNomeAnime("D:/Downloads\\Animes/[Judas] TenKen - S02E07.mkv"));

        var chamada = 0;
        var handler = new StubHandler(_ =>
        {
            chamada++;
            var json = chamada == 1
                ? """{"data":{"Page":{"media":[{"id":42,"title":{"romaji":"Tensei Shitara Ken Deshita","english":"Reincarnated as a Sword"}}]}}}"""
                : """{"data":{"Media":{"characters":{"nodes":[{"name":{"first":"Fran","last":null,"full":"Fran"}}]}}}}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        });

        var tmpDir = Path.Combine(Path.GetTempPath(), $"tdl_anilist_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            var svc = new ServicoAniListGraphQl(new HttpClient(handler));
            var arq = await svc.AutoAlimentarAsync("[Judas] TenKen - S02E07.mkv", tmpDir, animeTitle: "Tensei Shitara Ken Deshita");
            Assert.NotNull(arq);
            var conteudo = File.ReadAllText(arq!);
            Assert.Contains("# Alias: TenKen", conteudo);
            Assert.Contains("Fran", conteudo);
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }
}
