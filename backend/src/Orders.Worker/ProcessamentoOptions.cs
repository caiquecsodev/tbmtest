using System.ComponentModel.DataAnnotations;

namespace Orders.Worker;

/// <summary>Configuração do worker, lida da seção "Processamento" (ou das variáveis Processamento__*).</summary>
public sealed class ProcessamentoOptions
{
    public const string SectionName = "Processamento";

    /// <summary>Quanto tempo o pedido fica em Processando antes de ir para Finalizado.</summary>
    [Range(typeof(TimeSpan), "00:00:00", "00:10:00")]
    public TimeSpan TempoProcessamento { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Quantos pedidos o worker processa ao mesmo tempo.</summary>
    [Range(1, 64)]
    public ushort Concorrencia { get; init; } = 8;

    /// <summary>Intervalo entre as consultas ao outbox.</summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "00:01:00")]
    public TimeSpan IntervaloOutbox { get; init; } = TimeSpan.FromMilliseconds(500);
}
