
namespace Orders.Domain;

/// <summary>
/// Regras do nome do cliente: nome e sobrenome, só letras, sem sequências sem sentido
/// ("aaaa kkk"). É uma checagem de plausibilidade, não de identidade: o nome não identifica
/// o cliente, e um nome inventado que pareça real ("Fulano Tal") passa.
/// </summary>
public static class NomeCliente
{
    private static readonly HashSet<string> Particulas = ["da", "das", "de", "di", "do", "dos", "du", "e"];
    private const string Vogais = "aeiouy";

    /// <summary>
    /// Tira espaços extras e, se o nome veio todo em minúsculas ou todo em maiúsculas, ajusta
    /// as iniciais ("joão da silva" → "João da Silva"). Nomes já com maiúsculas e minúsculas
    /// misturadas ficam como foram digitados ("McDonald").
    /// </summary>
    public static string Normalizar(string nome)
    {
        var partes = nome.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var junto = string.Join(' ', partes);
        if (junto != junto.ToLowerInvariant() && junto != junto.ToUpperInvariant())
        {
            return junto;
        }

        return string.Join(' ', partes.Select((parte, i) =>
            i > 0 && Particulas.Contains(parte.ToLowerInvariant()) ? parte.ToLowerInvariant() : Capitalizar(parte)));
    }

    /// <summary>Mensagem de erro, ou null quando o nome é aceitável.</summary>
    public static string? Validar(string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome))
        {
            return "O nome do cliente é obrigatório.";
        }

        var normalizado = Normalizar(nome);
        if (normalizado.Length > Order.TamanhoMaximoTexto)
        {
            return $"O nome do cliente deve ter no máximo {Order.TamanhoMaximoTexto} caracteres.";
        }

        if (!normalizado.All(c => char.IsLetter(c) || c is ' ' or '-' or '\'' or '’'))
        {
            return "Use só letras no nome, sem números ou símbolos.";
        }

        var partes = normalizado.Split(' ');
        if (partes.Length < 2)
        {
            return "Informe nome e sobrenome.";
        }

        if (Letras(partes[0]).Length < 2 || Letras(partes[^1]).Length < 2)
        {
            return "Nome e sobrenome devem ter pelo menos 2 letras cada.";
        }

        var semAcento = SemAcento(normalizado.ToLowerInvariant());
        var letraRepetida = Enumerable.Range(2, Math.Max(0, semAcento.Length - 2))
            .Any(i => char.IsLetter(semAcento[i]) && semAcento[i] == semAcento[i - 1] && semAcento[i] == semAcento[i - 2]);
        var palavraSemVogal = semAcento.Split(' ')
            .Any(p => Letras(p).Length >= 2 && !p.Any(c => Vogais.Contains(c)));
        if (letraRepetida || palavraSemVogal)
        {
            return "Esse nome não parece válido. Confira o que foi digitado.";
        }

        return null;
    }

    private static string Capitalizar(string parte)
    {
        var letras = parte.ToLowerInvariant().ToCharArray();
        for (var i = 0; i < letras.Length; i++)
        {
            // Inicial e cada parte de nomes compostos: Ana-Maria, D'Ávila.
            if (i == 0 || letras[i - 1] is '-' or '\'' or '’')
            {
                letras[i] = char.ToUpperInvariant(letras[i]);
            }
        }

        return new string(letras);
    }

    private static string Letras(string parte) => new(parte.Where(char.IsLetter).ToArray());

    private static string SemAcento(string texto) => Acentos.Remover(texto);
}
