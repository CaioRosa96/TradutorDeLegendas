using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Tdl.Desktop.Themes;
using Tdl.Desktop.Views;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Themes;

namespace Tdl.Desktop;

/// <summary>
/// Aplicação Avalonia principal — inicializa tema, idioma e janela principal.
/// </summary>
public sealed class App : Avalonia.Application
{
    public DependenciasDesktopContext? Contexto { get; private set; }

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Contexto = new DependenciasDesktopContext();
            var prefs = Contexto.PreferenciasRepo.Carregar();

            ServicoI18n.Inicializar(prefs.IdiomaApp, Path.Combine(Contexto.DiretorioBase, "locales"));
            CatalogoTemas.Inicializar(prefs.Tema);
            ThemeManager.AplicarNosRecursos(CatalogoTemas.ObterPaletaAtiva());

            desktop.MainWindow = new MainWindow(Contexto);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
