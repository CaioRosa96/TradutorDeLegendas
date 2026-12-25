using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Tdl.Application.Orchestration;
using Tdl.Domain.Contracts;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Ports;
using Tdl.Presentation.Controllers;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Presenters;
using Tdl.Presentation.Queue;
using Tdl.Presentation.Themes;
using Tdl.Presentation.Updates;

namespace Tdl.Application.Tests;

public sealed partial class PresentationZeroGuiTests : IDisposable
{
    private readonly string _tmpDir;

    public PresentationZeroGuiTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"tdl_pres_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
        ServicoI18n.Inicializar("pt-br");
    }

    public void Dispose()
    {
        ServicoI18n.Inicializar("pt-br");
        CatalogoTemas.Inicializar("escuro");
        if (Directory.Exists(_tmpDir))
            Directory.Delete(_tmpDir, recursive: true);
    }

    [GeneratedRegex(@"\{\d+(?::\.?\d+f)?\}")]
    private static partial Regex PlaceholderRegex();

    [Fact]
    public void Presentation_NaoReferenciaAvaloniaNemAdapters()
    {
        var refs = typeof(GerenciadorFila).Assembly.GetReferencedAssemblies()
            .Select(r => r.Name ?? string.Empty)
            .ToList();

        Assert.DoesNotContain(refs, r => r.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.StartsWith("Tdl.Adapters", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ServicoI18n_ParidadeChavesEPlaceholdersNos5Idiomas()
    {
        var basePtBr = ServicoI18n.CarregarCatalogoParaAuditoria("pt-br");
        Assert.Equal(173, basePtBr.Count);

        foreach (var codigo in ServicoI18n.OrdemIdiomas)
        {
            var catalogo = ServicoI18n.CarregarCatalogoParaAuditoria(codigo);
            Assert.Equal(basePtBr.Count, catalogo.Count);
            Assert.Empty(basePtBr.Keys.Except(catalogo.Keys, StringComparer.Ordinal));
            Assert.Empty(catalogo.Keys.Except(basePtBr.Keys, StringComparer.Ordinal));

            foreach (var (chave, valPt) in basePtBr)
            {
                var phPt = PlaceholderRegex().Matches(valPt).Select(m => m.Value).OrderBy(x => x).ToList();
                var phAlvo = PlaceholderRegex().Matches(catalogo[chave]).Select(m => m.Value).OrderBy(x => x).ToList();
                Assert.Equal(phPt, phAlvo);
            }
        }
    }

    [Fact]
    public void ServicoI18n_FormataEspecificadoresPythonFloat()
    {
        ServicoI18n.DefinirIdioma("pt-br");
        var msgModelo = ServicoI18n.Formatar("lbl_baixando_modelo", "SMALL", 45, 213.4, 474.9);
        Assert.Contains("SMALL", msgModelo);
        Assert.Contains("45%", msgModelo);
        Assert.Contains("213/475 MB", msgModelo);

        var msgCache = ServicoI18n.Formatar("lbl_traducoes_salvas", 120, 14.37);
        Assert.Contains("120", msgCache);
        Assert.Contains("14.4 KB", msgCache);

        var msgDiag = ServicoI18n.Formatar("diag_resumo_cabecalho", "ep01.mkv", "24:00", "Japonês", "Voz", 12.66);
        Assert.Contains("12.7 GB", msgDiag);

        Assert.Equal("fallback", ServicoI18n.T("chave_inexistente_xyz", "fallback"));
    }

    [Fact]
    public void CatalogoTemas_ETemaPresenter_Cobre4TemasIncluindoMsDos()
    {
        Assert.Equal(4, CatalogoTemas.Temas.Count);
        var msDos = CatalogoTemas.DefinirTema("ms_dos");
        Assert.Equal("#33ff33", msDos.TextoPrincipal);
        Assert.Equal("Consolas", msDos.FonteUi);
        Assert.Equal(0, msDos.RaioCard);
        Assert.Equal(2, msDos.BordaLargura);

        var itens = TemaPresenter.Listar("ms_dos", ["ms_dos", "claro", "extra", "escuro", "alto_contraste", "claro"]);
        Assert.Equal(["escuro", "claro", "alto_contraste", "ms_dos", "extra"], itens.Select(i => i.Chave));
        Assert.True(itens.Single(i => i.Chave == "ms_dos").Ativo);
        Assert.StartsWith("* ", itens.Single(i => i.Chave == "ms_dos").FormatarRotulo("MS-DOS"));
        Assert.Equal("Light", TemaPresenter.ResolverModoAparencia("claro", CatalogoTemas.Temas));
        Assert.Equal("Dark", TemaPresenter.ResolverModoAparencia("desconhecido", CatalogoTemas.Temas));
    }

    [Fact]
    public void GerenciadorFila_DeduplicaFiltraERemoveMetadados()
    {
        var fila = new GerenciadorFila();
        var adicionados = fila.AdicionarArquivos(["a.mkv", "b.srt", "c.pdf", "a.MKV", "d.ass"]);
        Assert.Equal(3, adicionados.Count);
        Assert.Equal(3, fila.Count);

        fila.DefinirArquivosSemLegenda(["a.mkv"]);
        fila.DefinirModeloWhisper("a.mkv", "medium");
        Assert.True(fila.EhSemLegenda("a.mkv"));
        Assert.Equal("medium", fila.ObterModeloWhisper("a.mkv"));
        Assert.Equal("a.mkv", fila.ResolverCaminhoPorNome("a.mkv"));

        Assert.True(fila.RemoverArquivo("a.mkv"));
        Assert.False(fila.EhSemLegenda("a.mkv"));
        Assert.Null(fila.ObterModeloWhisper("a.mkv"));

        fila.Limpar();
        Assert.False(fila.PossuiItens);
    }

    [Fact]
    public void DependenciasPresenter_FluxoEstadosEIdempotencia()
    {
        var presenter = new DependenciasPresenter();
        var ini = presenter.IniciarDownload();
        Assert.NotNull(ini);
        Assert.True(ini.ProgressoIndeterminado);
        Assert.Null(presenter.IniciarDownload());

        var prog = presenter.Progresso(5 * 1024 * 1024, 10 * 1024 * 1024);
        Assert.Equal(50, (int)prog.ArgsStatus[0]);
        Assert.Equal(0.5, prog.FracaoProgresso, 2);

        var erro = presenter.ConcluirDownload(false, string.Empty);
        Assert.Equal("lbl_dep_erro_download", erro.ChaveStatus);
        Assert.True(erro.BotoesHabilitados);

        var invalido = presenter.SelecionarPasta("C:\\nada", _ => (false, string.Empty));
        Assert.Equal("lbl_dep_pasta_invalida", invalido?.ChaveStatus);

        var ok = presenter.SelecionarPasta("C:\\mkv", p => (true, p));
        Assert.Equal("lbl_dep_sucesso", ok?.ChaveStatus);

        Assert.True(presenter.Finalizar());
        Assert.False(presenter.Finalizar());
    }

    [Fact]
    public void GrimorioPresenter_IndexaFiltraEIgnoraLeiaMe()
    {
        var globalPath = Path.Combine(_tmpDir, "glossario.txt");
        var pasta = Path.Combine(_tmpDir, "glossarios");
        Directory.CreateDirectory(pasta);
        File.WriteAllText(globalPath, "# comentario\nTermoGlobal\n");
        File.WriteAllText(Path.Combine(pasta, "LEIA_ME.txt"), "ignorar\n");
        File.WriteAllText(Path.Combine(pasta, "Bleach.txt"), "# Alias: b\nIchigo\nBankai\n");
        File.WriteAllText(Path.Combine(pasta, "Naruto.txt"), "Konoha\n");

        var idx = GrimorioPresenter.Carregar(globalPath, pasta, "Global");
        Assert.Equal(3, idx.Count);
        Assert.DoesNotContain("LEIA_ME", idx.Keys);
        Assert.Equal("Global", GrimorioPresenter.Primeiro(idx));
        Assert.Equal(["Bleach"], GrimorioPresenter.Filtrar(idx.Keys, "lea"));
        Assert.Equal("Bleach [2]", GrimorioPresenter.RotuloBotao("Bleach", idx["Bleach"]));
        Assert.Equal("Ichigo\nBankai", GrimorioPresenter.TextoTermos(GrimorioPresenter.TermosDe(idx, "Bleach")));
    }

    [Fact]
    public void WhisperGpuPresenter_AvaliaTodosOsCaminhos()
    {
        var gpuOk = new InfoGpu(true, "NVIDIA", "GTX 960", 2048, 1200, SuportaVulkan: true, SuportaCuda: true);
        var semGpu = new InfoGpu(false, string.Empty, string.Empty, 0, 0);

        Assert.Equal("lbl_gpu_status_cpu_forcado", WhisperGpuPresenter.Avaliar("small", "cpu", gpuOk, true).ChaveStatus);
        Assert.Equal("lbl_gpu_status_ausente", WhisperGpuPresenter.Avaliar("small", "auto", semGpu, false).ChaveStatus);
        Assert.Equal("lbl_gpu_status_vram_insuf", WhisperGpuPresenter.Avaliar("large-v3", "auto", gpuOk, true).ChaveStatus);
        Assert.True(WhisperGpuPresenter.Avaliar("small", "auto", gpuOk, true).ProntoParaGpu);
        Assert.True(WhisperGpuPresenter.Avaliar("small", "auto", gpuOk, false).ExibirBotaoRuntime);

        var (chave, _) = WhisperGpuPresenter.ResolverErroDownload(new ExcecaoRuntimeGpuNaoPublicado("nao pub"));
        Assert.Equal("lbl_runtime_gpu_nao_publicado", chave);
        var truncado = WhisperGpuPresenter.TruncarMensagem("um dois tres quatro cinco seis sete", 18);
        Assert.EndsWith("...", truncado);
        Assert.True(truncado.Length <= 18);
    }

    [Fact]
    public async Task AplicadorAtualizacao_ValidaUrlSha256ZipSlipERollback()
    {
        Assert.Throws<ErroAtualizacaoException>(() => AplicadorAtualizacaoDiretorio.ValidarUrlGithubHttps("http://github.com/a.zip"));
        Assert.Throws<ErroAtualizacaoException>(() => AplicadorAtualizacaoDiretorio.ValidarUrlGithubHttps("https://evil.example/a.zip"));
        AplicadorAtualizacaoDiretorio.ValidarUrlGithubHttps("https://objects.githubusercontent.com/pkg.zip");

        var shaValido = new string('a', 64);
        var mapa = AplicadorAtualizacaoDiretorio.ParsearSha256Sums($"# comment\n{shaValido}  TradutorLegendas-v3.0.0-win64.zip\n");
        Assert.Equal(shaValido, mapa["tradutorlegendas-v3.0.0-win64.zip"]);

        // ZipSlip deve ser bloqueado
        var zipMalicioso = Path.Combine(_tmpDir, "mal.zip");
        using (var zf = ZipFile.Open(zipMalicioso, ZipArchiveMode.Create))
        {
            var e = zf.CreateEntry("../evil.exe");
            using var s = e.Open();
            s.Write(Encoding.UTF8.GetBytes("bad"));
        }
        Assert.Throws<ErroAtualizacaoException>(() =>
            AplicadorAtualizacaoDiretorio.ExtrairZipSeguro(zipMalicioso, Path.Combine(_tmpDir, "dest_mal")));

        // Rollback e preservação de dados do usuário
        var appDir = Path.Combine(_tmpDir, "app");
        Directory.CreateDirectory(Path.Combine(appDir, "_internal"));
        File.WriteAllText(Path.Combine(appDir, "TradutorLegendas.exe"), "V2");
        File.WriteAllText(Path.Combine(appDir, "_internal", "python311.dll"), "PY");
        File.WriteAllText(Path.Combine(appDir, ".env"), "SEGREDO=123");
        File.WriteAllText(Path.Combine(appDir, "preferencias.json"), "{\"tema\":\"ms_dos\"}");
        File.WriteAllText(Path.Combine(appDir, "cache_traducoes.db"), "SQLITE");
        Directory.CreateDirectory(Path.Combine(appDir, "glossarios"));
        File.WriteAllText(Path.Combine(appDir, "glossarios", "Custom.txt"), "MeuTermo");
        Directory.CreateDirectory(Path.Combine(appDir, "bin"));
        File.WriteAllText(Path.Combine(appDir, "bin", "whisper-tiny.llamafile"), "MODELO");

        var zipNovo = Path.Combine(_tmpDir, "TradutorLegendas-v3.0.0-win64.zip");
        using (var zf = ZipFile.Open(zipNovo, ZipArchiveMode.Create))
        {
            void Add(string name, string content)
            {
                var entry = zf.CreateEntry(name);
                using var stream = entry.Open();
                stream.Write(Encoding.UTF8.GetBytes(content));
            }
            Add("TradutorLegendas/TradutorLegendas.exe", "V3");
            Add("TradutorLegendas/TradutorLegendas.Cli.exe", "CLI3");
            Add("TradutorLegendas/locales/pt-br.json", "{}");
            Add("TradutorLegendas/glossarios/Custom.txt", "NAO_SOBRESCREVER");
            Add("TradutorLegendas/glossarios/Novo.txt", "NovoAnime");
        }

        var zipBytes = await File.ReadAllBytesAsync(zipNovo);
        var shaZip = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

        using var http = new HttpClient(new StubHandler(req =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) };
            resp.Content.Headers.ContentLength = zipBytes.Length;
            return resp;
        }));
        var aplicador = new AplicadorAtualizacaoDiretorio(http);
        var planoRollback = await aplicador.PrepararAtualizacaoAsync(
            "https://github.com/CaioRosa96/TradutorDeLegendas/releases/download/v3.0.0/TradutorLegendas-v3.0.0-win64.zip",
            shaZip, "v3.0.0", appDir);

        Assert.Throws<ErroAtualizacaoException>(() => AplicadorAtualizacaoDiretorio.AplicarEmDiretorio(
            planoRollback,
            (src, dst) =>
            {
                if (dst.EndsWith("TradutorLegendas.Cli.exe", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Falha simulada");
                File.Copy(src, dst, overwrite: true);
            }));
        Assert.Equal("V2", File.ReadAllText(Path.Combine(appDir, "TradutorLegendas.exe")));
        Assert.True(Directory.Exists(Path.Combine(appDir, "_internal")));

        var planoOk = await aplicador.PrepararAtualizacaoAsync(
            "https://github.com/CaioRosa96/TradutorDeLegendas/releases/download/v3.0.0/TradutorLegendas-v3.0.0-win64.zip",
            shaZip, "v3.0.0", appDir);
        var scriptCmd = AplicadorAtualizacaoDiretorio.GerarScriptSubstituicao(planoOk, 99999);
        Assert.Contains("TARGET_PID=99999", File.ReadAllText(scriptCmd));
        Assert.Contains(":rollback", File.ReadAllText(scriptCmd));

        AplicadorAtualizacaoDiretorio.AplicarEmDiretorio(planoOk);
        Assert.Equal("V3", File.ReadAllText(Path.Combine(appDir, "TradutorLegendas.exe")));
        Assert.Equal("CLI3", File.ReadAllText(Path.Combine(appDir, "TradutorLegendas.Cli.exe")));
        Assert.False(Directory.Exists(Path.Combine(appDir, "_internal")));
        Assert.Equal("SEGREDO=123", File.ReadAllText(Path.Combine(appDir, ".env")));
        Assert.Equal("{\"tema\":\"ms_dos\"}", File.ReadAllText(Path.Combine(appDir, "preferencias.json")));
        Assert.Equal("SQLITE", File.ReadAllText(Path.Combine(appDir, "cache_traducoes.db")));
        Assert.Equal("MeuTermo", File.ReadAllText(Path.Combine(appDir, "glossarios", "Custom.txt")));
        Assert.Equal("NovoAnime", File.ReadAllText(Path.Combine(appDir, "glossarios", "Novo.txt")));
        Assert.Equal("MODELO", File.ReadAllText(Path.Combine(appDir, "bin", "whisper-tiny.llamafile")));
    }

    [Fact]
    public void ScriptSubstituicao_FazBackupERollbackDeSqliteDllELicenses()
    {
        // Regressão: script .cmd de auto-update precisa proteger e_sqlite3.dll e LICENSES com .bak e rollback.
        var appDir = Path.Combine(_tmpDir, "app_cmd");
        var staging = Path.Combine(_tmpDir, "stg_cmd");
        var extraido = Path.Combine(staging, "extraido");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(extraido);

        var plano = new PlanoAtualizacaoDiretorio(
            "v3.0.1", appDir, staging, extraido, Path.Combine(staging, "u.zip"), new string('a', 64));
        var scriptPath = AplicadorAtualizacaoDiretorio.GerarScriptSubstituicao(plano, 12345);
        var conteudo = File.ReadAllText(scriptPath);

        Assert.Contains("e_sqlite3.dll.bak", conteudo);
        Assert.Contains("LICENSES.bak", conteudo);
    }

    [Fact]
    public async Task ExecutarOuAbrirNavegador_AplicaAutoUpdateSemAbrirNavegadorQuandoDisponivel()
    {
        // Regressão: confirmar atualização com PodeAutoAtualizar=true deve aplicar in-place e NÃO abrir o navegador.
        var appDir = Path.Combine(_tmpDir, "app_auto");
        Directory.CreateDirectory(appDir);
        File.WriteAllText(Path.Combine(appDir, "TradutorLegendas.exe"), "V300");

        var zipPath = Path.Combine(_tmpDir, "pkg_v301.zip");
        using (var zf = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var e = zf.CreateEntry("TradutorLegendas/TradutorLegendas.exe");
            using var s = e.Open();
            s.Write(Encoding.UTF8.GetBytes("V301"));
        }
        var zipBytes = await File.ReadAllBytesAsync(zipPath);
        var sha = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

        using var http = new HttpClient(new StubHandler(_ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) };
            r.Content.Headers.ContentLength = zipBytes.Length;
            return r;
        }));
        var aplicador = new AplicadorAtualizacaoDiretorio(http);
        var release = new ResultadoAtualizacao(
            Sucesso: true, AtualizacaoDisponivel: true,
            VersaoAtual: "v3.0.0", VersaoRemota: "v3.0.1",
            UrlDownload: "https://github.com/CaioRosa96/TradutorDeLegendas/releases/tag/v3.0.1",
            NomeAsset: "TradutorLegendas-v3.0.1-win64.zip",
            UrlAsset: "https://github.com/CaioRosa96/TradutorDeLegendas/releases/download/v3.0.1/TradutorLegendas-v3.0.1-win64.zip",
            Sha256Esperado: sha,
            PodeAutoAtualizar: true);

        string? urlAberta = null;
        var prontoReiniciar = false;
        var aplicou = await VerificadorAtualizacao.ExecutarOuAbrirNavegadorAsync(
            release,
            appDir,
            abrirNavegador: url => urlAberta = url,
            aoProntoParaReiniciar: () => prontoReiniciar = true,
            aplicador: aplicador,
            usarScriptExterno: false);

        Assert.True(aplicou);
        Assert.True(prontoReiniciar);
        Assert.Null(urlAberta);
        Assert.Equal("V301", File.ReadAllText(Path.Combine(appDir, "TradutorLegendas.exe")));
    }

    [Fact]
    public async Task ExecutarOuAbrirNavegador_FazFallbackParaNavegadorERegistraErroQuandoFalha()
    {
        var appDir = Path.Combine(_tmpDir, "app_fail");
        Directory.CreateDirectory(appDir);
        File.WriteAllText(Path.Combine(appDir, "TradutorLegendas.exe"), "V300");

        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var aplicador = new AplicadorAtualizacaoDiretorio(http);
        var release = new ResultadoAtualizacao(
            Sucesso: true, AtualizacaoDisponivel: true,
            VersaoAtual: "v3.0.0", VersaoRemota: "v3.0.1",
            UrlDownload: "https://github.com/CaioRosa96/TradutorDeLegendas/releases/tag/v3.0.1",
            NomeAsset: "TradutorLegendas-v3.0.1-win64.zip",
            UrlAsset: "https://github.com/CaioRosa96/TradutorDeLegendas/releases/download/v3.0.1/TradutorLegendas-v3.0.1-win64.zip",
            Sha256Esperado: new string('b', 64),
            PodeAutoAtualizar: true);

        string? urlAberta = null;
        Exception? erroCapturado = null;
        var aplicou = await VerificadorAtualizacao.ExecutarOuAbrirNavegadorAsync(
            release,
            appDir,
            abrirNavegador: url => urlAberta = url,
            aoProntoParaReiniciar: () => Assert.Fail("Nao deveria reiniciar em falha"),
            aplicador: aplicador,
            usarScriptExterno: false,
            aoFalhar: ex => erroCapturado = ex);

        Assert.False(aplicou);
        Assert.NotNull(erroCapturado);
        Assert.Equal(release.UrlDownload, urlAberta);
    }

    [Fact]
    public async Task ControladorApp_VerificacaoSegundoPlano_PropagaDiretorioAppParaPodeAutoAtualizar()
    {
        // Regressão: ControladorApp precisa passar diretorioApp ao VerificadorAtualizacao para detectar instalação real.
        var appDir = Path.Combine(_tmpDir, "app_ctrl");
        Directory.CreateDirectory(appDir);
        File.WriteAllText(Path.Combine(appDir, "TradutorLegendas.exe"), "V300");

        var sha = new string('c', 64);
        var jsonRelease = $$"""
        {
          "tag_name": "v9.9.9",
          "html_url": "https://github.com/CaioRosa96/TradutorDeLegendas/releases/tag/v9.9.9",
          "assets": [
            {
              "name": "TradutorLegendas-v9.9.9-win64.zip",
              "browser_download_url": "https://github.com/CaioRosa96/TradutorDeLegendas/releases/download/v9.9.9/TradutorLegendas-v9.9.9-win64.zip",
              "digest": "sha256:{{sha}}"
            }
          ]
        }
        """;

        using var http = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(jsonRelease, Encoding.UTF8, "application/json") }));
        var verificador = new VerificadorAtualizacao(http);

        var tcs = new TaskCompletionSource<ResultadoAtualizacao>(TaskCreationOptions.RunContinuationsAsynchronously);
        var view = new FakeVisaoPrincipal(r => tcs.TrySetResult(r));
        var orq = new OrquestradorTraducoes(
            (_, _) => new FakeTradutor(),
            new FakeCacheTraducao(),
            new FakeLeitorLegendas(new Tdl.Domain.Subtitles.DocumentoLegenda()),
            _ => new Tdl.Domain.Glossary.EscudoGlossario([]),
            new FakeManipuladorMidia());

        _ = new ControladorApp(
            view,
            orq,
            new FakeManipuladorMidia(),
            verificador,
            verificarAtualizacoesAoIniciar: true,
            diretorioApp: appDir);

        var resultado = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(resultado.AtualizacaoDisponivel);
        Assert.True(resultado.PodeAutoAtualizar);
        Assert.Equal("v9.9.9", resultado.VersaoRemota);
    }

    private sealed class FakeVisaoPrincipal(Action<ResultadoAtualizacao> aoPerguntar) : IVisaoPrincipalPort
    {
        public void PrepararParaProcessamento() { }
        public void AtualizarOpcoesIdioma(IReadOnlyList<string> idiomasDetectados) { }
        public void AtualizarCandidatosWhisper(IReadOnlySet<string> semLegenda) { }
        public void PerguntarAtualizacao(ResultadoAtualizacao resultado) => aoPerguntar(resultado);
        public void FecharJanela() { }
        public void Log(string mensagem) { }
        public void Progresso(int atual, int total) { }
        public bool ConfirmarSobrescrita(string nomesArquivos) => true;
        public string EscolherFormatoSaida(string nomeArquivo, string extensao) => "converter_mkv";
        public bool SolicitarDependencias() => true;
        public bool AutorizarWhisper(string nomeArquivo) => false;
        public void AoConcluir() { }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
