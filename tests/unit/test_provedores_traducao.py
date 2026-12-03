"""Testes unitários offline para DisjuntorRede, env_config, motores plugáveis, cache e CLI."""
from __future__ import annotations

import json
from unittest.mock import MagicMock, patch

import httpx
import pytest

from tradutor.cache import CacheTraducoes
from tradutor.cli import CodigoSaidaCli, executar_cli
from tradutor.tradutores import (
    DisjuntorRede,
    ExcecaoAutenticacaoProvedor,
    ExcecaoDisjuntorAberto,
    FabricaTradutores,
    MotorTraducaoDeepL,
    MotorTraducaoGemini,
    MotorTraducaoGoogle,
    MotorTraducaoOpenAICompat,
)
from tradutor.tradutores.env_config import (
    carregar_env_local,
    eh_host_local,
    obter_variavel_ambiente,
    sanitizar_erro_http,
    status_credenciais_provedor,
)


def test_disjuntor_rede_sonda_unica_e_liberacao_excecao(mocker):
    disj = DisjuntorRede(failure_threshold=2, recovery_timeout=5)
    disj.registrar_falha()
    disj.registrar_falha()
    assert disj._is_open is True

    disj._last_failure_time = 0.0
    assert disj.verificar() is True
    assert disj._sonda_half_open_ativa is True

    with pytest.raises(ExcecaoDisjuntorAberto):
        disj.verificar()

    disj.liberar_sonda_interrompida()
    assert disj._sonda_half_open_ativa is False
    assert disj._is_open is True

    mocker.patch("tradutor.tradutores.disjuntor.random.uniform", return_value=0.1)
    assert DisjuntorRede.calcular_atraso_backoff(2) == pytest.approx(4.1)


def test_env_config_carrega_env_local_prioriza_os_environ_e_sanitiza_segredos(tmp_path, monkeypatch):
    arq_env = tmp_path / ".env"
    arq_env.write_text(
        '# Comentario\nTDL_GEMINI_API_KEY="chave-do-arquivo-1234"\nTDL_LLM_MODEL=qwen2.5:7b\n',
        encoding="utf-8",
    )
    lido = carregar_env_local(str(arq_env))
    assert lido["TDL_GEMINI_API_KEY"] == "chave-do-arquivo-1234"
    assert lido["TDL_LLM_MODEL"] == "qwen2.5:7b"

    monkeypatch.delenv("TDL_GEMINI_API_KEY", raising=False)
    assert obter_variavel_ambiente("TDL_GEMINI_API_KEY", caminho_env=str(arq_env)) == "chave-do-arquivo-1234"

    monkeypatch.setenv("TDL_GEMINI_API_KEY", "chave-so-prioritaria-9999")
    assert obter_variavel_ambiente("TDL_GEMINI_API_KEY", caminho_env=str(arq_env)) == "chave-so-prioritaria-9999"

    msg_bruta = "Falha Authorization: Bearer sk-secret-xyz x-goog-api-key: chave-so-prioritaria-9999 ?key=abc123"
    limpa = sanitizar_erro_http(msg_bruta, segredos=["chave-so-prioritaria-9999", "sk-secret-xyz"])
    assert "chave-so-prioritaria-9999" not in limpa
    assert "sk-secret-xyz" not in limpa
    assert "abc123" not in limpa
    assert "[REDACTED]" in limpa

    assert eh_host_local("http://localhost:11434/v1") is True
    assert eh_host_local("https://api.openai.com/v1") is False
    assert status_credenciais_provedor("google", str(arq_env)) == (True, "google")
    assert status_credenciais_provedor("gemini", str(arq_env)) == (True, "TDL_GEMINI_API_KEY")


