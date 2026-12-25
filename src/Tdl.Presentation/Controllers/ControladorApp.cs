using Tdl.Application.Orchestration;
using Tdl.Application.Strategies;
using Tdl.Domain.Contracts;
using Tdl.Domain.Ports;
using Tdl.Presentation.Updates;

namespace Tdl.Presentation.Controllers;

/// <summary>
/// Contrato da View principal consumido pelo ControladorApp (sem dependência de toolkit gráfico).
/// </summary>
public interface IVisaoPrincipalPort : IInteracaoUsuarioPort
{
    void PrepararParaProcessamento();

    void AtualizarOpcoesIdioma(IReadOnlyList<string> idiomasDetectados);

    void AtualizarCandidatosWhisper(IReadOnlySet<string> semLegenda);

    void PerguntarAtualizacao(ResultadoAtualizacao resultado);

    void FecharJanela();
}

/// <summary>
/// Mediador entre a View principal, o OrquestradorTraducoes, inspeção assíncrona de mídia e atualizador.
/// </summary>
public sealed class ControladorApp
{
    private readonly IVisaoPrincipalPort _view;
    private readonly OrquestradorTraducoes _model;
    private readonly IManipuladorMidiaPort _midia;
    private readonly VerificadorAtualizacao _verificadorAtualizacao;
    private readonly string? _diretorioApp;

    public bool IsRunning => _model.IsRunning;

    public string? ArquivoAtual => _model.ArquivoEmProcessamento;

    public ControladorApp(
        IVisaoPrincipalPort view,
        OrquestradorTraducoes model,
        IManipuladorMidiaPort midia,
        VerificadorAtualizacao? verificadorAtualizacao = null,
        bool verificarAtualizacoesAoIniciar = false,
        string? diretorioApp = null)
    {
        _view = view;
        _model = model;
        _midia = midia;
        _verificadorAtualizacao = verificadorAtualizacao ?? new VerificadorAtualizacao();
        _diretorioApp = diretorioApp;

        _model.DefinirPortaInteracao(_view);

        if (verificarAtualizacoesAoIniciar)
            IniciarVerificacaoAtualizacaoSegundoPlano();
    }

    public void IniciarVerificacaoAtualizacaoSegundoPlano()
    {
        _ = Task.Run(async () =>
        {
            var resultado = await _verificadorAtualizacao.VerificarAsync(diretorioApp: _diretorioApp).ConfigureAwait(false);
            if (resultado.Sucesso && resultado.AtualizacaoDisponivel)
                _view.PerguntarAtualizacao(resultado);
        });
    }

    public void IniciarTraducao(
        IReadOnlyList<string> arquivos,
        string idiomaOrigem,
        string idiomaDestino,
        bool manterLegenda,
        ConfiguracaoPipeline? config = null,
        string politicaFormatoPreferencia = "perguntar")
    {
        if (IsRunning || arquivos.Count == 0)
            return;

        _view.PrepararParaProcessamento();
        _model.Iniciar(arquivos, idiomaOrigem, idiomaDestino, manterLegenda, config, politicaFormatoPreferencia);
    }

    public void CancelarTraducao() => _model.Parar();

    public bool RemoverArquivoFila(string caminho) => _model.RemoverArquivoFila(caminho);

    public Task AoSelecionarArquivosAsync(IReadOnlyList<string> arquivos)
    {
        var snapshot = arquivos.ToList();
        return Task.Run(() =>
        {
            var videos = snapshot.Where(FabricaProcessadores.EhVideo).ToList();
            if (videos.Count == 0)
            {
                _view.AtualizarCandidatosWhisper(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                return;
            }

            try
            {
                var idiomas = _midia.ListarIdiomasLegendas(videos);
                if (idiomas.Count > 0)
                    _view.AtualizarOpcoesIdioma(idiomas);

                var semLegenda = _midia.IdentificarVideosSemLegenda(videos);
                _view.AtualizarCandidatosWhisper(semLegenda);
            }
            catch (Exception)
            {
                _view.AtualizarCandidatosWhisper(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            }
        });
    }

    public void AoFechar()
    {
        _model.Parar();
        _view.FecharJanela();
    }
}
