namespace Tdl.Domain.Exceptions;

/// <summary>
/// Exceção lançada quando o disjuntor de rede está aberto para evitar bloqueios ou banimento de IP.
/// </summary>
public sealed class ExcecaoDisjuntorAberto(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Exceção lançada quando credenciais ou permissões HTTP (401/403) são inválidas.
/// </summary>
public sealed class ExcecaoAutenticacaoProvedor(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Exceção lançada em falhas de inicialização gráfica, driver ou alocação de VRAM no runtime GPU.
/// </summary>
public sealed class ExcecaoErroRuntimeGpu(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Exceção lançada quando o pacote oficial de runtime GPU ainda não foi publicado nas releases.
/// </summary>
public sealed class ExcecaoRuntimeGpuNaoPublicado(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Exceção lançada em falhas irrecuperáveis de download, integridade SHA-256 ou aplicação de atualização.
/// </summary>
public sealed class ErroAtualizacaoException(string message, Exception? innerException = null)
    : Exception(message, innerException);
