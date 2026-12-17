# Como o sistema funciona

## As partes e quem fala com quem

```mermaid
flowchart LR
    tela["Telas<br/>(Next.js)"]
    api["API<br/>(.NET)"]
    banco[("Banco de dados<br/>PostgreSQL")]
    worker["Worker<br/>(.NET)"]
    fila[["Fila<br/>RabbitMQ"]]
    ia["Serviço de IA"]

    tela -->|pedidos e perguntas| api
    api -->|atualizações em tempo real| tela
    api <--> banco
    worker <--> banco
    worker <--> fila
    api <-->|perguntas| ia
```

## O caminho de um pedido

```mermaid
sequenceDiagram
    autonumber
    participant T as Tela
    participant A as API
    participant B as Banco
    participant W as Worker
    participant F as Fila

    T->>A: Criar pedido
    A->>B: Salva o pedido (Pendente) e um recado
    A-->>T: Pedido criado
    W->>B: Procura recados novos
    W->>F: Coloca o recado na fila
    F->>W: Entrega o recado
    W->>B: Muda para Processando
    B-->>A: Avisa a mudança
    A-->>T: Processando
    Note over W: espera 5 segundos
    W->>B: Muda para Finalizado
    B-->>A: Avisa a mudança
    A-->>T: Finalizado
```
