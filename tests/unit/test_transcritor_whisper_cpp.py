"""Testes unitários offline para MotorWhisperCpp, FabricaTranscritores, ProcessadorMkv e CLI."""
from __future__ import annotations

import os
import subprocess
from types import SimpleNamespace

import pytest

from tradutor.cli import construir_parser, _executar_pipeline_cli
from tradutor.config import GerenciadorConfig
from tradutor.config_usuario import PreferenciasUsuario
from tradutor.contratos import ConfiguracaoPipeline
from tradutor.estrategias.processador_mkv import ProcessadorMkv
from tradutor.manipulador_mkv import ManipuladorMkv
from tradutor.transcritores import (
    DetectorHardwareGPU,
    ExcecaoErroRuntimeGpu,
    FabricaTranscritores,
    InfoGPU,
    ITranscritor,
    MotorWhisperCpp,
    MotorWhisperfile,
    ResultadoTranscricao,
    TranscritorResiliente,
)
from tradutor.transcritores.repositorio_modelos import RepositorioModelosWhisper
from tradutor.transcritores.repositorio_runtime_gpu import RepositorioRuntimeGpu


def test_motor_whisper_cpp_monta_comando_com_cwd_e_create_no_window(tmp_path, mocker):
    """Executa whisper-cli.exe com cwd na pasta das DLLs e gera ResultadoTranscricao."""
    pasta_rt = tmp_path / "bin" / "gpu-vulkan"
    pasta_rt.mkdir(parents=True)
    exe = pasta_rt / "whisper-cli.exe"
    exe.write_bytes(b"exe")
    peso = tmp_path / "bin" / "ggml-small.bin"
    peso.write_bytes(b"bin" * 512)
    audio = tmp_path / "ep_audio.wav"
    audio.write_bytes(b"wav")
    srt = tmp_path / "ep_audio.wav.srt"
    srt.write_text("1\n00:00:00,000 --> 00:00:01,000\nOi\n", encoding="utf-8")

    mock_run = mocker.patch(
        "subprocess.run",
        return_value=SimpleNamespace(returncode=0, stdout="ok", stderr=""),
    )

    motor = MotorWhisperCpp(caminho_executavel=str(exe), caminho_modelo_ggml=str(peso), id_modelo="small")
    res = motor.transcrever(str(audio), idioma="jpn")

    assert isinstance(motor, ITranscritor)
    assert res.caminho_srt == str(srt)
    assert res.idioma_detectado == "ja"
    cmd = mock_run.call_args[0][0]
    kwargs = mock_run.call_args[1]
    assert cmd == [str(exe.resolve()), "-m", str(peso.resolve()), "-f", str(audio.resolve()), "-osrt", "-l", "ja", "-mc", "0"]
    assert kwargs["cwd"] == str(pasta_rt.resolve())
    if os.name == "nt":
        assert kwargs["creationflags"] == subprocess.CREATE_NO_WINDOW


def test_transcritor_resiliente_faz_fallback_cpu_em_erro_gpu_mas_propaga_cancelamento(tmp_path):
    """Aciona fallback CPU em ExcecaoErroRuntimeGpu e propaga cancelamento do usuário imediatamente."""
    audio = tmp_path / "a.wav"
    audio.write_bytes(b"wav")
    esperado_cpu = ResultadoTranscricao(caminho_srt="cpu.srt", idioma_detectado="pt", duracao_segundos=3.0)

    class _FakeGpu(ITranscritor):
        def esta_disponivel(self) -> bool:
            return True

        def transcrever(self, caminho_audio, idioma="auto", cancelado_cb=None):
            raise ExcecaoErroRuntimeGpu("VRAM insuficiente em tempo de execução")

    class _FakeCpu(ITranscritor):
        def esta_disponivel(self) -> bool:
            return True

        def transcrever(self, caminho_audio, idioma="auto", cancelado_cb=None):
            return esperado_cpu

    logs = []
    resiliente = TranscritorResiliente(_FakeGpu(), _FakeCpu(), log_cb=logs.append)
    assert resiliente.transcrever(str(audio), idioma="por") == esperado_cpu
    assert any("fallback" in m.lower() for m in logs)

    class _FakeCancel(ITranscritor):
        def esta_disponivel(self) -> bool:
            return True

        def transcrever(self, caminho_audio, idioma="auto", cancelado_cb=None):
            raise RuntimeError("Transcrição via Whisper GPU cancelada pelo usuário.")

    nao_deve_rodar = TranscritorResiliente(_FakeCancel(), _FakeCpu())
    with pytest.raises(RuntimeError, match="cancelada"):
        nao_deve_rodar.transcrever(str(audio), cancelado_cb=lambda: True)