def test_motor_google_httpx_multilinha_429_403_400_e_vazia(mocker):
    mocker.patch("tradutor.tradutores.google.time.sleep")

    def handler_ok(request: httpx.Request) -> httpx.Response:
        assert request.method == "POST"
        assert request.url.params["tl"] == "pt"
        return httpx.Response(200, json=[[["Linha 1\n", "L1"], ["Linha 2", "L2"]]])

    motor_ok = MotorTraducaoGoogle(transport=httpx.MockTransport(handler_ok))
    assert motor_ok.translate("L1\nL2", "en", "pt-br") == "Linha 1\nLinha 2"

    tentativas = {"n": 0}

    def handler_429(_req: httpx.Request) -> httpx.Response:
        tentativas["n"] += 1
        if tentativas["n"] == 1:
            return httpx.Response(429, text="Too Many Requests")
        return httpx.Response(200, json=[[["Recuperado", "Recovered"]]])

    motor_429 = MotorTraducaoGoogle(max_retries=2, transport=httpx.MockTransport(handler_429))
    assert motor_429.translate("Recovered", "en", "pt") == "Recuperado"
    assert tentativas["n"] == 2

    chamadas_403 = {"n": 0}

    def handler_403(_req: httpx.Request) -> httpx.Response:
        chamadas_403["n"] += 1
        return httpx.Response(403, text="Forbidden")

    motor_403 = MotorTraducaoGoogle(max_retries=3, transport=httpx.MockTransport(handler_403))
    with pytest.raises(ExcecaoAutenticacaoProvedor):
        motor_403.translate("Hello", "en", "pt")
    assert chamadas_403["n"] == 1

    chamadas_400 = {"n": 0}

    def handler_400(_req: httpx.Request) -> httpx.Response:
        chamadas_400["n"] += 1
        return httpx.Response(400, text="Bad Request")

    motor_400 = MotorTraducaoGoogle(max_retries=3, transport=httpx.MockTransport(handler_400))
    with pytest.raises(RuntimeError, match="HTTP 400"):
        motor_400.translate("Hello", "en", "pt")
    assert chamadas_400["n"] == 1

    motor_vazio = MotorTraducaoGoogle(max_retries=1, transport=httpx.MockTransport(lambda _r: httpx.Response(200, json=[[]])))
    with pytest.raises(RuntimeError, match="Resposta vazia"):
        motor_vazio.translate("Hello", "en", "pt")


def test_motor_deepl_endpoints_erros_e_sanitizacao(mocker):
    mocker.patch("tradutor.tradutores.deepl.time.sleep")
    urls_vistas = []

    def handler_ok(request: httpx.Request) -> httpx.Response:
        urls_vistas.append(str(request.url))
        assert request.headers["Authorization"] == "DeepL-Auth-Key segredo-deepl:fx"
        corpo = json.loads(request.content.decode("utf-8"))
        assert corpo["target_lang"] == "PT-BR"
        return httpx.Response(200, json={"translations": [{"text": "Ola DeepL"}]})

    motor_free = MotorTraducaoDeepL(
        api_key="segredo-deepl:fx",
        transport=httpx.MockTransport(handler_ok),
    )
    assert motor_free.translate("Hello", "en", "pt") == "Ola DeepL"
    assert urls_vistas[0].startswith("https://api-free.deepl.com/v2/translate")
    assert motor_free.identificador_cache == "deepl"

    motor_401 = MotorTraducaoDeepL(
        api_key="segredo-invalido-xyz",
        max_retries=3,
        transport=httpx.MockTransport(lambda _r: httpx.Response(401)),
    )
    with pytest.raises(ExcecaoAutenticacaoProvedor):
        motor_401.translate("Hello", "en", "pt")

    def handler_500_vazando(_req: httpx.Request) -> httpx.Response:
        raise httpx.ConnectError("Erro com DeepL-Auth-Key segredo-super-secreto na rede")

    motor_vaz = MotorTraducaoDeepL(
        api_key="segredo-super-secreto",
        max_retries=1,
        transport=httpx.MockTransport(handler_500_vazando),
    )
    with pytest.raises(RuntimeError) as exc_info:
        motor_vaz.translate("Hello", "en", "pt")
    assert "segredo-super-secreto" not in str(exc_info.value)


def test_motor_gemini_header_seguro_e_erros(mocker):
    mocker.patch("tradutor.tradutores.gemini.time.sleep")

    def handler_ok(request: httpx.Request) -> httpx.Response:
        assert "key=" not in str(request.url)
        assert request.headers["x-goog-api-key"] == "gem-secret-token-77"
        return httpx.Response(
            200,
            json={"candidates": [{"content": {"parts": [{"text": "Ola Gemini\n"}]}}]},
        )

    motor = MotorTraducaoGemini(
        api_key="gem-secret-token-77",
        modelo="gemini-2.5-flash",
        transport=httpx.MockTransport(handler_ok),
    )
    assert motor.identificador_cache == "gemini:gemini-2.5-flash"
    assert motor.translate("Hello", "en", "pt") == "Ola Gemini"

    chamadas_403 = {"n": 0}

    def handler_403(_r: httpx.Request) -> httpx.Response:
        chamadas_403["n"] += 1
        return httpx.Response(403)

    motor_403 = MotorTraducaoGemini(
        api_key="gem-secret-token-77",
        max_retries=3,
        transport=httpx.MockTransport(handler_403),
    )
    with pytest.raises(ExcecaoAutenticacaoProvedor):
        motor_403.translate("Hello", "en", "pt")
    assert chamadas_403["n"] == 1


