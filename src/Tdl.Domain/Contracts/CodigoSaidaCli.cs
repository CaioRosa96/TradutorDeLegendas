namespace Tdl.Domain.Contracts;

/// <summary>
/// Códigos de saída padronizados da interface CLI headless.
/// </summary>
public enum CodigoSaidaCli
{
    Sucesso = 0,
    ErroFatalArquivo = 1,
    IgnoradoIdiomaExistente = 2,
    ErroRedeOuDisjuntor = 3,
    SemLegendaDisponivel = 4,
    DependenciaAusente = 5,
    ErroAutenticacao = 6,
}
