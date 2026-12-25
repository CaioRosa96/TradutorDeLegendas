namespace Tdl.Presentation.Presenters;

/// <summary>
/// Estado visual determinístico calculado para o modal de dependências MKVToolNix.
/// </summary>
public sealed record EstadoUiDependencias(
    string ChaveStatus,
    object[] ArgsStatus,
    string TokenCor,
    bool BotoesHabilitados,
    bool ExibirProgresso,
    bool ProgressoIndeterminado = false,
    double FracaoProgresso = 0.0);

/// <summary>
/// Máquina de estados pura (Zero-GUI) do fluxo de download/seleção do MKVToolNix.
/// </summary>
public sealed class DependenciasPresenter
{
    public const double BytesPorMb = 1024.0 * 1024.0;

    public bool Baixando { get; private set; }
    public bool Cancelado { get; private set; }
    public bool Decidido { get; private set; }

    public static (double Fracao, int Porcentagem, double MbBaixados, double MbTotais) CalcularProgresso(long baixados, long total)
    {
        var baixadosSeguro = Math.Max(0L, baixados);
        var totalSeguro = Math.Max(1L, total);
        var fracao = Math.Min(1.0, (double)baixadosSeguro / totalSeguro);
        return (
            fracao,
            (int)(fracao * 100),
            baixadosSeguro / BytesPorMb,
            Math.Max(0L, total) / BytesPorMb);
    }

    public EstadoUiDependencias? IniciarDownload()
    {
        if (Baixando || Decidido)
            return null;

        Baixando = true;
        Cancelado = false;
        return new EstadoUiDependencias(
            ChaveStatus: "lbl_dep_instalando_winget",
            ArgsStatus: [],
            TokenCor: "destaque_azul",
            BotoesHabilitados: false,
            ExibirProgresso: true,
            ProgressoIndeterminado: true);
    }

    public EstadoUiDependencias Progresso(long baixados, long total)
    {
        var (fracao, pct, mbB, mbT) = CalcularProgresso(baixados, total);
        return new EstadoUiDependencias(
            ChaveStatus: "lbl_dep_baixando",
            ArgsStatus: [pct, mbB, mbT],
            TokenCor: "destaque_azul",
            BotoesHabilitados: false,
            ExibirProgresso: true,
            ProgressoIndeterminado: false,
            FracaoProgresso: fracao);
    }

    public EstadoUiDependencias ConcluirDownload(bool sucesso, string caminho)
    {
        Baixando = false;
        if (sucesso)
            return CriarEstadoSucesso(caminho);

        return new EstadoUiDependencias(
            ChaveStatus: "lbl_dep_erro_download",
            ArgsStatus: [],
            TokenCor: "destaque_vermelho",
            BotoesHabilitados: true,
            ExibirProgresso: false);
    }

    public EstadoUiDependencias? SelecionarPasta(string? pasta, Func<string, (bool Sucesso, string CaminhoValidado)> validador)
    {
        if (Baixando || Decidido || string.IsNullOrWhiteSpace(pasta))
            return null;

        var (sucesso, caminhoValidado) = validador(pasta);
        if (sucesso)
            return CriarEstadoSucesso(caminhoValidado);

        return new EstadoUiDependencias(
            ChaveStatus: "lbl_dep_pasta_invalida",
            ArgsStatus: [],
            TokenCor: "destaque_vermelho",
            BotoesHabilitados: true,
            ExibirProgresso: false);
    }

    public void Cancelar() => Cancelado = true;

    public bool Finalizar()
    {
        if (Decidido)
            return false;
        Decidido = true;
        return true;
    }

    private static EstadoUiDependencias CriarEstadoSucesso(string caminho) =>
        new(
            ChaveStatus: "lbl_dep_sucesso",
            ArgsStatus: [caminho],
            TokenCor: "destaque_verde",
            BotoesHabilitados: false,
            ExibirProgresso: false);
}
