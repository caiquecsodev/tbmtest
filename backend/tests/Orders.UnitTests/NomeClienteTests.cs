using Orders.Domain;

namespace Orders.UnitTests;

public class NomeClienteTests
{
    [Theory]
    [InlineData("Maria Silva")]
    [InlineData("João da Silva")]
    [InlineData("Ana-Maria D'Ávila")]
    [InlineData("José dos Santos e Souza")]
    [InlineData("Li Wu")]
    [InlineData("Lyz Ng'Oma")]
    [InlineData("Glauber Rocha")]
    [InlineData("Zé Lú")]
    [InlineData("Jô Soares")]
    public void NomesReais_SaoAceitos(string nome)
    {
        Assert.Null(NomeCliente.Validar(nome));
    }

    [Theory]
    [InlineData(null, "obrigatório")]
    [InlineData("   ", "obrigatório")]
    [InlineData("Maria", "nome e sobrenome")]
    [InlineData("aaaa kkk", "não parece válido")]
    [InlineData("Maaaria Silva", "não parece válido")]
    [InlineData("Sdfg Hjkl", "não parece válido")]
    [InlineData("Maria 123", "só letras")]
    [InlineData("Maria @Silva", "só letras")]
    [InlineData("M Silva", "pelo menos 2 letras")]
    public void NomesSemSentido_SaoRecusados(string? nome, string trechoDoErro)
    {
        var erro = NomeCliente.Validar(nome);

        Assert.NotNull(erro);
        Assert.Contains(trechoDoErro, erro, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("  maria   silva ", "Maria Silva")]
    [InlineData("JOÃO DA SILVA", "João da Silva")]
    [InlineData("ana-maria d'ávila", "Ana-Maria D'Ávila")]
    [InlineData("Ronald McDonald", "Ronald McDonald")]
    public void Normalizar_AjustaEspacosEIniciais(string digitado, string esperado)
    {
        Assert.Equal(esperado, NomeCliente.Normalizar(digitado));
    }
}
