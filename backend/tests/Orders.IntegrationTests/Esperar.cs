namespace Orders.IntegrationTests;

internal static class Esperar
{
    /// <summary>Repete a consulta até a condição valer ou o tempo acabar; devolve o último valor lido.</summary>
    public static async Task<T> AteQueAsync<T>(
        Func<Task<T>> consulta,
        Func<T, bool> condicao,
        TimeSpan? limite = null,
        string? descricao = null)
    {
        var prazo = DateTime.UtcNow + (limite ?? TimeSpan.FromSeconds(20));
        while (true)
        {
            var valor = await consulta();
            if (condicao(valor))
            {
                return valor;
            }

            if (DateTime.UtcNow > prazo)
            {
                throw new TimeoutException($"Tempo esgotado esperando: {descricao ?? "condição"}. Último valor: {valor}");
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }
}
