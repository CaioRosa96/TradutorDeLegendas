"""Testes unitários puros (sem Tkinter) para WhisperGpuPresenter."""
from __future__ import annotations

from tradutor.transcritores.hardware_gpu import InfoGPU
from tradutor.transcritores.repositorio_runtime_gpu import ExcecaoRuntimeGpuNaoPublicado
from tradutor.ui.whisper_gpu_presenter import WhisperGpuPresenter


def test_presenter_cpu_forcado_e_gpu_ausente():
    """Modo cpu e GPU ausente ocultam botão de download e mantêm estado CPU claro."""
    gpu_ok = InfoGPU(
        disponivel=True,
        fabricante="nvidia",
        nome="NVIDIA GeForce GTX 960",
        vram_total_mb=2048,
        vram_livre_mb=1033,
        suporta_vulkan=True,
        suporta_cuda=True,
    )
    est_cpu = WhisperGpuPresenter.avaliar("small", "cpu", gpu_ok, runtime_instalado=True)
    assert est_cpu.chave_status == "lbl_gpu_status_cpu_forcado"
    assert est_cpu.exibir_botao_runtime is False
    assert est_cpu.pronto_para_gpu is False

    gpu_off = InfoGPU(disponivel=False, fabricante="desconhecido", nome="", vram_total_mb=0, vram_livre_mb=0)
    est_off = WhisperGpuPresenter.avaliar("small", "auto", gpu_off, runtime_instalado=False)
    assert est_off.chave_status == "lbl_gpu_status_ausente"
    assert est_off.exibir_botao_runtime is False


def test_presenter_vram_insuficiente_vs_falta_runtime_vs_pronto():
    """Valida estados da GTX 960 para medium (insuficiente) e small (falta runtime / pronto)."""
    gtx960 = InfoGPU(
        disponivel=True,
        fabricante="nvidia",
        nome="NVIDIA GeForce GTX 960",
        vram_total_mb=2048,
        vram_livre_mb=1033,
        suporta_vulkan=True,
        suporta_cuda=True,
    )

    est_med = WhisperGpuPresenter.avaliar("medium", "auto", gtx960, runtime_instalado=False)
    assert est_med.chave_status == "lbl_gpu_status_vram_insuf"
    assert est_med.args_status == ("NVIDIA GeForce GTX 960", 1033, "MEDIUM", 2100)
    assert est_med.token_cor == "destaque_vermelho"
    assert est_med.exibir_botao_runtime is False

    est_falta_rt = WhisperGpuPresenter.avaliar("small", "auto", gtx960, runtime_instalado=False)
    assert est_falta_rt.chave_status == "lbl_gpu_status_falta_runtime"
    assert est_falta_rt.token_cor == "destaque_azul"
    assert est_falta_rt.exibir_botao_runtime is True
    assert est_falta_rt.pronto_para_gpu is False

    est_pronto = WhisperGpuPresenter.avaliar("small", "auto", gtx960, runtime_instalado=True)
    assert est_pronto.chave_status == "lbl_gpu_status_pronto"
    assert est_pronto.token_cor == "destaque_verde"
    assert est_pronto.exibir_botao_runtime is False
    assert est_pronto.pronto_para_gpu is True


def test_truncar_mensagem_respeita_fronteira_de_palavra_e_formata_erro_nao_publicado():
    """Evita corte no meio de palavra e mapeia ExcecaoRuntimeGpuNaoPublicado para chave localizada."""
    texto = "Pacote 'whisper-vulkan-win-x64.zip' ainda não publicado nas releases oficiais"
    resumo = WhisperGpuPresenter.truncar_mensagem(texto, limite=72)
    assert len(resumo) <= 72
    assert not resumo.endswith("nas releases o")
    assert resumo.endswith("...")
    assert "oficiais" not in resumo
    assert "releases" in resumo

    assert WhisperGpuPresenter.resolver_erro_download(ExcecaoRuntimeGpuNaoPublicado(texto)) == (
        "lbl_runtime_gpu_nao_publicado",
        (),
    )
    assert WhisperGpuPresenter.resolver_erro_download(RuntimeError("Falha de rede TLS")) == (
        "lbl_runtime_gpu_erro",
        ("Falha de rede TLS",),
    )
