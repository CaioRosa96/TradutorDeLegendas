using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Presentation.Localization;

namespace Tdl.Desktop.Modals;

/// <summary>
/// Modal interativo exibido quando um vídeo não possui legenda embutida (ou inspeção manual de IA).
/// </summary>
public sealed class ModalConfirmacaoWhisperWindow : Window
{
    private readonly DependenciasDesktopContext _ctx;
    private readonly Action<bool> _aoDecidir;
    private readonly PainelSeletorWhisper _painelWhisper;
    private readonly Button _btnConfirmar;
    private bool _decidido;

    public ModalConfirmacaoWhisperWindow(
        DependenciasDesktopContext ctx,
        string nomeArquivo,
        Action<bool> aoDecidir,
        string? caminhoArquivo = null)
    {
        _ctx = ctx;
        _aoDecidir = aoDecidir;
        var p = ThemeManager.PaletaAtual;

        Title = ServicoI18n.T("msg_whisper_perm_titulo");
        Width = 620;
        Height = 460;
        MinWidth = 560;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ThemeManager.BrushDe(p.BgJanela);

        var root = new DockPanel { Margin = new Thickness(16), LastChildFill = true };

        var rodape = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        var btnRecusar = FabricaControlesUi.CriarBotao(
            ServicoI18n.T("btn_recusar_whisper"),
            EstiloBotao.Secundario,
            altura: 34,
            larguraMinima: 170,
            aoClicar: Recusar);
        DockPanel.SetDock(btnRecusar, Dock.Left);
        rodape.Children.Add(btnRecusar);

        _btnConfirmar = FabricaControlesUi.CriarBotao(
            ServicoI18n.T("btn_autorizar_whisper"),
            EstiloBotao.Verde,
            altura: 34,
            larguraMinima: 220,
            aoClicar: Confirmar);
        DockPanel.SetDock(_btnConfirmar, Dock.Right);
        rodape.Children.Add(_btnConfirmar);
        DockPanel.SetDock(rodape, Dock.Bottom);
        root.Children.Add(rodape);

        var corpo = new StackPanel { Spacing = 10 };
        corpo.Children.Add(FabricaControlesUi.CriarLabel(
            ServicoI18n.Formatar("msg_whisper_perm_corpo", nomeArquivo),
            12));

        _painelWhisper = new PainelSeletorWhisper(_ctx, AtualizarBotaoConfirmar, caminhoArquivo);
        corpo.Children.Add(_painelWhisper);
        root.Children.Add(new ScrollViewer { Content = corpo });

        Content = root;
        AtualizarBotaoConfirmar();

        Closed += (_, _) =>
        {
            _painelWhisper.CancelarDownload();
            Finalizar(false);
        };
    }

    private void AtualizarBotaoConfirmar()
    {
        if (_painelWhisper.EstaInstalado)
        {
            _btnConfirmar.Content = ServicoI18n.T("btn_autorizar_whisper");
            FabricaControlesUi.ReaplicarBotao(_btnConfirmar, EstiloBotao.Verde);
        }
        else
        {
            _btnConfirmar.Content = ServicoI18n.T("btn_baixar_e_transcrever");
            FabricaControlesUi.ReaplicarBotao(_btnConfirmar, EstiloBotao.Primario);
        }
    }

    private void Confirmar()
    {
        if (_painelWhisper.EstaInstalado)
        {
            var modelo = _painelWhisper.ModeloSelecionado;
            _ctx.PreferenciasRepo.Atualizar(p => p.ModeloWhisper = modelo);
            Finalizar(true);
            return;
        }

        _btnConfirmar.IsEnabled = false;
        _painelWhisper.IniciarDownload(sucesso =>
        {
            if (sucesso)
                Finalizar(true);
            else
                _btnConfirmar.IsEnabled = true;
        });
    }

    private void Recusar()
    {
        _painelWhisper.CancelarDownload();
        Finalizar(false);
    }

    private void Finalizar(bool autorizado)
    {
        if (_decidido)
            return;
        _decidido = true;
        _aoDecidir(autorizado);
        Close();
    }
}
