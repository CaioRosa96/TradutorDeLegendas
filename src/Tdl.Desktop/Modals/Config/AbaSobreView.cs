using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Desktop.Threading;
using Tdl.Domain.Versioning;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Updates;

namespace Tdl.Desktop.Modals.Config;

/// <summary>
/// Aba Sobre com versão (InfoVersao), créditos, link GitHub e verificador/aplicador SHA-256.
/// </summary>
public sealed class AbaSobreView : DockPanel
{
    private readonly Window _modalPai;
    private readonly DependenciasDesktopContext _ctx;
    private readonly Action _aoSolicitarFechamentoApp;
    private readonly TextBlock _lblVersao;
    private readonly TextBlock _lblDesc;
    private readonly Button _btnGithub;
    private readonly Button _btnVerificarUpdate;
    private readonly TextBlock _lblStatusUpdate;
    private readonly Button _btnCreditos;
    private readonly TextBlock _lblLicenca;
    private ResultadoAtualizacao? _ultimaReleaseDisponivel;

    public AbaSobreView(Window modalPai, DependenciasDesktopContext ctx, Action aoSolicitarFechamentoApp)
    {
        _modalPai = modalPai;
        _ctx = ctx;
        _aoSolicitarFechamentoApp = aoSolicitarFechamentoApp;
        LastChildFill = true;
        Margin = new Thickness(16);

        _lblLicenca = FabricaControlesUi.CriarLabel(ServicoI18n.T("lbl_licenca"), 10, tokenCor: "texto_escuro");
        _lblLicenca.HorizontalAlignment = HorizontalAlignment.Center;
        _lblLicenca.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(_lblLicenca, Dock.Bottom);
        Children.Add(_lblLicenca);

        var centro = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 10,
        };

        var lblNome = FabricaControlesUi.CriarLabel("TRADUTOR DE LEGENDAS", 16, negrito: true);
        lblNome.HorizontalAlignment = HorizontalAlignment.Center;
        centro.Children.Add(lblNome);

        _lblVersao = FabricaControlesUi.CriarLabel(InfoVersao.FormatarRotuloSobre(ServicoI18n.T("lbl_versao")), 12, tokenCor: "destaque_azul");
        _lblVersao.HorizontalAlignment = HorizontalAlignment.Center;
        centro.Children.Add(_lblVersao);

        _lblDesc = FabricaControlesUi.CriarLabel(ServicoI18n.T("desc_sobre"), 11, tokenCor: "texto_secundario");
        _lblDesc.TextAlignment = Avalonia.Media.TextAlignment.Center;
        _lblDesc.HorizontalAlignment = HorizontalAlignment.Center;
        centro.Children.Add(_lblDesc);

        var acoes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        _btnGithub = FabricaControlesUi.CriarBotao(
            ServicoI18n.T("btn_github"),
            EstiloBotao.Primario,
            altura: 30,
            aoClicar: () => DependenciasDesktopContext.AbrirUrlNoNavegador(VerificadorAtualizacao.UrlRepositorio));
        _btnVerificarUpdate = FabricaControlesUi.CriarBotao(
            ServicoI18n.T("btn_verificar_atualizacao"),
            EstiloBotao.Secundario,
            altura: 30,
            aoClicar: AoClicarAtualizacao);
        acoes.Children.Add(_btnGithub);
        acoes.Children.Add(_btnVerificarUpdate);
        centro.Children.Add(acoes);

        _lblStatusUpdate = FabricaControlesUi.CriarLabel(string.Empty, 11, tokenCor: "texto_secundario");
        _lblStatusUpdate.HorizontalAlignment = HorizontalAlignment.Center;
        centro.Children.Add(_lblStatusUpdate);

        _btnCreditos = FabricaControlesUi.CriarBotao(
            ServicoI18n.T("lbl_creditos_autor"),
            EstiloBotao.Secundario,
            altura: 26,
            aoClicar: () => DependenciasDesktopContext.AbrirUrlNoNavegador(VerificadorAtualizacao.UrlPerfilAutor));
        _btnCreditos.HorizontalAlignment = HorizontalAlignment.Center;
        centro.Children.Add(_btnCreditos);

