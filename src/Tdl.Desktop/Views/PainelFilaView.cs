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
/// Grade tabular da fila de processamento com estado vazio orientativo para Drag &amp; Drop.
/// </summary>
public sealed class PainelFilaView : Border
{
    private readonly Action<string> _onRemoveItem;
    private readonly Action<string> _onInspectIa;
    private readonly TextBlock _lblTitulo;
    private readonly Button _btnLimpar;
    private readonly Button _btnAdd;
    private readonly Border _cabecalhoColunas;
    private readonly TextBlock _colFmt;
    private readonly TextBlock _colArquivo;
    private readonly TextBlock _colDestino;
    private readonly StackPanel _painelItens;
    private readonly Border _estadoVazio;
    private readonly TextBlock _lblDropTexto;
    private readonly TextBlock _lblDropSub;

    private readonly List<LinhaArquivoFilaView> _linhas = [];
    private IReadOnlyList<string> _arquivosAtuais = [];
    private IReadOnlySet<string> _semLegenda = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, string> _modelosIa = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private string _destinoAtual = "pt";
    private string _modeloPadrao = "small";
    private bool _interativo = true;

    public PainelFilaView(
        Action onAdd,
        Action onClear,
        Action<string> onRemoveItem,
        Action<string> onInspectIa)
    {
        _onRemoveItem = onRemoveItem;
        _onInspectIa = onInspectIa;
        Padding = new Thickness(10);

        var root = new DockPanel { LastChildFill = true };

        var topo = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = false };
        _lblTitulo = FabricaControlesUi.CriarLabel(FormatarTituloFila(0), 12, negrito: true);
        DockPanel.SetDock(_lblTitulo, Dock.Left);
        topo.Children.Add(_lblTitulo);

        var botoes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        _btnLimpar = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_limpar"), EstiloBotao.Secundario, 26, null, onClear);
        _btnAdd = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_add"), EstiloBotao.Primario, 26, null, onAdd);
        botoes.Children.Add(_btnLimpar);
        botoes.Children.Add(_btnAdd);
        DockPanel.SetDock(botoes, Dock.Right);
        topo.Children.Add(botoes);

        DockPanel.SetDock(topo, Dock.Top);
        root.Children.Add(topo);

