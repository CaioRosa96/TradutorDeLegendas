using System.Text;

namespace Tdl.Domain.Text;

/// <summary>
/// Particiona textos extensos respeitando orçamento máximo de caracteres e hierarquia de delimitadores.
/// </summary>
public sealed class ParticionadorTexto
{
    public static readonly string[] DelimitadoresPadrao =
    [
        "\r\n\r\n",
        "\n\n",
        "\r\n",
        "\n",
        ". ",
        "! ",
        "? ",
        "; ",
        " ",
        "",
    ];

    public int LimiteCaracteres { get; }

    public IReadOnlyList<string> Delimitadores => DelimitadoresPadrao;

    public ParticionadorTexto(int limiteCaracteres = 3500)
    {
        LimiteCaracteres = Math.Max(1, limiteCaracteres);
    }

    public List<string> Particionar(string texto)
    {
        if (string.IsNullOrEmpty(texto))
            return [];
        if (texto.Length <= LimiteCaracteres)
            return [texto];

        var unidades = DividirEmUnidades(texto, 0);
        return AgruparEmBlocos(unidades);
    }

    public string RecomporTexto(
        string textoOriginal,
        IReadOnlyList<string> blocosOriginais,
        IReadOnlyList<string> blocosTraduzidos)
    {
        var pos = 0;
        var sb = new StringBuilder(textoOriginal.Length);
        var count = Math.Min(blocosOriginais.Count, blocosTraduzidos.Count);

        for (var i = 0; i < count; i++)
        {
            var orig = blocosOriginais[i];
            var trad = blocosTraduzidos[i];
            var idx = textoOriginal.IndexOf(orig, pos, StringComparison.Ordinal);
            if (idx != -1)
            {
                sb.Append(textoOriginal, pos, idx - pos);
                sb.Append(trad);
                pos = idx + orig.Length;
            }
            else
            {
                sb.Append(trad);
            }
        }

        sb.Append(textoOriginal, pos, textoOriginal.Length - pos);
        return sb.ToString();
    }

    private List<(string Unidade, string Delimitador)> DividirEmUnidades(string trecho, int nivel)
    {
        if (string.IsNullOrEmpty(trecho))
            return [];
        if (trecho.Length <= LimiteCaracteres || nivel >= DelimitadoresPadrao.Length)
            return trecho.Length > LimiteCaracteres ? FatiarPorLimite(trecho) : [(trecho, string.Empty)];

        var sep = DelimitadoresPadrao[nivel];
        if (sep.Length == 0)
            return FatiarPorLimite(trecho);

        var partes = trecho.Split(sep, StringSplitOptions.None);
        if (partes.Length == 1)
            return DividirEmUnidades(trecho, nivel + 1);

        var unidades = new List<(string, string)>(partes.Length);
        var pontuacaoEmbutida = sep.Length == 2 && ".!?;".Contains(sep[0], StringComparison.Ordinal) && sep[1] == ' ';

        for (var i = 0; i < partes.Length; i++)
        {
            var temProximo = i < partes.Length - 1;
            var parte = partes[i];
            string parteEfetiva;
            string delimitador;
            if (temProximo && pontuacaoEmbutida && parte.Length > 0)
            {
                parteEfetiva = parte + sep[0];
                delimitador = sep[1..];
            }
            else
            {
                parteEfetiva = parte;
                delimitador = temProximo ? sep : string.Empty;
            }

            IncorporarParte(unidades, parteEfetiva, delimitador, nivel);
        }

        return unidades;
    }

    private void IncorporarParte(
        List<(string Unidade, string Delimitador)> unidades,
        string parteEfetiva,
        string delimitador,
        int nivel)
    {
        if (parteEfetiva.Length <= LimiteCaracteres)
        {
            if (parteEfetiva.Length > 0)
            {
                unidades.Add((parteEfetiva, delimitador));
            }
            else if (delimitador.Length > 0)
            {
                if (unidades.Count > 0)
                {
                    var (uAnt, dAnt) = unidades[^1];
                    unidades[^1] = (uAnt, dAnt + delimitador);
                }
                else
                {
                    unidades.Add((string.Empty, delimitador));
                }
            }
            return;
        }

        var sub = DividirEmUnidades(parteEfetiva, nivel + 1);
        if (sub.Count > 0 && delimitador.Length > 0)
        {
            var (uUlt, dUlt) = sub[^1];
            sub[^1] = (uUlt, dUlt + delimitador);
        }
        unidades.AddRange(sub);
    }

    private List<(string Unidade, string Delimitador)> FatiarPorLimite(string trecho)
    {
        var lista = new List<(string, string)>();
        for (var i = 0; i < trecho.Length; i += LimiteCaracteres)
        {
            var len = Math.Min(LimiteCaracteres, trecho.Length - i);
            lista.Add((trecho.Substring(i, len), string.Empty));
        }
        return lista;
    }

    private List<string> AgruparEmBlocos(List<(string Unidade, string Delimitador)> unidades)
    {
        var blocos = new List<string>();
        var curTexto = string.Empty;
        var dAnterior = string.Empty;

        foreach (var (u, d) in unidades)
        {
            var candidato = curTexto.Length == 0 ? u : curTexto + dAnterior + u;
            if (candidato.Length <= LimiteCaracteres)
            {
                curTexto = candidato;
                dAnterior = d;
            }
            else
            {
                if (curTexto.Length > 0)
                    blocos.Add(curTexto);
                curTexto = u;
                dAnterior = d;
            }
        }

        if (curTexto.Length > 0)
            blocos.Add(curTexto);

        return blocos;
    }
}
