using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Orders.Infrastructure.Observability;

/// <summary>
/// Tracing com OpenTelemetry, exportado por OTLP (para o Jaeger, no Docker Compose).
///
/// Um pedido vira um único trace, do POST /orders até o Finalizado: a API grava o
/// traceparent do request no outbox, o worker o usa como pai do span de publicação e o leva
/// nos cabeçalhos da mensagem até o consumidor (e às novas tentativas).
/// </summary>
public static class Telemetria
{
    /// <summary>Spans de mensageria (publicar e processar), criados pelo nosso código.</summary>
    public const string NomeFonte = "Orders.Messaging";

    public static readonly ActivitySource Fonte = new(NomeFonte);

    /// <summary>Cabeçalho W3C Trace Context levado nas mensagens do RabbitMQ.</summary>
    public const string HeaderTraceParent = "traceparent";

    /// <summary>
    /// Liga o tracing só se OTEL_EXPORTER_OTLP_ENDPOINT estiver definido (no Compose, aponta
    /// para o Jaeger). Sem ele, nada é coletado e a aplicação roda igual.
    /// </summary>
    public static IServiceCollection AddObservabilidade(
        this IServiceCollection services,
        IConfiguration configuration,
        string nomeServico)
    {
        if (string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            return services;
        }

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(nomeServico))
            .WithTracing(tracing => tracing
                .SetSampler(new ParentBasedSampler(new SemConsultasSoltasSampler()))
                .AddAspNetCoreInstrumentation(options => options.Filter = IgnorarRotasDeInfra)
                .AddSource(NomeFonte)
                .AddSource("Npgsql") // cada comando SQL vira um span filho
                .AddOtlpExporter());

        return services;
    }

    /// <summary>Health checks (a cada 10 s) e o stream SSE (aberto por minutos) só fariam ruído.</summary>
    private static bool IgnorarRotasDeInfra(HttpContext context) =>
        !context.Request.Path.StartsWithSegments("/health")
        && !context.Request.Path.StartsWithSegments("/orders/stream");

    /// <summary>
    /// Lê o traceparent de um pedido (gravado no outbox ou vindo da mensagem).
    /// Retorna default quando não há ou é inválido; o span então começa um trace novo.
    /// </summary>
    public static ActivityContext ContextoPai(string? traceParent) =>
        ActivityContext.TryParse(traceParent, traceState: null, out var contexto) ? contexto : default;

    /// <summary>
    /// Descarta spans de cliente sem pai: consultas ao banco feitas fora de um request ou de
    /// uma mensagem (polling do outbox, health checks, ping do LISTEN). Sem isso, o Jaeger
    /// ficaria cheio de traces de um SELECT só. Requests, publicações e processamentos
    /// continuam sendo registrados, e com eles as consultas que fazem.
    /// </summary>
    private sealed class SemConsultasSoltasSampler : Sampler
    {
        public override SamplingResult ShouldSample(in SamplingParameters parameters) =>
            parameters.Kind == ActivityKind.Client
                ? new SamplingResult(SamplingDecision.Drop)
                : new SamplingResult(SamplingDecision.RecordAndSample);
    }
}
