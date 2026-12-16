using System.ComponentModel.DataAnnotations;

namespace Orders.Worker;

/// <summary>Configuração do worker, lida da seção "Processamento" (ou das variáveis Processamento__*).</summary>
public sealed class ProcessamentoOptions
{
    public const string SectionName = "Processamento";

    /// <summary>Quanto tempo o pedido fica em Processando antes de ir para Finalizado.</summary>
    [Range(typeof(TimeSpan), "00:00:00", "00:10:00")]
    public TimeSpan TempoProcessamento { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Quantas vezes o worker tenta de novo depois da primeira falha.</summary>
    [Range(0, 10)]
    public int MaxRetentativas { get; init; } = 3;

    /// <summary>Quantos pedidos o worker processa ao mesmo tempo.</summary>
    [Range(1, 64)]
    public ushort Concorrencia { get; init; } = 8;

    /// <summary>Intervalo entre as consultas ao outbox.</summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "00:01:00")]
    public TimeSpan IntervaloOutbox { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Para demonstrar retry, DLQ e o status Falhou: pedidos deste produto sempre falham
    /// ao processar. Vazio (padrão) desliga a simulação.
    /// </summary>
    public string? ProdutoQueFalha { get; init; }
}
