using Microsoft.EntityFrameworkCore;
using Orders.Domain;

namespace Orders.Infrastructure.Persistence;

public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<StatusHistoryEntry> StatusHistory => Set<StatusHistoryEntry>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Nomes de tabela e coluna em português e snake_case, como na spec,
        // para o banco ficar legível no pgAdmin.
        modelBuilder.Entity<Order>(order =>
        {
            order.ToTable("pedidos", t =>
                t.HasCheckConstraint("ck_pedidos_valor_positivo", "valor > 0"));

            order.HasKey(o => o.Id);
            order.Property(o => o.Id).HasColumnName("id").ValueGeneratedNever();
            order.Property(o => o.Cliente).HasColumnName("cliente").HasMaxLength(Order.TamanhoMaximoTexto);
            order.Property(o => o.Produto).HasColumnName("produto").HasMaxLength(Order.TamanhoMaximoTexto);
            order.Property(o => o.Valor).HasColumnName("valor").HasPrecision(12, 2);
            order.Property(o => o.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            order.Property(o => o.DataCriacao).HasColumnName("data_criacao");

            // Concorrência otimista pela coluna de sistema xmin do PostgreSQL: se duas cópias
            // da mesma mensagem mexerem no pedido ao mesmo tempo, a segunda a salvar falha.
            order.Property<uint>("Versao").IsRowVersion();

            order.HasIndex(o => o.DataCriacao).HasDatabaseName("ix_pedidos_data_criacao");

            order.HasMany(o => o.Historico)
                .WithOne()
                .HasForeignKey(h => h.PedidoId)
                .HasConstraintName("fk_historico_status_pedidos")
                .OnDelete(DeleteBehavior.Cascade);
            order.Navigation(o => o.Historico).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<StatusHistoryEntry>(history =>
        {
            history.ToTable("historico_status");

            history.HasKey(h => h.Id);
            history.Property(h => h.Id).HasColumnName("id").ValueGeneratedNever();
            history.Property(h => h.PedidoId).HasColumnName("pedido_id");
            history.Property(h => h.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            history.Property(h => h.DataHora).HasColumnName("data_hora");

            history.HasIndex(h => new { h.PedidoId, h.DataHora }).HasDatabaseName("ix_historico_status_pedido_data");
        });

        modelBuilder.Entity<OutboxMessage>(outbox =>
        {
            outbox.ToTable("outbox");

            outbox.HasKey(m => m.Id);
            outbox.Property(m => m.Id).HasColumnName("id").ValueGeneratedNever();
            outbox.Property(m => m.EventType).HasColumnName("event_type").HasMaxLength(100);
            outbox.Property(m => m.CorrelationId).HasColumnName("correlation_id");
            outbox.Property(m => m.Payload).HasColumnName("payload").HasColumnType("jsonb");
            outbox.Property(m => m.CriadoEm).HasColumnName("criado_em");
            outbox.Property(m => m.PublicadoEm).HasColumnName("publicado_em");
            outbox.Property(m => m.Tentativas).HasColumnName("tentativas");
            outbox.Property(m => m.UltimoErro).HasColumnName("ultimo_erro").HasMaxLength(2000);
            outbox.Property(m => m.TraceParent).HasColumnName("trace_parent").HasMaxLength(64);

            // Índice parcial: só as mensagens ainda não publicadas, que é o que o worker consulta.
            outbox.HasIndex(m => m.CriadoEm)
                .HasDatabaseName("ix_outbox_pendentes")
                .HasFilter("publicado_em IS NULL");
        });

        modelBuilder.Entity<ProcessedMessage>(processed =>
        {
            processed.ToTable("mensagens_processadas");

            processed.HasKey(m => m.Id);
            processed.Property(m => m.Id).HasColumnName("id").ValueGeneratedNever();
            processed.Property(m => m.EventType).HasColumnName("event_type").HasMaxLength(100);
            processed.Property(m => m.CorrelationId).HasColumnName("correlation_id");
            processed.Property(m => m.ProcessadoEm).HasColumnName("processado_em");
        });
    }
}
