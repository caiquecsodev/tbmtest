using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orders.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// O evento de tempo real (NOTIFY) passa a usar os mesmos nomes do pedido na API: id, cliente,
    /// produto, valor, status e data_criacao (como no desafio), mais data_hora da mudança.
    /// </summary>
    public partial class PadronizarNomesDoEvento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION notificar_mudanca_status() RETURNS trigger AS $$
                BEGIN
                    PERFORM pg_notify('pedidos_status', (
                        SELECT json_build_object(
                            'id', p.id,
                            'cliente', p.cliente,
                            'produto', p.produto,
                            'valor', p.valor,
                            'data_criacao', p.data_criacao,
                            'status', NEW.status,
                            'data_hora', NEW.data_hora)::text
                        FROM pedidos p
                        WHERE p.id = NEW.pedido_id));
                    RETURN NEW;
                END;
                $$ LANGUAGE plpgsql;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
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
                """);
        }
    }
}