def test_motor_openai_compat_local_remoto_e_erros():
    def handler_local(request: httpx.Request) -> httpx.Response:
        assert "Authorization" not in request.headers
        return httpx.Response(
            200,
            json={"choices": [{"message": {"content": "Traducao local"}}]},
        )

    motor_local = MotorTraducaoOpenAICompat(
        base_url="http://localhost:11434/v1",
        modelo="llama3.1:8b",
        api_key="",
        transport=httpx.MockTransport(handler_local),
    )
    assert motor_local.identificador_cache == "openai_compat:llama3.1:8b"
    assert motor_local.translate("Local text", "en", "pt") == "Traducao local"

    motor_remoto_sem_chave = MotorTraducaoOpenAICompat(
        base_url="https://api.openai.com/v1",
        modelo="gpt-4o-mini",
        api_key="",
    )
    with pytest.raises(ExcecaoAutenticacaoProvedor):
        motor_remoto_sem_chave.translate("Hi", "en", "pt")

    motor_401 = MotorTraducaoOpenAICompat(
        base_url="https://api.openai.com/v1",
        modelo="gpt-4o-mini",
        api_key="sk-fake-key",
        max_retries=3,
        transport=httpx.MockTransport(lambda _r: httpx.Response(401)),
    )
    with pytest.raises(ExcecaoAutenticacaoProvedor):
        motor_401.translate("Hi", "en", "pt")


def test_fabrica_tradutores_e_isolamento_cache(tmp_path):
    assert FabricaTradutores.listar_provedores_disponiveis() == ["google", "deepl", "gemini", "openai_compat"]
    assert isinstance(FabricaTradutores.criar("google"), MotorTraducaoGoogle)
    assert isinstance(FabricaTradutores.criar("deepl", api_key="abc"), MotorTraducaoDeepL)
    gm = FabricaTradutores.criar("gemini", modelo="gemini-2.5-flash", api_key="abc")
    assert isinstance(gm, MotorTraducaoGemini)
    assert gm.identificador_cache == "gemini:gemini-2.5-flash"
    oa = FabricaTradutores.criar("openai_compat", modelo="qwen2.5", base_url="http://localhost:11434/v1")
    assert isinstance(oa, MotorTraducaoOpenAICompat)
    with pytest.raises(ValueError, match="Provedor de tradução desconhecido"):
        FabricaTradutores.criar("provedor_inexistente")

    cache = CacheTraducoes(str(tmp_path / "cache_prov.db"))
    assert cache._gerar_hash("Hello", "en", "pt") == cache._gerar_hash("Hello", "en", "pt", provedor="google")
    cache.put("Hello", "en", "pt", "Ola Google")
    cache.put("Hello", "en", "pt", "Ola Gemini", provedor="gemini:gemini-2.5-flash")
    assert cache.get("Hello", "en", "pt") == "Ola Google"
    assert cache.get("Hello", "en", "pt", provedor="gemini:gemini-2.5-flash") == "Ola Gemini"


def test_cli_provider_model_e_erro_autenticacao(tmp_path, capsys):
    srt_fake = tmp_path / "ep.srt"
    srt_fake.write_text("1\n00:00:01,000 --> 00:00:02,000\nHello\n", encoding="utf-8")

    mock_proc = MagicMock()
    mock_proc.process.return_value = True
    mock_proc.ultimos_caminhos_saida = {"video": None, "legenda": str(tmp_path / "ep_PT.srt")}
    mock_proc.ultimo_idioma_detectado = "eng"

    with patch("tradutor.estrategias.fabrica.FabricaProcessadores.get_processor", return_value=mock_proc) as mock_get:
        ret = executar_cli([
            "--headless", "-i", str(srt_fake), "-d", "pt",
            "--provider", "gemini", "--model", "gemini-2.5-flash", "--json",
        ])
        assert ret == CodigoSaidaCli.SUCESSO
        capsys.readouterr()
        cfg = mock_get.call_args.kwargs["config"]
        assert cfg.provedor_traducao == "gemini"
        assert cfg.modelo_traducao == "gemini-2.5-flash"

    mock_proc.process.side_effect = ExcecaoAutenticacaoProvedor("TDL_GEMINI_API_KEY ausente")
    with patch("tradutor.estrategias.fabrica.FabricaProcessadores.get_processor", return_value=mock_proc):
        ret_auth = executar_cli(["--headless", "-i", str(srt_fake), "-d", "pt", "--provider", "gemini", "--json"])
        assert ret_auth == CodigoSaidaCli.ERRO_AUTENTICACAO
        payload = json.loads(capsys.readouterr().out.strip())
        assert payload["status"] == "ERRO_AUTENTICACAO"
        assert payload["exit_code"] == 6
