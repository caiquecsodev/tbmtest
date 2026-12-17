# PokeShop: Sistema de Gestão de Pedidos

Desafio técnico: criar, listar e acompanhar pedidos processados de forma assíncrona.
Ao criar um pedido, a API publica uma mensagem; um worker a consome e muda o status
de Pendente para Processando e, 5 segundos depois, para Finalizado.

> Fases 1 a 8 prontas: infraestrutura, pedidos, processamento assíncrono, frontend, tempo real,
> testes, tracing e módulo de IA.

## Como rodar

Pré-requisito: Docker com Docker Compose.

```bash
cp .env.example .env      # troque as senhas se quiser
docker compose up --build
```

| Serviço | Endereço | Acesso |
| --- | --- | --- |
| **Frontend (loja e pedidos)** | **http://localhost:3000** | — |
| API | http://localhost:5000/orders | — |
| Jaeger (traces) | http://localhost:16686 | — |
| pgAdmin (interface do banco) | http://localhost:5050 | servidor "Pedidos" já cadastrado; pede a senha do banco (`POSTGRES_PASSWORD`) |
| RabbitMQ (painel) | http://localhost:15672 | `RABBITMQ_USER` / `RABBITMQ_PASSWORD` |
| PostgreSQL | localhost:5432 | `POSTGRES_USER` / `POSTGRES_PASSWORD` |

