using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Domain.Localization;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Themes;

namespace Tdl.Desktop.Views;

/// <summary>
/// Linha tabular densa (30px) representando um arquivo na fila de processamento.
/// </summary>
public sealed class LinhaArquivoFilaView : Border
{
    private readonly string _caminho;
    private readonly bool _ehMkv;
    private readonly Border _badgeExt;
    private readonly TextBlock _lblExt;
    private readonly TextBlock _lblNome;
    private readonly Button _btnIa;
    private readonly Border _badgeDestino;
    private readonly TextBlock _lblDestino;
    private readonly Button _btnRemover;

    public string Caminho => _caminho;

    public LinhaArquivoFilaView(
        string caminho,
        string destino,
        bool semLegenda,
        string? modeloIa,
        string modeloPadrao,
        bool interativo,
        Action<string> onRemove,
        Action<string> onInspectIa)
    {
        _caminho = caminho;
        var ext = Path.GetExtension(caminho).TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrEmpty(ext))
            ext = "ARQ";
        _ehMkv = ext == "MKV";

        Height = 30;
        Margin = new Thickness(0, 0, 0, 2);
        Padding = new Thickness(6, 0);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("50,*,Auto,78,28"),
            VerticalAlignment = VerticalAlignment.Center,
        };

        _lblExt = new TextBlock
        {
            Text = ext,
            FontSize = 9.5,
            FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _badgeExt = new Border
        {
            Width = 42,
            Height = 20,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = _lblExt,
        };
        Grid.SetColumn(_badgeExt, 0);
        grid.Children.Add(_badgeExt);

        _lblNome = new TextBlock
        {
            Text = Path.GetFileName(caminho),
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 6, 0),
        };
        Grid.SetColumn(_lblNome, 1);
        grid.Children.Add(_lblNome);

        var textoIa = !string.IsNullOrWhiteSpace(modeloIa)
            ? ServicoI18n.Formatar("btn_card_ia_pronta", modeloIa.ToUpperInvariant())
            : ServicoI18n.Formatar("btn_card_analisar_ia", modeloPadrao.ToUpperInvariant());
        _btnIa = FabricaControlesUi.CriarBotao(
            textoIa,
            !string.IsNullOrWhiteSpace(modeloIa) ? EstiloBotao.Verde : EstiloBotao.Secundario,
            altura: 22,
            aoClicar: () => onInspectIa(_caminho));
        _btnIa.FontSize = 9.5;
        _btnIa.Padding = new Thickness(8, 0);
        _btnIa.Margin = new Thickness(0, 0, 6, 0);
        _btnIa.IsVisible = semLegenda;
        _btnIa.IsEnabled = interativo;
        Grid.SetColumn(_btnIa, 2);
        grid.Children.Add(_btnIa);

        _lblDestino = new TextBlock
        {
            Text = $"-> {Idiomas.AbreviarDestino(destino, ServicoI18n.ObterIdioma())}",
            FontSize = 9.5,
            FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _badgeDestino = new Border
        {
            Height = 20,
            MinWidth = 60,
            Padding = new Thickness(6, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = _lblDestino,
        };
        Grid.SetColumn(_badgeDestino, 3);
        grid.Children.Add(_badgeDestino);

        _btnRemover = FabricaControlesUi.CriarBotao("×", EstiloBotao.Secundario, altura: 22, larguraMinima: 24, aoClicar: () => onRemove(_caminho));
        _btnRemover.Padding = new Thickness(0);
        _btnRemover.HorizontalAlignment = HorizontalAlignment.Right;
        _btnRemover.IsEnabled = interativo;
        Grid.SetColumn(_btnRemover, 4);
        grid.Children.Add(_btnRemover);

        Child = grid;
        AplicarTema(ThemeManager.PaletaAtual);
    }

    public void AtualizarDestino(string destino) =>
        _lblDestino.Text = $"-> {Idiomas.AbreviarDestino(destino, ServicoI18n.ObterIdioma())}";

    public void SetInterativo(bool interativo)
    {
        _btnRemover.IsEnabled = interativo;
        _btnIa.IsEnabled = interativo;
    }

    public void AplicarTema(PaletaTema p)
    {
        Background = ThemeManager.BrushDe(p.BgCard);
        BorderBrush = ThemeManager.BrushDe(p.BordaCard);
        BorderThickness = new Thickness(p.BordaLargura);
        CornerRadius = new CornerRadius(p.RaioCard);

        var fonte = new FontFamily(p.FonteUi);
        _lblNome.FontFamily = fonte;
        _lblNome.Foreground = ThemeManager.BrushDe(p.TextoPrincipal);

        _badgeExt.Background = ThemeManager.BrushDe(_ehMkv ? p.BadgeExtMkvBg : p.BadgeExtOutrosBg);
        _badgeExt.CornerRadius = new CornerRadius(p.RaioCard);
        _lblExt.Foreground = ThemeManager.BrushDe(_ehMkv ? p.BadgeExtMkvTxt : p.BadgeExtOutrosTxt);
        _lblExt.FontFamily = fonte;

        _badgeDestino.Background = ThemeManager.BrushDe(p.BadgeFluxoBg);
        _badgeDestino.CornerRadius = new CornerRadius(p.RaioCard);
        _lblDestino.Foreground = ThemeManager.BrushDe(p.BadgeFluxoTxt);
        _lblDestino.FontFamily = fonte;

        FabricaControlesUi.ReaplicarBotao(_btnRemover, EstiloBotao.Secundario, p);
        FabricaControlesUi.ReaplicarBotao(_btnIa, EstiloBotao.Secundario, p);
    }
}
