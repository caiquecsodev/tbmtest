using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;

namespace Orders.Api.Ia;

/// <summary>
/// Assistente com o Claude (IA_PROVEDOR=anthropic). A pergunta vai junto com as funções de
/// <see cref="FerramentasPedidos"/>; o Claude escolhe quais chamar, a API as executa com EF Core
/// e devolve os resultados, e o Claude redige a resposta.
/// </summary>
public sealed class AssistenteClaude(
    AnthropicClient client,
    FerramentasPedidos ferramentas,
    ProvedorIa provedor,
    TimeProvider clock,
    IOptions<IaOptions> options,
    ILogger<AssistenteClaude> logger) : IAssistentePedidos
{
    private static readonly List<BetaToolUnion> Ferramentas = FerramentasPedidos.Definicoes
        .Select(d => (BetaToolUnion)new BetaTool
        {
            Name = d.Nome,
            Description = d.Descricao,
            InputSchema = new()
            {
                Properties = d.Parametros.ToDictionary(
                    p => p.Key, p => JsonSerializer.SerializeToElement(p.Value, FerramentasPedidos.Json)),
            },
        })
        .ToList();

    public async Task<RespostaIa> ResponderAsync(string pergunta, CancellationToken cancellationToken)
    {
        try
        {
            return await ConversarAsync(pergunta, cancellationToken);
        }
        catch (AnthropicRateLimitException ex)
        {
            throw new IaIndisponivelException("Limite de uso da API do Claude atingido.", limiteAtingido: true, ex);
        }
        catch (AnthropicApiException ex)
        {
            throw new IaIndisponivelException("Erro da API do Claude.", limiteAtingido: false, ex);
        }
    }

    private async Task<RespostaIa> ConversarAsync(string pergunta, CancellationToken cancellationToken)
    {
        var maxRodadas = options.Value.MaxRodadas;
        List<BetaMessageParam> mensagens = [new BetaUserMessageParam { Content = pergunta }];
        List<ConsultaFeita> consultas = [];

        for (var rodada = 0; rodada < maxRodadas; rodada++)
        {
            var resposta = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = provedor.Modelo,
                MaxTokens = 16000,
                // Se um classificador de segurança recusar a pergunta, o servidor tenta outro
                // modelo na mesma chamada, em vez de a resposta simplesmente parar.
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new Default(),
                OutputConfig = new BetaOutputConfig { Effort = Effort.Medium },
                System = PromptIa.Sistema(clock),
                Tools = Ferramentas,
                Messages = mensagens,
            }, cancellationToken);

            if (resposta.StopReason == "refusal")
            {
                return new RespostaIa("Não posso responder a essa pergunta. Tente perguntar sobre os pedidos da loja.", consultas);
            }

            if (resposta.StopReason != "tool_use")
            {
                var texto = string.Join("\n", resposta.Content
                    .Select(b => b.TryPickText(out var t) ? t.Text : null)
                    .Where(t => !string.IsNullOrWhiteSpace(t)));
                return new RespostaIa(texto.Trim(), consultas);
            }

            // Devolve a resposta do Claude como veio (thinking incluído, com assinatura) e
            // um tool_result para cada tool_use, todos na mesma mensagem.
            List<BetaContentBlockParam> eco = [];
            List<BetaContentBlockParam> resultados = [];
            foreach (var bloco in resposta.Content)
            {
                if (bloco.TryPickText(out var texto))
                {
                    eco.Add(new BetaTextBlockParam { Text = texto.Text });
                }
                else if (bloco.TryPickThinking(out var thinking))
                {
                    eco.Add(new BetaThinkingBlockParam { Thinking = thinking.Thinking, Signature = thinking.Signature });
                }
                else if (bloco.TryPickRedactedThinking(out var redacted))
                {
                    eco.Add(new BetaRedactedThinkingBlockParam { Data = redacted.Data });
                }
                else if (bloco.TryPickToolUse(out var toolUse))
                {
                    eco.Add(new BetaToolUseBlockParam { ID = toolUse.ID, Name = toolUse.Name, Input = toolUse.Input });
                    var (conteudo, erro) = await ferramentas.ExecutarParaLlmAsync(
                        toolUse.Name, toolUse.Input, consultas, cancellationToken);
                    if (erro) logger.LogInformation("Chamada inválida de {Ferramenta}: {Erro}", toolUse.Name, conteudo);
                    resultados.Add(new BetaToolResultBlockParam { ToolUseID = toolUse.ID, Content = conteudo, IsError = erro });
                }
            }

            mensagens.Add(new BetaAssistantMessageParam { Content = eco });
            mensagens.Add(new BetaUserMessageParam { Content = resultados });
        }

        logger.LogWarning("Pergunta sem resposta final depois de {Rodadas} rodadas: {Pergunta}", maxRodadas, pergunta);
        return new RespostaIa("Não consegui chegar a uma resposta. Tente reformular a pergunta.", consultas);
    }
}
