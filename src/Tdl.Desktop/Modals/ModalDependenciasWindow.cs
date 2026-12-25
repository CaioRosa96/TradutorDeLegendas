using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Tdl.Adapters.Media.Dependencies;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Desktop.Threading;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Presenters;

namespace Tdl.Desktop.Modals;

/// <summary>
/// Modal de instalação assistida via winget ou seleção manual da pasta do MKVToolNix (GPLv2).
/// </summary>
public sealed class ModalDependenciasWindow : Window
{
    private readonly DependenciasDesktopContext _ctx;
    private readonly Action<bool>? _aoDecidir;
    private readonly DependenciasPresenter _presenter = new();
    private readonly ProgressBar _barraProgresso;
    private readonly TextBlock _lblStatus;
    private readonly Button _btnBaixar;
    private readonly Button _btnOutraPasta;

    public ModalDependenciasWindow(DependenciasDesktopContext ctx, Action<bool>? aoDecidir = null)
    {
        _ctx = ctx;
        _aoDecidir = aoDecidir;
        var p = ThemeManager.PaletaAtual;

        Title = ServicoI18n.T("modal_dep_titulo");
        Width = 580;
        Height = 390;
        MinWidth = 540;
        MinHeight = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ThemeManager.BrushDe(p.BgJanela);

        var root = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
        root.Children.Add(FabricaControlesUi.CriarLabel(ServicoI18n.T("modal_dep_subtitulo"), 12, negrito: true, tokenCor: "destaque_azul"));
        root.Children.Add(FabricaControlesUi.CriarCard(
            FabricaControlesUi.CriarLabel(ServicoI18n.T("modal_dep_corpo"), 11),
            padding: new Thickness(14, 12)));

        _barraProgresso = new ProgressBar
        {
            Height = 4,
            Minimum = 0,
            Maximum = 1,
            Value = 0,
            IsVisible = false,
            Background = ThemeManager.BrushDe(p.ProgressbarBg),
            Foreground = ThemeManager.BrushDe(p.DestaqueAzul),
        };
        root.Children.Add(_barraProgresso);

        _lblStatus = FabricaControlesUi.CriarLabel(string.Empty, 11, negrito: true, tokenCor: "texto_secundario");
        root.Children.Add(_lblStatus);

        _btnBaixar = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_dep_baixar"), EstiloBotao.Verde, 36, aoClicar: IniciarDownloadAutomatico);
        _btnBaixar.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        root.Children.Add(_btnBaixar);

        _btnOutraPasta = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_dep_outra_pasta"), EstiloBotao.Primario, 34, aoClicar: () => _ = SelecionarOutraPastaAsync());
        _btnOutraPasta.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        root.Children.Add(_btnOutraPasta);

        var btnCancelar = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_dep_cancelar"), EstiloBotao.Secundario, 30, aoClicar: Cancelar);
        btnCancelar.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        root.Children.Add(btnCancelar);

        Content = root;
        Closed += (_, _) =>
        {
            _presenter.Cancelar();
            if (_presenter.Finalizar())
                _aoDecidir?.Invoke(false);
        };
    }

    private void AplicarEstado(EstadoUiDependencias estado)
    {
        _lblStatus.Text = ServicoI18n.Formatar(estado.ChaveStatus, estado.ArgsStatus);
        _lblStatus.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.ObterCorPorToken(estado.TokenCor));
        _btnBaixar.IsEnabled = estado.BotoesHabilitados;
        _btnOutraPasta.IsEnabled = estado.BotoesHabilitados;
        _barraProgresso.IsVisible = estado.ExibirProgresso;
        _barraProgresso.IsIndeterminate = estado.ProgressoIndeterminado;
        if (!estado.ProgressoIndeterminado)
            _barraProgresso.Value = estado.FracaoProgresso;
    }

    private async Task SelecionarOutraPastaAsync()
    {
        if (_presenter.Baixando)
            return;

        var pastas = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = ServicoI18n.T("btn_dep_outra_pasta"),
            AllowMultiple = false,
        });
        var pasta = pastas.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(pasta))
            return;

        var estado = _presenter.SelecionarPasta(pasta, _ctx.InstaladorDependencias.DefinirPastaExistente);
        if (estado is null)
            return;

        AplicarEstado(estado);
        if (estado.ChaveStatus == "lbl_dep_sucesso")
            Finalizar(true);
    }

    private void IniciarDownloadAutomatico()
    {
        var estadoInicial = _presenter.IniciarDownload();
        if (estadoInicial is null)
            return;

        AplicarEstado(estadoInicial);
        _ = Task.Run(async () =>
        {
            try
            {
                var caminho = await _ctx.InstaladorDependencias.InstalarAsync().ConfigureAwait(false);
                SincronizadorDialogoUi.Despachar(() => ConcluirDownload(true, caminho));
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                SincronizadorDialogoUi.Despachar(() => ConcluirDownload(false, string.Empty));
            }
        });
    }

    private void ConcluirDownload(bool sucesso, string caminho)
    {
        var estado = _presenter.ConcluirDownload(sucesso, caminho);
        AplicarEstado(estado);
        if (sucesso)
            Finalizar(true);
        else
            DependenciasDesktopContext.AbrirUrlNoNavegador(InstaladorDependenciasWinget.UrlPaginaOficialMkvToolNix);
    }

    private void Cancelar()
    {
        _presenter.Cancelar();
        Finalizar(false);
    }

    private void Finalizar(bool resolvido)
    {
        if (!_presenter.Finalizar())
            return;
        _aoDecidir?.Invoke(resolvido);
        Close();
    }
}
