"""Testes de concorrência do Circuit Breaker do MotorTraducaoGoogle sobre httpx."""
import os
import sys
import threading
import time
from types import SimpleNamespace

import httpx
import pytest

sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), '../../')))

from tradutor.tradutores.google import ExcecaoDisjuntorAberto, MotorTraducaoGoogle

TIMEOUT_SINCRONIA = 10.0


def _aguardar_barreira(barreira: threading.Barrier, contexto: str) -> None:
    """Sincroniza threads na barreira com mensagem explícita em caso de timeout."""
    try:
        barreira.wait(TIMEOUT_SINCRONIA)
    except threading.BrokenBarrierError as exc:
        raise TimeoutError(
            f"Timeout ({TIMEOUT_SINCRONIA:.1f}s) ou quebra de sincronização em '{contexto}'."
        ) from exc


def _resposta_google_mock(status_code: int = 200, payload=None):
    return SimpleNamespace(
        status_code=status_code,
        json=lambda: payload,
        raise_for_status=lambda: None,
    )


@pytest.fixture
def client_falso(mocker):
    """Substitui o httpx.Client do MotorTraducaoGoogle para impedir acesso à rede."""
    return mocker.patch("tradutor.tradutores.google.httpx.Client").return_value


@pytest.fixture
def logger_falso(mocker):
    """Captura logs emitidos tanto no adaptador Google quanto no DisjuntorRede."""
    mock_log = mocker.patch("tradutor.tradutores.disjuntor.app_logger")
    mocker.patch("tradutor.tradutores.google.app_logger", mock_log)
    return mock_log


def test_half_open_nao_sobrescreve_disjuntor_reaberto_por_outra_thread(client_falso, logger_falso):
    """Reproduz a escrita obsoleta (stale write) na transição half-open."""
    motor = MotorTraducaoGoogle(failure_threshold=2, recovery_timeout=60)
    motor._is_open = True
    motor._failure_count = 2
    motor._last_failure_time = time.time() - 61

    a_decidiu = threading.Event()
    b_terminou = threading.Event()

    def pausar_thread_a(*_args, **_kwargs):
        a_decidiu.set()
        if not b_terminou.wait(TIMEOUT_SINCRONIA):
            raise TimeoutError(f"Timeout ({TIMEOUT_SINCRONIA:.1f}s) aguardando thread_b concluir.")

    logger_falso.info.side_effect = pausar_thread_a

    def thread_b():
        assert a_decidiu.wait(TIMEOUT_SINCRONIA), "Timeout aguardando decisão da thread A."
        motor._record_failure()
        b_terminou.set()

    tb = threading.Thread(target=thread_b)
    tb.start()
    motor._check_circuit()
    tb.join(TIMEOUT_SINCRONIA)
    assert not tb.is_alive(), "Thread B não finalizou dentro do timeout."

    assert motor._failure_count == 3
    assert motor._is_open is True
    with pytest.raises(ExcecaoDisjuntorAberto):
        motor._check_circuit()


def test_falhas_concorrentes_nao_perdem_incrementos(client_falso, logger_falso):
    """Todas as falhas registradas simultaneamente devem ser contabilizadas."""
    motor = MotorTraducaoGoogle(failure_threshold=10_000)
    total_threads, falhas_por_thread = 8, 500
    barreira = threading.Barrier(total_threads)

    def registrar():
        _aguardar_barreira(barreira, "test_falhas_concorrentes_nao_perdem_incrementos")
        for _ in range(falhas_por_thread):
            motor._record_failure()

    threads = [threading.Thread(target=registrar) for _ in range(total_threads)]
    for t in threads:
        t.start()
    for t in threads:
        t.join(TIMEOUT_SINCRONIA)
        assert not t.is_alive(), "Thread de falha não finalizou dentro do timeout."

    assert motor._failure_count == total_threads * falhas_por_thread


def test_chamada_de_rede_permanece_fora_do_lock(client_falso, logger_falso):
    """Três threads precisam estar simultaneamente dentro da chamada de rede HTTP."""
    total_threads = 3
    barreira = threading.Barrier(total_threads, timeout=TIMEOUT_SINCRONIA)

    def rede_simulada(_url, *, params=None, data=None, headers=None):
        _aguardar_barreira(barreira, "test_chamada_de_rede_permanece_fora_do_lock")
        texto = data["q"]
        dest = params["tl"]
        return _resposta_google_mock(200, [[[f"[{dest}] {texto}", texto]]])

    client_falso.post.side_effect = rede_simulada
    motor = MotorTraducaoGoogle(max_retries=1)
    resultados, erros = [], []

    def traduzir(i):
        try:
            resultados.append(motor.translate(f"linha {i}", "en", "pt"))
        except Exception as exc:
            erros.append(exc)

    threads = [threading.Thread(target=traduzir, args=(i,)) for i in range(total_threads)]
    for t in threads:
        t.start()
    for t in threads:
        t.join(TIMEOUT_SINCRONIA)
        assert not t.is_alive(), "Thread de tradução não finalizou dentro do timeout."

    assert erros == []
    assert sorted(resultados) == ["[pt] linha 0", "[pt] linha 1", "[pt] linha 2"]
    assert motor._failure_count == 0


