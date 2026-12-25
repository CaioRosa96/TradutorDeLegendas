using System.Text.Json;
using Tdl.Domain.Glossary;

namespace Tdl.Domain.Tests;

public sealed class EscudoGlossarioGoldenTests
{
    public sealed record VetorGolden(
        string Nome,
        string Tipo,
        Dictionary<string, string> Mapa,
        string Entrada,
        string Mascarado,
        Dictionary<string, string> Tokens,
        string Restaurado);

    public static TheoryData<VetorGolden> ObterVetores()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "GoldenData", "glossario_shield_golden.json");
        var json = File.ReadAllText(path);
        var itens = JsonSerializer.Deserialize<List<VetorGolden>>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        }) ?? throw new InvalidOperationException("Falha ao carregar glossario_shield_golden.json");

        var data = new TheoryData<VetorGolden>();
        foreach (var item in itens)
            data.Add(item);
        return data;
    }

    [Theory]
    [MemberData(nameof(ObterVetores))]
    public void Escudo_DeveReproduzirExatamenteGoldenV214(VetorGolden vetor)
    {
        var escudo = new EscudoGlossario(vetor.Mapa);

        if (vetor.Tipo == "roundtrip")
        {
            var (mascarado, tokens) = escudo.ApplyShield(vetor.Entrada);
            Assert.Equal(vetor.Mascarado, mascarado);
            Assert.Equal(vetor.Tokens.Count, tokens.Count);
            foreach (var (k, v) in vetor.Tokens)
            {
                Assert.True(tokens.TryGetValue(k, out var atual), $"[{vetor.Nome}] Token ausente: {k}");
                Assert.Equal(v, atual);
            }

            var restaurado = escudo.RemoveShield(mascarado, tokens);
            Assert.Equal(vetor.Restaurado, restaurado);
        }
        else
        {
            var restaurado = escudo.RemoveShield(vetor.Entrada, vetor.Tokens);
            Assert.Equal(vetor.Restaurado, restaurado);
        }
    }

    [Fact]
    public void Proteger_RetornaLinhaProtegidaImutavel()
    {
        var escudo = new EscudoGlossario(new Dictionary<string, string> { ["Goku"] = "Goku" });
        var payload = escudo.Proteger("Olá Goku!", idLinha: 42);

        Assert.Equal(42, payload.IdLinha);
        Assert.True(payload.PossuiTokens);
        Assert.Equal("Olá Goku!", payload.TextoOriginal);
        Assert.Equal("Olá Goku!", escudo.Restaurar(payload.TextoMascarado, payload));
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)payload.MapaTokens).Add("X", "Y"));
    }
}
