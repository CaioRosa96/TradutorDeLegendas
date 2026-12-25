using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Tdl.Desktop.Themes;

namespace Tdl.Desktop.Components;

/// <summary>
/// Diálogo modal compacto para confirmações Sim/Não e avisos compatível com Avalonia.Headless.
/// </summary>
public sealed class DialogoMensagemWindow : Window
{
    private readonly TaskCompletionSource<bool> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _respondido;

    private DialogoMensagemWindow(string titulo, string mensagem, bool modoSimNao)
    {
        var p = ThemeManager.PaletaAtual;
        Title = titulo;
        Width = 440;
        MinHeight = 160;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ThemeManager.BrushDe(p.BgJanela);

        var root = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 14,
        };

        var card = FabricaControlesUi.CriarCard(
            FabricaControlesUi.CriarLabel(mensagem, 11.5),
            padding: new Thickness(14, 12));
        root.Children.Add(card);

        var botoes = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
        };

        if (modoSimNao)
        {
            botoes.Children.Add(FabricaControlesUi.CriarBotao("Não", EstiloBotao.Secundario, 30, 80, () => Responder(false)));
            botoes.Children.Add(FabricaControlesUi.CriarBotao("Sim", EstiloBotao.Verde, 30, 80, () => Responder(true)));
        }
        else
        {
            botoes.Children.Add(FabricaControlesUi.CriarBotao("OK", EstiloBotao.Primario, 30, 80, () => Responder(true)));
        }

        root.Children.Add(botoes);
        Content = root;
        Closed += (_, _) => Responder(false);
    }

    private void Responder(bool valor)
    {
        if (_respondido)
            return;
        _respondido = true;
        _tcs.TrySetResult(valor);
        Close();
    }

    public static async Task<bool> PerguntarSimNaoAsync(Window owner, string titulo, string mensagem)
    {
        var dlg = new DialogoMensagemWindow(titulo, mensagem, modoSimNao: true);
        await dlg.ShowDialog(owner);
        return await dlg._tcs.Task;
    }

    public static async Task ExibirAvisoAsync(Window owner, string titulo, string mensagem)
    {
        var dlg = new DialogoMensagemWindow(titulo, mensagem, modoSimNao: false);
        await dlg.ShowDialog(owner);
        await dlg._tcs.Task;
    }
}