As portas podem ser trocadas no `.env`. O módulo de IA é opcional e pode ser gratuito: para
ligá-lo, crie uma chave em https://console.groq.com/keys e preencha `IA_API_KEY` no `.env`
(veja [Módulo de IA](#módulo-de-ia)).

## API

| Método | Rota | O que faz |
| --- | --- | --- |
| POST | `/orders` | Cria o pedido (status Pendente) e devolve 201; o worker o processa em seguida |
| GET | `/orders` | Lista os pedidos, mais recentes primeiro |
| GET | `/orders/{id}` | Mostra um pedido (404 se não existir) |
| GET | `/orders/{id}/history` | Histórico de status, em ordem cronológica |
| GET | `/orders/stream` | Mudanças de status em tempo real (Server-Sent Events) |
| POST | `/ask` | Responde perguntas sobre os pedidos (módulo de IA) |
| GET | `/ask/status` | Diz se o módulo de IA está ligado |

```bash
curl -X POST http://localhost:5000/orders \
  -H "Content-Type: application/json" \
  -d '{"cliente": "Maria Silva", "produto": "Notebook", "valor": 3499.90}'
```

```json
{
  "id": "01a277a1-fb4a-777c-9c59-fa02b7f2da9c",
  "cliente": "Maria Silva",
  "produto": "Notebook",
  "valor": 3499.90,
  "status": "Pendente",
  "data_criacao": "2026-12-15T02:57:14.058595+00:00"
}
```

Dados inválidos respondem 400 no formato Problem Details, com o erro de cada campo:

```json
{
  "title": "Dados do pedido inválidos.",
  "status": 400,
  "errors": {
    "cliente": ["O nome do cliente é obrigatório."],
    "valor": ["O valor deve ser maior que zero."]
  }
}
```

Regras: `cliente` e `produto` obrigatórios (até 200 caracteres); `valor` maior que zero,
com até duas casas decimais. Mais exemplos em `backend/src/Orders.Api/Orders.Api.http`.

## Processamento assíncrono

```
API ──(1 transação: pedido + histórico + outbox)──► PostgreSQL
                                                       │ worker lê o outbox a cada 0,5 s
                                                       ▼
            RabbitMQ: exchange "pedidos" ──► fila "pedidos.criados" ──► worker
                                                       │
           Pendente → Processando → (5 s) → Finalizado ◄┘
```

- **Outbox:** a API não fala com o RabbitMQ. Ela grava a mensagem `OrderCreated` na tabela
  `outbox`, na mesma transação do pedido. O worker publica as pendentes (com confirmação
  do broker) e marca como publicadas. Se o RabbitMQ estiver fora do ar, o pedido é criado
  normalmente e a mensagem sai quando ele voltar.
- **Mensagem:** leva `EventType = OrderCreated` e `CorrelationId = id do pedido`, tanto nas
  propriedades AMQP (`type`, `correlation_id`) quanto no corpo JSON.
- **Idempotência:** o worker grava o id de cada mensagem tratada em `mensagens_processadas`;
  uma cópia repetida é só confirmada. Se ele cair no meio, a reentrega encontra o pedido em
  Processando e continua dali. Duas cópias ao mesmo tempo esbarram na concorrência otimista
  (coluna `xmin` do PostgreSQL) e só uma vale.
- **Falha no processamento:** se o worker não conseguir processar, a mensagem volta para a fila
  depois de 5 s (nack com requeue) e a idempotência garante que retomar é seguro. Mensagem
  ilegível é descartada, porque tentar de novo não adiantaria. O escopo do desafio não pede
  retry com limite, DLQ nem um status de falha; veja "Melhorias" no fim deste documento.

As configurações do worker (tempo de processamento, pedidos em paralelo, intervalo do outbox) ficam na seção `Processamento` de `backend/src/Orders.Worker/appsettings.json`.

## Frontend

Next.js (App Router) com TypeScript e Tailwind, em `frontend/`.

- **Loja (`/`):** grade de produtos fixa no código. Clicar em um produto abre o checkout em
  um modal, com produto e valor preenchidos; o usuário digita o nome e confirma. Aparece um
  aviso e a tela vai para o detalhe do pedido.
- **Pedidos (`/pedidos`):** tabela (cartões no celular) com filtro por status. Pedidos novos
  entram no topo e a linha que muda de status pisca.
- **Detalhe (`/pedidos/[id]`):** status atual, etapas do processamento e histórico com o
  tempo entre cada mudança.
- **Pergunte (`/pergunte`):** perguntas em linguagem natural sobre os pedidos (módulo de IA).

O navegador chama a API direto (`NEXT_PUBLIC_API_URL`, definido no build; a API libera a
origem do frontend no CORS). Para rodar fora do Docker, com a API no ar:

```bash
cd frontend
npm install
npm run dev     # http://localhost:3000
```

## Tempo real

```
worker/API grava no histórico ──► trigger: pg_notify('pedidos_status', pedido em JSON)
                                         │ (entregue só quando a transação confirma)
API: LISTEN pedidos_status ──► GET /orders/stream (SSE) ──► telas abertas
```

- Um trigger em `historico_status` avisa cada mudança de status, venha ela da API ou do
  worker. A API escuta o canal e repassa a todas as telas conectadas em `/orders/stream`.
- O indicador no canto da tela mostra o modo: **Tempo real** ou **Atualizando a cada 3 s**.
  Se a conexão cair, a tela consulta a API a cada 3 segundos enquanto o navegador tenta
  reconectar; ao voltar, recarrega o que mudou nesse meio-tempo.

## Módulo de IA

O usuário pergunta, por exemplo, "quantos pedidos estão pendentes?" ou "qual o tempo médio de
processamento hoje?". A API manda a pergunta a uma LLM junto com seis funções em C#:

| Função | O que calcula |
| --- | --- |
| `contar_pedidos` | Quantidade de pedidos |
| `somar_valores` | Soma e média de valor |
| `tempo_medio_processamento` | Tempo de Processando a Finalizado (média, mínimo, máximo) e da criação ao fim |
| `resumo_por_status` | Quantidade e valor por status |
| `produtos_mais_pedidos` | Ranking de produtos |
| `clientes_por_nome` | Quantas pessoas com um nome fizeram pedidos, com quantidade e valor |

Todas aceitam filtros de produto e período, e quase todas também de status (as exceções são
`tempo_medio_processamento` e `resumo_por_status`). A LLM escolhe a função e os filtros, a
API executa com EF Core (só leitura) e devolve o resultado, e a LLM redige a resposta. **A
LLM nunca escreve SQL nem inventa números.** A resposta de `/ask` traz também as consultas
feitas, que a tela mostra em "Como cheguei nessa resposta".

O provedor é escolhido no `.env`, sem mudar código:

| `IA_PROVEDOR` | Custo | Modelo padrão | Chave |
| --- | --- | --- | --- |
| `groq` (padrão) | Gratuito (com limite de uso por minuto) | `openai/gpt-oss-120b` | https://console.groq.com/keys |
| `gemini` | Gratuito (com limite de uso) | `gemini-2.5-flash` | https://aistudio.google.com/apikey |
| `ollama` | Gratuito, roda na máquina | `qwen2.5:3b` | não precisa |
| `anthropic` | Pago por uso | `claude-opus-5-5` | https://platform.claude.com |
| `openai` | Depende | informe `IA_MODELO` | qualquer API compatível com OpenAI (`IA_URL`) |

`IA_MODELO` e `IA_URL` trocam o modelo e o endereço padrão. Depois de mudar o `.env`, rode
`docker compose up -d api`. Para o Ollama: instale-o na máquina, rode `ollama pull qwen2.5:3b`
e use `IA_PROVEDOR=ollama`; a API o alcança em `host.docker.internal:11434`.

- Groq, Gemini, Ollama e o modo `openai` usam o formato de chat da OpenAI
  (`/chat/completions` com `tools`), chamado com `HttpClient`; o Claude usa o SDK oficial
  `Anthropic` para C#. Os dois implementam `IAssistentePedidos` e compartilham as funções e as
  instruções.
- Sem chave, o módulo fica desligado: `/ask` responde 503 explicando como ligar, a tela avisa,
  e o resto do sistema funciona normalmente. `GET /ask/status` diz o provedor e o modelo.
- Filtros inválidos voltam para a LLM como erro da função, para ela corrigir e tentar de novo.
  Chamadas de função malformadas (o Groq responde `tool_use_failed`) são repetidas.
- Cada pergunta tem no máximo 6 idas e voltas com a LLM (`Ia:MaxRodadas`).
- Limite de uso do provedor vira 503 ("tente de novo em alguns segundos"); outros erros, 502.
- Com o Claude, se um classificador de segurança recusar a pergunta, o servidor da Anthropic
  tenta outro modelo na mesma chamada (`fallbacks: "default"`).

## Tracing

API e worker mandam traces (OpenTelemetry, OTLP) para o Jaeger: http://localhost:16686.
Cada pedido vira **um único trace**, do clique até o fim:

```
orders-api     POST /orders
orders-api       INSERT (pedido + histórico + outbox)
orders-worker    pedidos publish                     ← filho do POST, pelo traceparent salvo no outbox
orders-worker      pedidos.criados process           ← traceparent levado no cabeçalho da mensagem
orders-worker        UPDATE (Processando) … UPDATE (Finalizado)
orders-worker      pedidos.criados process [erro]    ← cada nova tentativa aparece no mesmo trace
```

- A API grava o `traceparent` do request no outbox; o worker o usa como pai da publicação e o
  leva nos cabeçalhos da mensagem até o consumidor e às novas tentativas.
- Consultas ao banco fora de um request ou de uma mensagem (polling do outbox, health checks)
  são descartadas por um sampler, para o Jaeger não encher de traces de um `SELECT` só.
- Sem `OTEL_EXPORTER_OTLP_ENDPOINT`, o tracing fica desligado (é o caso dos testes).

No Jaeger, escolha o serviço `orders-worker` e filtre pela tag `pedido.id=<id do pedido>`.

## Testes

```bash
cd backend
dotnet test        # precisa do .NET 10 SDK e do Docker rodando
```

- **Unidade** (`tests/Orders.UnitTests`): regras de status (todas as 9 combinações de transição), validação,
  histórico e a mensagem `OrderCreated`.
- **Integração** (`tests/Orders.IntegrationTests`): API e worker de verdade, com PostgreSQL e
  RabbitMQ reais em containers descartáveis (Testcontainers). Cobrem: pedido, histórico e outbox
  na mesma transação; validação e 404; pedido parado no outbox até o worker subir; mensagem repetida e cópias simultâneas processadas uma vez só; eventos do SSE; e as
  funções do módulo de IA.
- **Golden tests** do módulo de IA (`tests/Orders.IntegrationTests/Golden`): pedidos fixos, seis
  perguntas e o resultado esperado de cada função, além de uma cópia da requisição enviada à LLM
  (instruções e funções). Por padrão a LLM é simulada. Com `GOLDEN_IA_API_KEY` (chave do Groq), as
  perguntas vão para o modelo real, que precisa escolher a função certa e chegar aos mesmos números;
  sem ela, esses seis testes são pulados. Se a requisição mudar de propósito, rode com
  `ATUALIZAR_GOLDEN=1` e revise o diff de `requisicao.json`. No comando com container abaixo,
  passe essas variáveis com `-e`.

Sem o .NET instalado, dá para rodar pelo container do SDK (o socket do Docker é montado para o
Testcontainers criar os containers):

```bash
cd backend
docker run --rm --network host -v /var/run/docker.sock:/var/run/docker.sock \
  -e TESTCONTAINERS_HOST_OVERRIDE=localhost -v "$PWD":/src -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet test
```

Com Docker Engine 24 ou anterior, acrescente `-e DOCKER_API_VERSION=1.43`.

## Banco de dados

Tabelas criadas pelas migrations do EF Core, que a API aplica ao iniciar:

- `pedidos`: `id`, `cliente`, `produto`, `valor`, `status`, `data_criacao` (UTC).
- `historico_status`: cada mudança de status com o horário (`pedido_id`, `status`, `data_hora`).
- `outbox`: mensagens a publicar no RabbitMQ (`publicado_em` vazio enquanto pendente).
- `mensagens_processadas`: ids das mensagens que o worker já tratou (idempotência).

O trigger `trg_historico_status_notificar` faz o NOTIFY do tempo real.

Para criar uma migration nova (com o .NET 10 SDK e o `dotnet-ef` instalados):

```bash
cd backend
dotnet ef migrations add NomeDaMudanca \
  -p src/Orders.Infrastructure -s src/Orders.Infrastructure -o Persistence/Migrations
```

## Health checks

A API e o worker expõem dois endpoints (o frontend tem healthcheck próprio no Compose):

- `GET /health/live`: o processo está de pé. Não consulta dependências.
- `GET /health/ready`: o serviço consegue falar com o PostgreSQL e o RabbitMQ.
  Responde 200 quando tudo está saudável e 503 quando algo falhou, dizendo o quê:

```json
{
  "status": "Unhealthy",
  "duracaoMs": 43.8,
  "verificacoes": {
    "postgres": { "status": "Healthy", "descricao": "PostgreSQL respondendo.", "duracaoMs": 1.1 },
    "rabbitmq": { "status": "Unhealthy", "descricao": "RabbitMQ indisponível.", "duracaoMs": 7.7 }
  }
}
```

No Docker Compose, cada serviço tem um healthcheck, e a ordem de subida respeita as
dependências: PostgreSQL e RabbitMQ → API → worker e frontend.

## Estrutura

```
.
├── docker-compose.yml        # ambiente completo
├── .env.example              # variáveis necessárias (o .env não é versionado)
└── backend/
    ├── GestaoPedidos.slnx
    ├── Directory.Build.props     # .NET 10, nullable, configurações comuns
    ├── Directory.Packages.props  # versões dos pacotes em um só lugar
    ├── Dockerfile                # imagem única para API e worker (ARG PROJECT)
    └── src/
        ├── Orders.Domain/          # pedido, histórico e regras de status, sem dependências
        ├── Orders.Infrastructure/  # EF Core + PostgreSQL, RabbitMQ, health checks
        ├── Orders.Api/             # API REST, SSE e módulo de IA
        └── Orders.Worker/          # publica o outbox e consome as mensagens
    └── tests/
        ├── Orders.UnitTests/         # regras de domínio
        └── Orders.IntegrationTests/  # API + worker + PostgreSQL + RabbitMQ (Testcontainers)
└── frontend/                     # Next.js: loja, pedidos e detalhe
    ├── Dockerfile                # build standalone, usuário sem privilégios
    └── src/
        ├── app/                  # páginas (App Router)
        ├── components/           # modal de checkout, etiqueta de status, avisos
        └── lib/                  # cliente da API, tipos, hook de tempo real
```

## Decisões técnicas

- **.NET 10**: versão LTS atual.
- **RabbitMQ**: fila com confirmação manual e painel de gestão prontos, sem a complexidade
  operacional de um log distribuído como o Kafka.
- **EF Core com Npgsql**: migrations versionadas e consultas tipadas. O domínio não conhece
  o EF; o mapeamento (nomes em português e snake_case) fica na infraestrutura.
- **IDs UUID v7**: gerados pela aplicação e ordenáveis pelo tempo, sem ida ao banco.
- **Status como texto no banco e no JSON** ("Pendente"), legível no pgAdmin e na API.
- **Nomes do desafio no JSON:** `id`, `cliente`, `produto`, `valor`, `status` e `data_criacao`
  (snake_case), e `EventType`/`CorrelationId` na mensagem.
- **SSE em vez de WebSocket**: o fluxo é só servidor → tela; SSE roda sobre HTTP comum, o
  navegador reconecta sozinho e o .NET 10 tem suporte nativo (`TypedResults.ServerSentEvents`).
- **LISTEN/NOTIFY do PostgreSQL** para a API saber o que o worker fez: sem fila extra e sem
  acoplar API e worker. Como o aviso sai do trigger, nenhuma mudança de status escapa.
- **Telas renderizadas no navegador**: o status muda o tempo todo, então não há ganho em
  renderizar no servidor; o navegador fala direto com a API (CORS restrito à origem do frontend).
- **Tool use em vez de texto para SQL** no módulo de IA: as funções são fixas, só leem e
  calculam os números em C#; a LLM só escolhe a consulta e escreve a frase. Por isso um modelo
  pequeno e gratuito dá conta, e o provedor vira configuração.
- **Testcontainers** nos testes de integração: banco e fila de verdade, sem mocks de EF Core ou
  RabbitMQ, e sem depender de nada instalado além do Docker.
- **Trace context no outbox**: sem ele, a publicação assíncrona quebraria o trace em dois.
- **Validação no domínio**: `Order.Validar` devolve os erros por campo, e a API só os repassa.
- **Health checks próprios** para PostgreSQL e RabbitMQ: poucas linhas, sem pacotes
  extras, e com resposta em JSON que diz qual dependência falhou.
- **Variáveis sensíveis** só no `.env`. O Compose recusa subir se alguma estiver faltando,
  e a aplicação valida a configuração ao iniciar. Em produção, o caminho seria um
  gerenciador de segredos (por exemplo, AWS Secrets Manager).
- **Worker com SDK Web**: permite expor `/health/*` para o Compose verificar o worker.
- **Imagem não root**: os containers rodam com o usuário sem privilégios da imagem oficial do .NET.

## Melhorias

Itens que ficaram de fora do escopo do desafio e como seriam resolvidos:

- **Falha no processamento:** hoje a mensagem volta para a fila após 5 s, sem limite de tentativas.
  A evolução é retry com limite e espera crescente (fila de espera com TTL + dead letter), uma
  **DLQ** para as mensagens que esgotam as tentativas e um status de falha (por exemplo, `Falhou`)
  para o pedido não ficar preso em Processando.
- **Mensageria agnóstica:** o outbox e o consumidor usam os tipos do RabbitMQ diretamente. Duas
  interfaces (publicar e consumir) com um adaptador por broker permitiriam trocar de RabbitMQ para
  Kafka, Service Bus ou SQS por configuração.
- **Banco agnóstico:** o outbox (`FOR UPDATE SKIP LOCKED`), o tempo real (`LISTEN/NOTIFY`) e a busca
  sem diferenciar maiúsculas (`ILIKE`) são recursos do PostgreSQL. Interfaces para esses pontos e
  migrations por provedor reduziriam o acoplamento.
- **Readiness da API:** hoje inclui o RabbitMQ; em produção, checar só o PostgreSQL evitaria tirar a
  API de rotação quando o broker cai, já que o outbox permite continuar aceitando pedidos.
