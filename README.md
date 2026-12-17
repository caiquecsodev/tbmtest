# PokeShop: Sistema de Gestão de Pedidos

Uma loja virtual simples para criar, listar e acompanhar pedidos.

Quando um pedido é criado, ele fica **Pendente**. Um programa separado (o *worker*) pega esse pedido,
muda o status para **Processando** e, 5 segundos depois, para **Finalizado**. A tela se atualiza
sozinha a cada mudança.

## As partes do sistema

| Parte | O que faz | Tecnologia |
| --- | --- | --- |
| Frontend | As telas da loja e dos pedidos | Next.js (React) |
| API | Recebe e consulta os pedidos | .NET 10 |
| Worker | Processa os pedidos em segundo plano | .NET 10 |
| Banco de dados | Guarda os pedidos | PostgreSQL |
| Fila de mensagens | Leva o aviso de pedido novo até o worker | RabbitMQ |

Para ver o desenho do sistema, abra [como o sistema funciona](docs/arquitetura.md).

## Como baixar o projeto

Com o [Git](https://git-scm.com/downloads) instalado, abra o terminal e rode:

```bash
git clone https://github.com/caiquecsodev/tbmtest.git
cd tbmtest
```

Sem o Git: na página do repositório no GitHub, clique em **Code → Download ZIP**, descompacte o
arquivo e abra o terminal dentro da pasta.

Os comandos abaixo partem dessa pasta.

## Como rodar com Docker (mais fácil)

Você só precisa do [Docker](https://docs.docker.com/get-started/get-docker/) com Docker Compose.

```bash
cp .env.example .env        # cria o arquivo de configuração; troque as senhas se quiser
docker compose up --build   # baixa, monta e liga tudo
```

A primeira vez demora alguns minutos. Depois, abra:

| O que | Endereço | Acesso |
| --- | --- | --- |
| **Loja e pedidos** | **http://localhost:3000** | não pede senha |
| API | http://localhost:5000/orders | não pede senha |
| pgAdmin (ver o banco) | http://localhost:5050 | senha do banco (`POSTGRES_PASSWORD`) |
| RabbitMQ (ver a fila) | http://localhost:15672 | `RABBITMQ_USER` e `RABBITMQ_PASSWORD` |
| Jaeger (ver o caminho de cada pedido) | http://localhost:16686 | não pede senha |

Para desligar: `docker compose down`.

Se aparecer erro de porta em uso, troque a porta no `.env` (por exemplo, `POSTGRES_PORT=5433`).

## Como rodar sem Docker

Aqui você instala e liga cada parte na sua máquina.

**1. Instale:**

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Node.js 22](https://nodejs.org/)
- [PostgreSQL 17](https://www.postgresql.org/download/)
- [RabbitMQ](https://www.rabbitmq.com/docs/download)

Deixe o PostgreSQL e o RabbitMQ ligados.

**2. Crie o banco.** Abra o `psql` como administrador (no Linux, `sudo -u postgres psql`; no Windows,
o programa *SQL Shell*) e rode:

```sql
CREATE USER pedidos WITH PASSWORD 'pedidos';
CREATE DATABASE pedidos OWNER pedidos;
```

**3. Abra três terminais**, um para cada parte, nesta ordem. Sem Docker, o arquivo `.env` não é lido:
a configuração vai em variáveis de ambiente. O usuário `guest` é o padrão do RabbitMQ recém-instalado.

Linux e macOS:

```bash
# Terminal 1: API (cria as tabelas sozinha)
cd backend
export ConnectionStrings__Default="Host=localhost;Port=5432;Database=pedidos;Username=pedidos;Password=pedidos"
export RabbitMq__Host=localhost RabbitMq__Username=guest RabbitMq__Password=guest
dotnet run --project src/Orders.Api

# Terminal 2: worker (espere a API ligar antes)
cd backend
export ConnectionStrings__Default="Host=localhost;Port=5432;Database=pedidos;Username=pedidos;Password=pedidos"
export RabbitMq__Host=localhost RabbitMq__Username=guest RabbitMq__Password=guest
export ASPNETCORE_URLS=http://localhost:5001
dotnet run --project src/Orders.Worker

# Terminal 3: telas
cd frontend
npm install
npm run dev
```

Windows (PowerShell):

```powershell
# Terminal 1: API (cria as tabelas sozinha)
cd backend
$env:ConnectionStrings__Default="Host=localhost;Port=5432;Database=pedidos;Username=pedidos;Password=pedidos"
$env:RabbitMq__Host="localhost"; $env:RabbitMq__Username="guest"; $env:RabbitMq__Password="guest"
dotnet run --project src/Orders.Api

# Terminal 2: worker (espere a API ligar antes)
cd backend
$env:ConnectionStrings__Default="Host=localhost;Port=5432;Database=pedidos;Username=pedidos;Password=pedidos"
$env:RabbitMq__Host="localhost"; $env:RabbitMq__Username="guest"; $env:RabbitMq__Password="guest"
$env:ASPNETCORE_URLS="http://localhost:5001"
dotnet run --project src/Orders.Worker

# Terminal 3: telas
cd frontend
npm install
npm run dev
```

**4. Abra http://localhost:3000.**

Se a porta 5000 estiver ocupada (comum no macOS), use outra: defina `ASPNETCORE_URLS=http://localhost:5002`
no terminal da API e `NEXT_PUBLIC_API_URL=http://localhost:5002` no terminal das telas.

Para usar o assistente de perguntas sem Docker, defina também `Ia__ApiKey` no terminal da API.

## As telas

- **Loja:** escolha um produto, digite seu nome e confirme a compra.
- **Pedidos:** lista dos pedidos, com filtro por status. A linha que muda de status pisca.
- **Detalhe do pedido:** mostra em que etapa ele está e o horário de cada mudança.
- **Pergunte:** faça perguntas sobre os pedidos em português.

No canto da tela aparece **Tempo real** quando as mudanças chegam na hora. Se a conexão cair, aparece
**Atualizando a cada 3 s** até ela voltar.

## A API

| Método | Endereço | O que faz |
| --- | --- | --- |
| POST | `/orders` | Cria um pedido |
| GET | `/orders` | Lista os pedidos, do mais novo para o mais antigo |
| GET | `/orders/{id}` | Mostra um pedido |
| GET | `/orders/{id}/history` | Mostra as mudanças de status de um pedido |
| GET | `/orders/stream` | Avisa as mudanças em tempo real |
| POST | `/ask` | Responde perguntas sobre os pedidos |
| GET | `/ask/status` | Diz se o assistente está ligado |

Exemplo para criar um pedido:

```bash
curl -X POST http://localhost:5000/orders \
  -H "Content-Type: application/json" \
  -d '{"cliente": "Maria Silva", "produto": "Notebook", "valor": 3499.90}'
```

Cliente e produto são obrigatórios, e o valor precisa ser maior que zero, com até duas casas
decimais. Se algo estiver errado, a API responde com o código 400 e explica qual campo corrigir.
Há mais exemplos em `backend/src/Orders.Api/Orders.Api.http`.

## Como um pedido é processado

1. A API salva o pedido e, junto, um recado dizendo que há um pedido novo.
2. O worker lê os recados salvos e os coloca na fila (RabbitMQ).
3. O worker pega o pedido da fila, marca como Processando, espera 5 segundos e marca como Finalizado.

Cuidados que o sistema toma:

- **Se o RabbitMQ cair**, o pedido é salvo do mesmo jeito e é processado quando a fila voltar.
- **Se o mesmo recado chegar duas vezes**, o pedido é processado só uma vez.
- **Se der erro no processamento**, o recado volta para a fila e é tentado de novo após 5 segundos.

## Assistente de perguntas (IA)

Permite perguntar coisas como "quantos pedidos estão pendentes?". É opcional: sem ele, o resto do
sistema funciona normalmente.

Para ligar, preencha no `.env`:

| Variável | Para que serve |
| --- | --- |
| `IA_API_KEY` | A chave do serviço de IA |
| `IA_PROVEDOR` | Qual serviço usar (já vem preenchido) |
| `IA_MODELO` | Qual modelo usar (opcional) |
| `IA_URL` | Endereço do serviço (opcional) |

O arquivo `.env.example` explica as opções e onde criar a chave. Depois de mudar o `.env`, rode
`docker compose up -d api`.

A IA não inventa os números nem acessa o banco por conta própria: ela escolhe uma das consultas
prontas do sistema (contar pedidos, somar valores, tempo de processamento, resumo por status,
produtos mais pedidos e clientes por nome) e escreve a resposta com o resultado. A tela mostra qual
consulta foi usada.

## Testes

Para rodar você precisa do .NET 10 SDK e do Docker ligado:

```bash
cd backend
dotnet test
```

Sem Docker, dá para rodar só os testes das regras de negócio:

```bash
dotnet test --project tests/Orders.UnitTests
```

**Os testes usam os dados ou as senhas do seu ambiente?** Não. Os testes de integração criam um
PostgreSQL e um RabbitMQ temporários, com dados inventados e senhas só de teste, e apagam tudo no
fim. Eles não leem o `.env` nem mexem nos seus pedidos. Banco e fila são de verdade (não são
simulados); só a IA é simulada.

**Testes do assistente (golden tests):** comparam o resultado de seis perguntas com o resultado
esperado, guardado em `backend/tests/Orders.IntegrationTests/Golden`. Para testar também com a IA de
verdade, defina `GOLDEN_IA_API_KEY` com uma chave do provedor padrão. Se você mudar de propósito o
texto ou as consultas enviadas à IA, rode com `ATUALIZAR_GOLDEN=1` e confira o que mudou em
`requisicao.json`.

Sem o .NET instalado, mas com Docker (Linux), rode os testes assim:

```bash
cd backend
docker run --rm --network host -v /var/run/docker.sock:/var/run/docker.sock \
  -e TESTCONTAINERS_HOST_OVERRIDE=localhost -v "$PWD":/src -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet test
```

Com Docker 24 ou anterior, acrescente `-e DOCKER_API_VERSION=1.43`.

## Verificando se está tudo no ar

A API (porta 5000) responde em:

- `/health/live`: o programa está ligado.
- `/health/ready`: ele consegue falar com o banco e a fila. Se algo falhar, a resposta diz o quê.

O worker tem os mesmos endereços. Sem Docker, ele fica na porta 5001.

## Onde está cada coisa

| Pasta | Conteúdo |
| --- | --- |
| `frontend/src/app` | Telas |
| `frontend/src/components` | Pedaços reutilizados das telas |
| `backend/src/Orders.Domain` | Regras do pedido |
| `backend/src/Orders.Infrastructure` | Acesso ao banco e à fila |
| `backend/src/Orders.Api` | API e assistente de IA |
| `backend/src/Orders.Worker` | Processamento dos pedidos |
| `backend/tests` | Testes |

As tabelas do banco são criadas automaticamente quando a API liga.

## Por que essas escolhas

- **.NET 10:** é a versão atual com suporte de longo prazo.
- **RabbitMQ:** é uma fila simples de operar e já vem com um painel.
- **Recado salvo junto com o pedido** (padrão *Outbox*): assim nenhum pedido fica sem ser processado
  se a fila estiver fora do ar.
- **Atualização em tempo real por SSE:** só o servidor precisa enviar avisos, e o navegador
  reconecta sozinho.
- **IA com consultas prontas:** evita que ela invente números ou rode comandos no banco.
- **Entity Framework Core** (acesso ao banco): cria e atualiza as tabelas sozinho e permite escrever
  as consultas em C#.
- **Tailwind CSS** (estilo das telas): o estilo fica junto de cada componente e facilita adaptar ao
  celular.
- **Docker Compose** (infraestrutura): liga tudo com um comando, do mesmo jeito em qualquer máquina.
- **Provedor de IA:** o padrão tem plano gratuito, e dá para trocar por outro só mudando o `.env`.
- **Testes com banco e fila de verdade:** pegam erros que uma simulação esconderia.
- **Senhas fora do código:** ficam no `.env`, que não vai para o GitHub.

## O que eu melhoraria

**Código**

- Manteria o padrão de todos os nomes em inglês, ajustando o que ainda está em português.

**Separação de componentes e responsabilidades**

Proposta de divisão; os componentes abaixo ainda não existem.

No backend:

| Componente | Responsabilidade |
| --- | --- |
| `OrderEndpoints` | Tratar apenas o HTTP: receber, validar o formato e responder |
| `CreateOrderHandler` | Criar o pedido e gravar a mensagem no outbox, na mesma transação |
| `OrderQueries` | Consultar pedidos e histórico, com um único mapeamento para a resposta |
| `OutboxRepository` | Buscar as mensagens pendentes, isolando o SQL com bloqueio de linha |
| Uma classe por ferramenta de IA | Definir e executar uma consulta, todas com a mesma interface (hoje em `FerramentasPedidos`) |
| `OrderStatusNotifier` | Montar o aviso de tempo real na API; o trigger do banco enviaria só o id e o status |

No frontend:

| Componente | Responsabilidade |
| --- | --- |
| Página de pedidos | Apenas compor os componentes abaixo |
| `useOrders` | Carregar a lista e aplicar as atualizações em tempo real |
| `OrderSummary` | Mostrar os totais por status |
| `StatusFilter` | Filtrar a lista por status |
| `OrdersTable` | Mostrar os pedidos em telas largas |
| `OrderCard` | Mostrar um pedido no celular |
| Tipos gerados do OpenAPI | Manter o contrato igual ao da API, sem cópia manual |

**Mensageria**

- Adicionaria uma DLQ (fila de mensagens com falha) e um limite de tentativas, que hoje não existem.

**API e segurança**

- Buscaria o preço do produto na API, em vez de aceitar o valor enviado pelo navegador.
- Adicionaria um limite de requisições (*rate limit*) no `/ask`.
- Protegeria o pgAdmin, para ele não ficar exposto.
- Paginaria o `GET /orders`, caso o volume da lista exija.

**Frontend**

- Adicionaria ESLint e testes de ponta a ponta (E2E).
- Se houver imagens, usaria carregamento sob demanda (*lazy loading*), para carregar só o necessário.

**Qualidade e entrega**

- Adicionaria CI rodando o build e os testes.
- Mediria a cobertura dos testes (*coverage*).
