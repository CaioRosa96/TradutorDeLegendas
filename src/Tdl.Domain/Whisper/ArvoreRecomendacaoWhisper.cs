using System.Collections.Frozen;
using Tdl.Domain.Contracts;

namespace Tdl.Domain.Whisper;

/// <summary>
/// Árvore de decisão determinística e orçamento de VRAM por modelo Whisper.
/// </summary>
public static class ArvoreRecomendacaoWhisper
{
    public static readonly FrozenDictionary<string, int> OrcamentoVramMb =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["tiny"] = 380,
            ["small"] = 900,
            ["medium"] = 2100,
            ["large-v3"] = 3800,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static readonly FrozenSet<string> IdiomasComplexos =
        new[] { "und", "auto", "jpn", "ja", "chi", "zho", "zh", "zh-cn", "kor", "ko", "rus", "ru" }
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static int ObterOrcamentoVramMb(string? modeloId) =>
        OrcamentoVramMb.TryGetValue((modeloId ?? string.Empty).Trim(), out var mb) ? mb : 2100;

    public static (bool Cabe, string Motivo) CabeNaVram(string? modeloId, InfoGpu infoGpu)
    {
        if (!infoGpu.Disponivel)
            return (false, "diag_gpu_nao_detectada");
        if (!infoGpu.SuportaVulkan && !infoGpu.SuportaCuda)
            return (false, "diag_gpu_sem_backend");
        var custoMb = ObterOrcamentoVramMb(modeloId);
        return infoGpu.VramLivreMb < custoMb
            ? (false, "diag_gpu_vram_insuficiente")
            : (true, "diag_gpu_offload_ok");
    }

    public static (string ModeloRecomendado, string? ModeloAlternativo, string ChaveMotivo) DecidirModeloPerfil(
        PerfilHardwareMidia perfil)
    {
        var (modeloRec, modeloAlt, chaveMotivo) = DecidirModeloBase(perfil);

        if (perfil.PodeUsarGpu && perfil.VramLivreMb > 0)
        {
            var custoMedium = OrcamentoVramMb["medium"];
            var custoSmall = OrcamentoVramMb["small"];
            if (modeloRec == "medium" && perfil.VramLivreMb < custoMedium && perfil.VramLivreMb >= custoSmall)
                return ("small", "medium", "diag_motivo_gpu_ajuste_vram");
        }

        return (modeloRec, modeloAlt, chaveMotivo);
    }

    private static (string, string?, string) DecidirModeloBase(PerfilHardwareMidia perfil)
    {
        if (perfil.RamLivreGb < 2.2)
            return ("tiny", "small", "diag_motivo_ram_baixa");

        var idiomaComplexo = IdiomasComplexos.Contains(perfil.IdiomaAudio);
        var videoLongo = perfil.DuracaoSegundos >= 900.0;
        var videoCurto = perfil.DuracaoSegundos > 0.0 && perfil.DuracaoSegundos <= 180.0;

        if (!perfil.PossuiFundoMusical && !idiomaComplexo && videoLongo && perfil.CanaisAudio <= 2)
            return ("tiny", "small", "diag_motivo_voz_limpa_longo");

        if ((perfil.CanaisAudio >= 6 || perfil.ProporcaoSilencio < 0.04) && videoCurto && perfil.RamLivreGb >= 6.0)
            return ("medium", "small", "diag_motivo_fundo_denso_curto");

        if (perfil.PossuiFundoMusical || idiomaComplexo || perfil.CanaisAudio > 2)
        {
            var alternativa = perfil.RamLivreGb >= 4.0 ? "medium" : "tiny";
            return ("small", alternativa, "diag_motivo_musica_ou_und");
        }

        return ("small", "tiny", "diag_motivo_equilibrio_padrao");
    }
}
