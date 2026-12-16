using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orders.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Trigger que avisa (NOTIFY no canal pedidos_status) a cada mudança de status registrada no
    /// histórico, com o pedido completo em JSON. A API escuta o canal e repassa às telas (SSE).
    /// O aviso só é entregue quando a transação é confirmada.
    /// </summary>
    public partial class NotificarStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION notificar_mudanca_status() RETURNS trigger AS $$
                BEGIN
                    PERFORM pg_notify('pedidos_status', (
                        SELECT json_build_object(
                            'pedidoId', p.id,
                            'cliente', p.cliente,
                            'produto', p.produto,
                            'valor', p.valor,
                            'dataCriacao', p.data_criacao,
                            'status', NEW.status,
                            'dataHora', NEW.data_hora)::text
                        FROM pedidos p
                        WHERE p.id = NEW.pedido_id));
                    RETURN NEW;
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER trg_historico_status_notificar
                    AFTER INSERT ON historico_status
                    FOR EACH ROW EXECUTE FUNCTION notificar_mudanca_status();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_historico_status_notificar ON historico_status;
                DROP FUNCTION IF EXISTS notificar_mudanca_status();
                """);
        }
    }
}
