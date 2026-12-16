namespace Orders.Domain;

/// <summary>
/// Remove acentos de letras latinas (á → a, ç → c). Mapa explícito porque o projeto roda em modo de
/// globalização invariante (InvariantGlobalization), em que string.Normalize(FormD) não decompõe acentos.
/// </summary>
public static class Acentos
{
    private static readonly Dictionary<char, char> Mapa = new[]
        {
            ("áàâãäå", 'a'), ("éèêë", 'e'), ("íìîï", 'i'), ("óòôõö", 'o'), ("úùûü", 'u'), ("ç", 'c'), ("ñ", 'n'), ("ýÿ", 'y'),
            ("ÁÀÂÃÄÅ", 'A'), ("ÉÈÊË", 'E'), ("ÍÌÎÏ", 'I'), ("ÓÒÔÕÖ", 'O'), ("ÚÙÛÜ", 'U'), ("Ç", 'C'), ("Ñ", 'N'), ("Ý", 'Y'),
        }
        .SelectMany(g => g.Item1.Select(c => (Com: c, Sem: g.Item2)))
        .ToDictionary(x => x.Com, x => x.Sem);

    public static string Remover(string texto) =>
        string.Concat(texto.Select(c => Mapa.TryGetValue(c, out var sem) ? sem : c));
}