        Children.Add(centro);
    }

    public void RedefinirTextos()
    {
        _lblVersao.Text = InfoVersao.FormatarRotuloSobre(ServicoI18n.T("lbl_versao"));
        _lblDesc.Text = ServicoI18n.T("desc_sobre");
        _btnGithub.Content = ServicoI18n.T("btn_github");
        if (_ultimaReleaseDisponivel is null && _btnVerificarUpdate.IsEnabled)
            _btnVerificarUpdate.Content = ServicoI18n.T("btn_verificar_atualizacao");
        _btnCreditos.Content = ServicoI18n.T("lbl_creditos_autor");
        _lblLicenca.Text = ServicoI18n.T("lbl_licenca");
    }

    private void AoClicarAtualizacao()
    {
        if (_ultimaReleaseDisponivel is { AtualizacaoDisponivel: true } release)
        {
            if (release.PodeAutoAtualizar)
                AplicarAtualizacao(release);
            else
                DependenciasDesktopContext.AbrirUrlNoNavegador(release.UrlDownload);
            return;
        }

        _btnVerificarUpdate.IsEnabled = false;
        _lblStatusUpdate.Text = ServicoI18n.T("lbl_verificando_atualizacao");
        _lblStatusUpdate.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.TextoSecundario);

        _ = Task.Run(async () =>
        {
            var resultado = await _ctx.VerificadorAtualizacao.VerificarAsync(diretorioApp: _ctx.DiretorioBase).ConfigureAwait(false);
            SincronizadorDialogoUi.Despachar(() => ExibirResultado(resultado));
        });
    }

    private void ExibirResultado(ResultadoAtualizacao resultado)
    {
        _btnVerificarUpdate.IsEnabled = true;
        if (!resultado.Sucesso)
        {
            _ultimaReleaseDisponivel = null;
            _btnVerificarUpdate.Content = ServicoI18n.T("btn_verificar_atualizacao");
            _lblStatusUpdate.Text = ServicoI18n.T("lbl_erro_atualizacao");
            _lblStatusUpdate.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueVermelho);
            return;
        }

        if (resultado.AtualizacaoDisponivel)
        {
            _ultimaReleaseDisponivel = resultado;
            _lblStatusUpdate.Text = ServicoI18n.Formatar("lbl_nova_versao_disponivel", resultado.VersaoRemota, resultado.VersaoAtual);
            _lblStatusUpdate.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueVerde);
            _btnVerificarUpdate.Content = ServicoI18n.Formatar("btn_baixar_atualizacao", resultado.VersaoRemota);
            FabricaControlesUi.ReaplicarBotao(_btnVerificarUpdate, EstiloBotao.Verde);
            return;
        }

        _ultimaReleaseDisponivel = null;
        _btnVerificarUpdate.Content = ServicoI18n.T("btn_verificar_atualizacao");
        _lblStatusUpdate.Text = ServicoI18n.Formatar("lbl_atualizado", resultado.VersaoAtual);
        _lblStatusUpdate.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueVerde);
    }

    private void AplicarAtualizacao(ResultadoAtualizacao release)
    {
        _btnVerificarUpdate.IsEnabled = false;
        _lblStatusUpdate.Text = $"Atualizando para {release.VersaoRemota}...";
        _lblStatusUpdate.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueAzul);

        _ = Task.Run(() => VerificadorAtualizacao.ExecutarOuAbrirNavegadorAsync(
            release,
            _ctx.DiretorioBase,
            abrirNavegador: url => SincronizadorDialogoUi.Despachar(() =>
            {
                _btnVerificarUpdate.IsEnabled = true;
                DependenciasDesktopContext.AbrirUrlNoNavegador(url);
            }),
            aoProntoParaReiniciar: () => SincronizadorDialogoUi.Despachar(() =>
            {
                _modalPai.Close();
                _aoSolicitarFechamentoApp();
            }),
            aplicador: _ctx.AplicadorAtualizacao,
            usarScriptExterno: true,
            aoProgredir: fracao => SincronizadorDialogoUi.Despachar(() =>
            {
                var pct = (int)Math.Clamp(Math.Round(fracao * 100.0), 0, 100);
                _lblStatusUpdate.Text = $"Atualizando para {release.VersaoRemota}... {pct}%";
            }),
            aoFalhar: ex =>
            {
                _ctx.Logger.Error($"Falha no auto-update para {release.VersaoRemota}; abrindo release no navegador: {ex.Message}");
                SincronizadorDialogoUi.Despachar(() =>
                {
                    _lblStatusUpdate.Text = ServicoI18n.T("lbl_erro_atualizacao");
                    _lblStatusUpdate.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueVermelho);
                });
            }));
    }
}