def test_isolamento_instancia_client_por_thread(logger_falso):
    """Cada thread do pool deve possuir sua própria instância de httpx.Client (threading.local)."""
    instancias_vistas = []
    lock_lista = threading.Lock()
    barreira = threading.Barrier(2, timeout=TIMEOUT_SINCRONIA)

    def handler(request: httpx.Request) -> httpx.Response:
        _aguardar_barreira(barreira, "test_isolamento_instancia_client_por_thread")
        return httpx.Response(200, json=[[["[pt] fala", "fala"]]])

    motor = MotorTraducaoGoogle(max_retries=1, transport=httpx.MockTransport(handler))
    erros = []

    def worker(i):
        try:
            motor.translate(f"fala {i}", "en", "pt")
            with lock_lista:
                instancias_vistas.append(id(motor._client))
        except Exception as exc:
            erros.append(exc)

    t1 = threading.Thread(target=worker, args=(1,))
    t2 = threading.Thread(target=worker, args=(2,))
    t1.start()
    t2.start()
    t1.join(TIMEOUT_SINCRONIA)
    t2.join(TIMEOUT_SINCRONIA)
    assert not t1.is_alive() and not t2.is_alive(), "Thread do worker não finalizou dentro do timeout."
    assert erros == []

    assert len(instancias_vistas) == 2
    assert instancias_vistas[0] != instancias_vistas[1]


def test_orquestrador_compartilha_mesmo_motor_entre_arquivos_da_fila(mocker, tmp_path):
    """O Circuit Breaker não pode ser resetado ao avançar para o próximo arquivo da fila."""
    from tradutor.orquestrador import OrquestradorTraducoes

    arq1 = str(tmp_path / "ep1.srt")
    arq2 = str(tmp_path / "ep2.srt")
    for p in (arq1, arq2):
        with open(p, "w", encoding="utf-8") as f:
            f.write("1\n00:00:01,000 --> 00:00:02,000\nHello\n\n")

    motores_injetados = []

    class FakeServicoTraducao:
        def __init__(self, logger, progress_callback, is_cancelled_callback=None, engine=None, video_filename=None, **_kwargs):
            motores_injetados.append(engine)

        async def pipeline(self, origem, destino, idioma_preferido="auto", idioma_destino="pt"):
            with open(destino, "w", encoding="utf-8") as f:
                f.write("1\n00:00:01,000 --> 00:00:02,000\nOlá\n\n")

    mocker.patch("tradutor.estrategias.processador_base.ServicoTraducao", FakeServicoTraducao)

    orq = OrquestradorTraducoes()
    orq.set_callbacks(lambda _m: None, lambda _c, _t: None, lambda _n: True, lambda: None)
    orq._is_running = True
    orq._process_files([arq1, arq2], "en", "pt", True)

    assert len(motores_injetados) == 2
    assert motores_injetados[0] is not None
    assert motores_injetados[0] is motores_injetados[1]


def test_motor_sanitiza_idioma_destino(client_falso, logger_falso):
    """Garante que o motor converte 'pt-br' para 'pt' e rejeita destinos inválidos."""
    motor = MotorTraducaoGoogle()
    client_falso.post.return_value = _resposta_google_mock(200, [[["Olá mundo", "Hello world"]]])

    res = motor.translate("Hello world", src_lang="en", dest_lang="pt-br")
    assert res == "Olá mundo"
    assert client_falso.post.call_args.kwargs["params"]["tl"] == "pt"

    client_falso.post.reset_mock()
    with pytest.raises(ValueError, match="Idioma de destino invalido"):
        motor.translate("Hello", src_lang="en", dest_lang="auto")
    assert client_falso.post.call_count == 0

    with pytest.raises(ValueError, match="Idioma de destino invalido"):
        motor.translate("Hello", src_lang="en", dest_lang="invalido_xyz")
    assert client_falso.post.call_count == 0


def test_half_open_com_dest_invalido_nao_trava_sonda(client_falso, logger_falso):
    """Destinos inválidos não podem adquirir e vazar a trava de sonda Half-Open."""
    motor = MotorTraducaoGoogle(max_retries=1, failure_threshold=2, recovery_timeout=10)
    motor._is_open = True
    motor._failure_count = 2
    motor._last_failure_time = time.time() - 20

    with pytest.raises(ValueError, match="Idioma de destino invalido"):
        motor.translate("Hello", "en", "auto")

    assert motor._sonda_half_open_ativa is False

    client_falso.post.return_value = _resposta_google_mock(200, [[["Ola", "Hello"]]])
    assert motor.translate("Hello", "en", "pt") == "Ola"
    assert motor._sonda_half_open_ativa is False


def test_backoff_aplica_jitter_com_random_uniform(client_falso, logger_falso, mocker):
    """O backoff exponencial entre retentativas deve aplicar jitter via random.uniform."""
    client_falso.post.side_effect = [
        RuntimeError("erro temporario"),
        _resposta_google_mock(200, [[["Ola", "Hello"]]]),
    ]
    mocker.patch("tradutor.tradutores.disjuntor.random.uniform", return_value=0.25)
    mock_sleep = mocker.patch("tradutor.tradutores.google.time.sleep")

    motor = MotorTraducaoGoogle(max_retries=2)
    assert motor.translate("Hello", "en", "pt") == "Ola"
    mock_sleep.assert_called_once_with(pytest.approx(1.25))