        var colsGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("50,*,78,28") };
        _colFmt = FabricaControlesUi.CriarLabel(ServicoI18n.T("fila_col_fmt"), 9.5, negrito: true, tokenCor: "texto_escuro");
        _colArquivo = FabricaControlesUi.CriarLabel(ServicoI18n.T("fila_col_arquivo"), 9.5, negrito: true, tokenCor: "texto_escuro");
        _colDestino = FabricaControlesUi.CriarLabel(ServicoI18n.T("fila_col_destino"), 9.5, negrito: true, tokenCor: "texto_escuro");
        _colDestino.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(_colFmt, 0);
        Grid.SetColumn(_colArquivo, 1);
        Grid.SetColumn(_colDestino, 2);
        colsGrid.Children.Add(_colFmt);
        colsGrid.Children.Add(_colArquivo);
        colsGrid.Children.Add(_colDestino);
        _cabecalhoColunas = new Border { Padding = new Thickness(6, 4), Margin = new Thickness(0, 0, 0, 4), Child = colsGrid };
        DockPanel.SetDock(_cabecalhoColunas, Dock.Top);
        root.Children.Add(_cabecalhoColunas);

        _painelItens = new StackPanel { Spacing = 0 };
        var scroll = new ScrollViewer { Content = _painelItens };

        var vazioStack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 6,
        };
        _lblDropTexto = FabricaControlesUi.CriarLabel(ServicoI18n.T("drop_texto"), 12, negrito: true, tokenCor: "texto_secundario");
        _lblDropTexto.HorizontalAlignment = HorizontalAlignment.Center;
        _lblDropSub = FabricaControlesUi.CriarLabel(ServicoI18n.T("drop_sub"), 10.5, tokenCor: "texto_escuro");
        _lblDropSub.HorizontalAlignment = HorizontalAlignment.Center;
        vazioStack.Children.Add(_lblDropTexto);
        vazioStack.Children.Add(_lblDropSub);
        _estadoVazio = new Border { Child = vazioStack, Padding = new Thickness(20) };

        var areaLista = new Grid();
        areaLista.Children.Add(scroll);
        areaLista.Children.Add(_estadoVazio);
        root.Children.Add(areaLista);

        Child = root;
        AplicarTema(ThemeManager.PaletaAtual);
    }

    public void RenderizarFila(IReadOnlyList<string> arquivos, string destino)
    {
        _arquivosAtuais = [.. arquivos];
        _destinoAtual = destino;
        ReconstruirLinhas();
    }

    public void AtualizarStatusIa(
        IReadOnlySet<string> semLegenda,
        IReadOnlyDictionary<string, string> modelosIa,
        string modeloPadrao)
    {
        _semLegenda = new HashSet<string>(semLegenda, StringComparer.OrdinalIgnoreCase);
        _modelosIa = new Dictionary<string, string>(modelosIa, StringComparer.OrdinalIgnoreCase);
        _modeloPadrao = modeloPadrao;
        ReconstruirLinhas();
    }

    public void AtualizarDestinos(string novoDestino)
    {
        _destinoAtual = novoDestino;
        foreach (var linha in _linhas)
            linha.AtualizarDestino(novoDestino);
    }

    public void SetInterativo(bool interativo)
    {
        _interativo = interativo;
        _btnAdd.IsEnabled = interativo;
        _btnLimpar.IsEnabled = interativo;
        foreach (var linha in _linhas)
            linha.SetInterativo(interativo);
    }

    public void AplicarTema(PaletaTema p)
    {
        Background = ThemeManager.BrushDe(p.BgSidebar);
        BorderBrush = ThemeManager.BrushDe(p.BordaCard);
        BorderThickness = new Thickness(p.BordaLargura);
        CornerRadius = new CornerRadius(p.RaioCard);

        var fonte = new FontFamily(p.FonteUi);
        _lblTitulo.FontFamily = fonte;
        _lblTitulo.Foreground = ThemeManager.BrushDe(p.TextoPrincipal);

        _cabecalhoColunas.Background = ThemeManager.BrushDe(p.BgCard);
        _cabecalhoColunas.BorderBrush = ThemeManager.BrushDe(p.BordaCard);
        _cabecalhoColunas.BorderThickness = new Thickness(0, 0, 0, p.BordaLargura);

        foreach (var col in new[] { _colFmt, _colArquivo, _colDestino })
        {
            col.FontFamily = fonte;
            col.Foreground = ThemeManager.BrushDe(p.TextoEscuro);
        }

        _lblDropTexto.FontFamily = fonte;
        _lblDropTexto.Foreground = ThemeManager.BrushDe(p.TextoSecundario);
        _lblDropSub.FontFamily = fonte;
        _lblDropSub.Foreground = ThemeManager.BrushDe(p.TextoEscuro);

        FabricaControlesUi.ReaplicarBotao(_btnLimpar, EstiloBotao.Secundario, p);
        FabricaControlesUi.ReaplicarBotao(_btnAdd, EstiloBotao.Primario, p);

        foreach (var linha in _linhas)
            linha.AplicarTema(p);
    }

    public void RedefinirTextos(int totalArquivos)
    {
        _lblTitulo.Text = FormatarTituloFila(totalArquivos);
        _btnLimpar.Content = ServicoI18n.T("btn_limpar");
        _btnAdd.Content = ServicoI18n.T("btn_add");
        _colFmt.Text = ServicoI18n.T("fila_col_fmt");
        _colArquivo.Text = ServicoI18n.T("fila_col_arquivo");
        _colDestino.Text = ServicoI18n.T("fila_col_destino");
        _lblDropTexto.Text = ServicoI18n.T("drop_texto");
        _lblDropSub.Text = ServicoI18n.T("drop_sub");
        ReconstruirLinhas();
    }

    private void ReconstruirLinhas()
    {
        _painelItens.Children.Clear();
        _linhas.Clear();
        _lblTitulo.Text = FormatarTituloFila(_arquivosAtuais.Count);
        _estadoVazio.IsVisible = _arquivosAtuais.Count == 0;

        foreach (var arq in _arquivosAtuais)
        {
            _modelosIa.TryGetValue(arq, out var modeloArquivo);
            var linha = new LinhaArquivoFilaView(
                arq,
                _destinoAtual,
                _semLegenda.Contains(arq),
                modeloArquivo,
                _modeloPadrao,
                _interativo,
                _onRemoveItem,
                _onInspectIa);
            _linhas.Add(linha);
            _painelItens.Children.Add(linha);
        }
    }

    private static string FormatarTituloFila(int total)
    {
        var unidade = total == 1 ? ServicoI18n.T("arquivo_singular") : ServicoI18n.T("arquivo_plural");
        return $"{ServicoI18n.T("fila_titulo")} ({total} {unidade})";
    }
}
