using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Orders.Infrastructure.HealthChecks;

public static class HealthEndpoints
{
    /// <summary>Tag das verificações que dependem de serviços externos (banco, fila).</summary>
    public const string ReadyTag = "ready";

    // Encoder que mantém acentos legíveis (sem í no lugar de "í").
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    /// <summary>
    /// /health/live: o processo está de pé (não consulta dependências).
    /// /health/ready: o serviço consegue falar com o PostgreSQL e o RabbitMQ.
    /// Ambos respondem 200 quando saudáveis e 503 quando não.
    /// </summary>
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = WriteResponseAsync,
        });

        endpoints.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(ReadyTag),
            ResponseWriter = WriteResponseAsync,
        });

        return endpoints;
    }

    // Resposta em JSON com o estado de cada dependência. Detalhes de exceção
    // ficam só nos logs, para não expor informação interna.
    private static Task WriteResponseAsync(HttpContext context, HealthReport report)
    {
        var body = new
        {
            status = report.Status.ToString(),
            duracaoMs = Math.Round(report.TotalDuration.TotalMilliseconds, 1),
            verificacoes = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => new
                {
                    status = entry.Value.Status.ToString(),
                    descricao = entry.Value.Description,
                    duracaoMs = Math.Round(entry.Value.Duration.TotalMilliseconds, 1),
                }),
        };

        return context.Response.WriteAsJsonAsync(body, JsonOptions);
    }
}
