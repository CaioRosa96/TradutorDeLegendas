using Tdl.Domain.Exceptions;

namespace Tdl.Adapters.Translation.Resilience;

/// <summary>
/// Disjuntor de rede (Circuit Breaker) thread-safe com lock fino e sonda única em Half-Open.
/// </summary>
public sealed class DisjuntorRede
{
    private readonly object _lock = new();
    private readonly int _failureThreshold;
    private readonly TimeSpan _recoveryTimeout;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action<string>? _logger;

    private int _failureCount;
    private DateTimeOffset _lastFailureTime = DateTimeOffset.MinValue;
    private bool _isOpen;
    private bool _sondaHalfOpenAtiva;

    public DisjuntorRede(
        int failureThreshold = 5,
        TimeSpan? recoveryTimeout = null,
        Func<DateTimeOffset>? clock = null,
        Action<string>? logger = null)
    {
        _failureThreshold = Math.Max(1, failureThreshold);
        _recoveryTimeout = recoveryTimeout ?? TimeSpan.FromSeconds(60);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _logger = logger;
    }

    public bool EstaAberto
    {
        get { lock (_lock) return _isOpen; }
    }

    public int ContagemFalhas
    {
        get { lock (_lock) return _failureCount; }
    }

    public bool SondaHalfOpenAtiva
    {
        get { lock (_lock) return _sondaHalfOpenAtiva; }
    }

    public bool Verificar()
    {
        var deveLogarHalfOpen = false;
        lock (_lock)
        {
            if (_isOpen)
            {
                if (_clock() - _lastFailureTime > _recoveryTimeout)
                {
                    if (_sondaHalfOpenAtiva)
                        throw new ExcecaoDisjuntorAberto("Circuit Breaker HALF-OPEN: Sonda em andamento.");
                    _isOpen = false;
                    _sondaHalfOpenAtiva = true;
                    deveLogarHalfOpen = true;
                }
                else
                {
                    throw new ExcecaoDisjuntorAberto("Circuit Breaker ABERTO: Abortando para evitar banimentos.");
                }
            }
            else if (_sondaHalfOpenAtiva)
            {
                throw new ExcecaoDisjuntorAberto("Circuit Breaker HALF-OPEN: Sonda em andamento.");
            }
        }

        if (deveLogarHalfOpen)
            _logger?.Invoke("Circuit Breaker: Testando recuperação da API (Half-Open).");

        return deveLogarHalfOpen;
    }

    public void LiberarSondaInterrompida()
    {
        lock (_lock)
        {
            if (_sondaHalfOpenAtiva)
            {
                _sondaHalfOpenAtiva = false;
                _isOpen = true;
                _lastFailureTime = _clock();
            }
        }
    }

    public void RegistrarFalha()
    {
        var deveLogarErro = false;
        lock (_lock)
        {
            _sondaHalfOpenAtiva = false;
            _failureCount++;
            _lastFailureTime = _clock();
            if (_failureCount >= _failureThreshold)
            {
                _isOpen = true;
                deveLogarErro = true;
            }
        }

        if (deveLogarErro)
            _logger?.Invoke($"Circuit Breaker disparado! Atingiu {_failureThreshold} falhas seguidas.");
    }

    public void RegistrarSucesso()
    {
        var deveLogarRecuperacao = false;
        lock (_lock)
        {
            if (_failureCount > 0 || _sondaHalfOpenAtiva)
                deveLogarRecuperacao = true;
            _failureCount = 0;
            _isOpen = false;
            _sondaHalfOpenAtiva = false;
        }

        if (deveLogarRecuperacao)
            _logger?.Invoke("Circuit Breaker: Conexão estabilizada. Resetando falhas.");
    }

    public static TimeSpan CalcularAtrasoBackoff(int tentativa) =>
        TimeSpan.FromSeconds(Math.Pow(2, tentativa) + Random.Shared.NextDouble() * 0.5);
}