def test_fabrica_transcritores_seleciona_gpu_ou_cpu(tmp_path, mocker):
    """FabricaTranscritores retorna TranscritorResiliente quando apto e MotorWhisperfile quando CPU/sem VRAM."""
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_EXECUCAO", str(tmp_path))
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_RECURSOS", str(tmp_path))

    bin_dir = tmp_path / "bin"
    vk_dir = bin_dir / "gpu-vulkan"
    vk_dir.mkdir(parents=True)
    (vk_dir / "whisper-cli.exe").write_bytes(b"exe")
    (vk_dir / "ggml-vulkan.dll").write_bytes(b"dll")
    (bin_dir / "ggml-small.bin").write_bytes(b"w" * 2048)
    (bin_dir / "whisper-small.exe").write_bytes(b"w" * 2048)

    gpu_ok = InfoGPU(
        disponivel=True,
        fabricante="nvidia",
        nome="NVIDIA GeForce GTX 960",
        vram_total_mb=2048,
        vram_livre_mb=1033,
        suporta_vulkan=True,
        suporta_cuda=True,
    )
    mocker.patch.object(DetectorHardwareGPU, "detectar", return_value=gpu_ok)

    motor_auto = FabricaTranscritores.criar(id_modelo="small", aceleracao="auto")
    assert isinstance(motor_auto, TranscritorResiliente)

    motor_cpu = FabricaTranscritores.criar(id_modelo="small", aceleracao="cpu")
    assert isinstance(motor_cpu, MotorWhisperfile)

    motor_grande = FabricaTranscritores.criar(id_modelo="medium", aceleracao="auto")
    assert isinstance(motor_grande, MotorWhisperfile)


def test_processador_mkv_usa_config_aceleracao_whisper(tmp_path, mocker):
    """ProcessadorMkv repassa modelo, aceleracao_whisper e baixar_runtime_gpu da ConfiguracaoPipeline."""
    mocker.patch.object(GerenciadorConfig, "check_dependencies", return_value=True)
    mocker.patch.object(ManipuladorMkv, "extrair_legenda", side_effect=ValueError("sem legenda"))

    audio = tmp_path / "video_ORIGINAL_AUDIO.wav"
    audio.write_bytes(b"wav")
    srt = tmp_path / "video_ORIGINAL_AUDIO.wav.srt"
    srt.write_text("1\n00:00:01,000 --> 00:00:02,000\nTeste\n", encoding="utf-8")
    mocker.patch.object(ManipuladorMkv, "extrair_audio", return_value=(str(audio), "jpn"))

    fake_motor = mocker.MagicMock(spec=ITranscritor)
    fake_motor.esta_disponivel.return_value = True
    fake_motor.transcrever.return_value = ResultadoTranscricao(caminho_srt=str(srt), idioma_detectado="ja", duracao_segundos=1.2)
    mock_criar = mocker.patch.object(FabricaTranscritores, "criar", return_value=fake_motor)

    cfg = ConfiguracaoPipeline(
        habilitar_whisper=True,
        modelo_whisper_padrao="small",
        aceleracao_whisper="gpu",
        baixar_runtime_gpu=True,
    )
    proc = ProcessadorMkv(
        log_cb=lambda _m: None,
        progress_cb=lambda _c, _t: None,
        ask_overwrite_cb=lambda _f: True,
        is_running_cb=lambda: True,
        config=cfg,
    )
    arq, idioma = proc.prepare(str(tmp_path / "video.mkv"), "jpn")
    assert idioma == "jpn"
    assert arq == str(tmp_path / "video_ORIGINAL.srt")
    mock_criar.assert_called_once()
    kwargs = mock_criar.call_args[1]
    assert kwargs["id_modelo"] == "small"
    assert kwargs["aceleracao"] == "gpu"
    assert kwargs["baixar_runtime_gpu"] is True


def test_cli_flags_whisper_device_e_download_runtime(tmp_path, mocker):
    """CLI aceita --whisper-device e --download-gpu-runtime e propaga em ConfiguracaoPipeline sem mutar prefs."""
    parser = construir_parser()
    args = parser.parse_args(
        ["-i", "ep.mkv", "--enable-whisper", "--whisper-device", "gpu", "--download-gpu-runtime"]
    )
    assert args.whisper_device == "gpu"
    assert args.download_gpu_runtime is True

    fake_proc = mocker.MagicMock()
    fake_proc.process.return_value = True
    fake_proc.ultimos_caminhos_saida = {"video": "ep_PT.mkv", "legenda": None}
    fake_proc.ultimo_idioma_detectado = "ja"
    fake_proc._transcrito_por_ia = True
    mock_factory = mocker.patch("tradutor.cli.FabricaProcessadores.get_processor", return_value=fake_proc)

    res = _executar_pipeline_cli(str(tmp_path / "ep.mkv"), True, "ja", "pt", args, 0, 0.0, lambda _m: None)
    assert res.exit_code == 0
    cfg_passado = mock_factory.call_args[1]["config"]
    assert cfg_passado.aceleracao_whisper == "gpu"
    assert cfg_passado.baixar_runtime_gpu is True
