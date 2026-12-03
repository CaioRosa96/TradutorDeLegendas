"""Pacote de motores opcionais de transcrição de áudio (ASR) para geração de legendas."""

from .base import ITranscritor, ResultadoTranscricao, StatusWhisper
from .fabrica import FabricaTranscritores, TranscritorResiliente
from .hardware_gpu import DetectorHardwareGPU, InfoGPU
from .recomendador import DiagnosticoAudioWhisper, RecomendadorModeloWhisper
from .repositorio_runtime_gpu import ExcecaoRuntimeGpuNaoPublicado, RepositorioRuntimeGpu
from .whisper_cpp import ExcecaoErroRuntimeGpu, MotorWhisperCpp
from .whisperfile import MotorWhisperfile

__all__ = [
    "ITranscritor",
    "StatusWhisper",
    "ResultadoTranscricao",
    "InfoGPU",
    "DetectorHardwareGPU",
    "ExcecaoRuntimeGpuNaoPublicado",
    "RepositorioRuntimeGpu",
    "MotorWhisperfile",
    "MotorWhisperCpp",
    "ExcecaoErroRuntimeGpu",
    "TranscritorResiliente",
    "FabricaTranscritores",
    "DiagnosticoAudioWhisper",
    "RecomendadorModeloWhisper",
]
