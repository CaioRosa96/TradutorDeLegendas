using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Tdl.Desktop.Audio;

/// <summary>
/// Sintetizador em memória de feedback sonoro suave (Do5 -> Mi5/Sol5) em WAV PCM 16-bit mono.
/// </summary>
public static partial class SintetizadorSomWav
{
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;
    private const uint MbIconAsterisk = 0x00000040;

    private static byte[]? _wavCache;

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool PlaySoundW(byte* pszSound, nint hmod, uint fdwSound);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint uType);

    public static byte[] GerarWavAcordeConclusao(int taxaAmostragem = 22050)
    {
        if (_wavCache is not null && taxaAmostragem == 22050)
            return _wavCache;

        var segmentos = new (double Duracao, double[] Frequencias)[]
        {
            (0.09, [523.25]),
            (0.15, [659.25, 783.99]),
        };

        const double amplitudeMax = 0.22 * 32767.0;
        var amostras = new List<short>(capacity: (int)(taxaAmostragem * 0.25));

        foreach (var (duracao, frequencias) in segmentos)
        {
            var totalFrames = (int)(taxaAmostragem * duracao);
            var fadeFrames = Math.Max(1, (int)(totalFrames * 0.18));

            for (var i = 0; i < totalFrames; i++)
            {
                var t = (double)i / taxaAmostragem;
                double soma = 0.0;
                foreach (var freq in frequencias)
                    soma += Math.Sin(2.0 * Math.PI * freq * t);

                var sinal = soma / frequencias.Length;
                double envelope;
                if (i < fadeFrames)
                    envelope = (double)i / fadeFrames;
                else if (i > totalFrames - fadeFrames)
                    envelope = Math.Max(0.0, (double)(totalFrames - i) / fadeFrames);
                else
                    envelope = 1.0;

                var decaimento = Math.Exp(-3.0 * ((double)i / Math.Max(1, totalFrames)));
                var valor = (int)Math.Clamp(sinal * amplitudeMax * envelope * decaimento, -32767.0, 32767.0);
                amostras.Add((short)valor);
            }
        }

        var dataBytes = amostras.Count * 2;
        var wav = new byte[44 + dataBytes];
        var span = wav.AsSpan();

        // Cabeçalho RIFF/WAVE PCM 16-bit mono
        span[0] = (byte)'R'; span[1] = (byte)'I'; span[2] = (byte)'F'; span[3] = (byte)'F';
        BinaryPrimitives.WriteInt32LittleEndian(span[4..8], 36 + dataBytes);
        span[8] = (byte)'W'; span[9] = (byte)'A'; span[10] = (byte)'V'; span[11] = (byte)'E';

        // Subchunk fmt
        span[12] = (byte)'f'; span[13] = (byte)'m'; span[14] = (byte)'t'; span[15] = (byte)' ';
        BinaryPrimitives.WriteInt32LittleEndian(span[16..20], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..22], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(span[22..24], 1); // Mono
        BinaryPrimitives.WriteInt32LittleEndian(span[24..28], taxaAmostragem);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..32], taxaAmostragem * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..34], 2); // BlockAlign
        BinaryPrimitives.WriteInt16LittleEndian(span[34..36], 16); // BitsPerSample

        // Subchunk data
        span[36] = (byte)'d'; span[37] = (byte)'a'; span[38] = (byte)'t'; span[39] = (byte)'a';
        BinaryPrimitives.WriteInt32LittleEndian(span[40..44], dataBytes);

        for (var i = 0; i < amostras.Count; i++)
            BinaryPrimitives.WriteInt16LittleEndian(span[(44 + i * 2)..(46 + i * 2)], amostras[i]);

        if (taxaAmostragem == 22050)
            _wavCache = wav;

        return wav;
    }

    public static bool TocarSomConclusao()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            var wav = GerarWavAcordeConclusao();
            unsafe
            {
                fixed (byte* ptr = wav)
                {
                    if (PlaySoundW(ptr, nint.Zero, SndMemory | SndAsync | SndNoDefault))
                        return true;
                }
            }
        }
        catch (Exception)
        {
        }

        try
        {
            return MessageBeep(MbIconAsterisk);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
