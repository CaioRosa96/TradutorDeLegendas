using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Themes;

namespace Tdl.Desktop.Views;

/// <summary>
/// Rodapé com barra de progresso contínua (4px), console retrátil (130px) e botões Iniciar/Cancelar.
/// </summary>
public sealed class FooterView : Border
{
    private readonly ProgressBar _barraProgresso;
    private readonly TextBlock _lblStatus;
    private readonly TextBlock _lblPorcentagem;
    private readonly Button _btnConsole;
    private readonly Button _btnIniciar;
    private readonly Button _btnCancelar;
    private readonly TextBox _txtConsole;
    private readonly Border _containerConsole;
    private bool _consoleVisivel;

    public FooterView(Action onStart, Action onCancel)
    {
        var root = new StackPanel { Spacing = 0 };

        _barraProgresso = new ProgressBar
        {
            Height = 4,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            CornerRadius = new CornerRadius(0),
        };
        root.Children.Add(_barraProgresso);

        _txtConsole = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10.5,
            Height = 130,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
        };
        _containerConsole = new Border
        {
            IsVisible = false,
            Padding = new Thickness(8, 4),
            Child = _txtConsole,
        };
        root.Children.Add(_containerConsole);

        var barraAcoes = new DockPanel
        {
            Margin = new Thickness(12, 8),
            LastChildFill = true,
        };

        var direita = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _btnConsole = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_console"), EstiloBotao.Secundario, 30, null, AlternarConsole);
        _btnCancelar = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_cancelar"), EstiloBotao.Perigo, 30, 100, onCancel);
        _btnCancelar.IsVisible = false;
        _btnIniciar = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_iniciar"), EstiloBotao.Verde, 30, 165, onStart);
        _btnIniciar.IsEnabled = false;

        direita.Children.Add(_btnConsole);
        direita.Children.Add(_btnCancelar);
        direita.Children.Add(_btnIniciar);
        DockPanel.SetDock(direita, Dock.Right);
        barraAcoes.Children.Add(direita);

        var esquerda = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        };
        _lblPorcentagem = FabricaControlesUi.CriarLabel("0%", 10.5, negrito: true, tokenCor: "texto_secundario");
        _lblStatus = FabricaControlesUi.CriarLabel(ServicoI18n.T("status_aguardando"), 11, tokenCor: "texto_secundario");
        _lblStatus.TextWrapping = TextWrapping.NoWrap;
        _lblStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        esquerda.Children.Add(_lblPorcentagem);
        esquerda.Children.Add(_lblStatus);
        barraAcoes.Children.Add(esquerda);

        root.Children.Add(barraAcoes);
        Child = root;
        AplicarTema(ThemeManager.PaletaAtual);
    }

    public void EscreverLog(string msg)
    {
        var atual = _txtConsole.Text ?? string.Empty;
        _txtConsole.Text = atual.Length == 0 ? msg : $"{atual}\n{msg}";
        _txtConsole.CaretIndex = _txtConsole.Text.Length;
    }

    public void SetStatus(string msg) => _lblStatus.Text = msg;

    public void SetProgresso(int atual, int total)
    {
        var safeTotal = Math.Max(1, total);
        var pct = Math.Clamp((int)Math.Round((double)atual / safeTotal * 100.0), 0, 100);
        _barraProgresso.Value = pct;
        _lblPorcentagem.Text = $"{pct}%";
    }

    public void ConfigurarModoPronto(bool possuiArquivos)
    {
        _btnIniciar.IsEnabled = possuiArquivos;
        _btnIniciar.IsVisible = true;
        _btnCancelar.IsVisible = false;
        _btnCancelar.IsEnabled = true;
    }

    public void ConfigurarModoExecucao()
    {
        _btnIniciar.IsVisible = false;
        _btnCancelar.IsVisible = true;
        _btnCancelar.IsEnabled = true;
        _barraProgresso.Value = 0;
        _lblPorcentagem.Text = "0%";
        _lblStatus.Text = ServicoI18n.T("status_iniciando");
    }

    public void ConfigurarModoCancelando()
    {
        _btnCancelar.IsEnabled = false;
        _lblStatus.Text = ServicoI18n.T("status_cancelando");
    }

    public void AplicarTema(PaletaTema p)
    {
        Background = ThemeManager.BrushDe(p.BgSidebar);
        BorderBrush = ThemeManager.BrushDe(p.BordaCard);
        BorderThickness = new Thickness(0, p.BordaLargura, 0, 0);

        _barraProgresso.Background = ThemeManager.BrushDe(p.ProgressbarBg);
        _barraProgresso.Foreground = ThemeManager.BrushDe(p.DestaqueAzul);

        _containerConsole.Background = ThemeManager.BrushDe(p.BgConsole);
        _containerConsole.BorderBrush = ThemeManager.BrushDe(p.BordaCard);
        _containerConsole.BorderThickness = new Thickness(0, 0, 0, p.BordaLargura);
        _txtConsole.Background = ThemeManager.BrushDe(p.BgConsole);
        _txtConsole.Foreground = ThemeManager.BrushDe(p.TextoPrincipal);

        var fonte = new FontFamily(p.FonteUi);
        _lblStatus.FontFamily = fonte;
        _lblStatus.Foreground = ThemeManager.BrushDe(p.TextoSecundario);
        _lblPorcentagem.FontFamily = fonte;
        _lblPorcentagem.Foreground = ThemeManager.BrushDe(p.TextoSecundario);

        FabricaControlesUi.ReaplicarBotao(_btnConsole, EstiloBotao.Secundario, p);
        FabricaControlesUi.ReaplicarBotao(_btnCancelar, EstiloBotao.Perigo, p);
        FabricaControlesUi.ReaplicarBotao(_btnIniciar, EstiloBotao.Verde, p);
    }

    public void RedefinirTextos()
    {
        _btnConsole.Content = ServicoI18n.T(_consoleVisivel ? "btn_ocultar_console" : "btn_console");
        _btnIniciar.Content = ServicoI18n.T("btn_iniciar");
        _btnCancelar.Content = ServicoI18n.T("btn_cancelar");
        _lblStatus.Text = ServicoI18n.T("status_aguardando");
    }

    private void AlternarConsole()
    {
        _consoleVisivel = !_consoleVisivel;
        _containerConsole.IsVisible = _consoleVisivel;
        _btnConsole.Content = ServicoI18n.T(_consoleVisivel ? "btn_ocultar_console" : "btn_console");
    }
}
