export type OrderStatus = "Pendente" | "Processando" | "Finalizado" | "Falhou";

export const STATUS: OrderStatus[] = ["Pendente", "Processando", "Finalizado", "Falhou"];

/** Posição no fluxo. Status só avançam; usado para ignorar eventos atrasados. */
export const ETAPA: Record<OrderStatus, number> = {
  Pendente: 0,
  Processando: 1,
  Finalizado: 2,
  Falhou: 2,
};

export interface Order {
  id: string;
  cliente: string;
  produto: string;
  valor: number;
  status: OrderStatus;
  dataCriacao: string;
}

export interface StatusHistoryEntry {
  status: OrderStatus;
  dataHora: string;
}

/** Evento "status" do /orders/stream: o pedido completo e a mudança que aconteceu. */
export interface StatusEvent {
  pedidoId: string;
  cliente: string;
  produto: string;
  valor: number;
  dataCriacao: string;
  status: OrderStatus;
  dataHora: string;
}

export interface CreateOrderRequest {
  cliente: string;
  produto: string;
  valor: number;
}

/** Uma função que a IA chamou para chegar à resposta, com o que pediu e o que recebeu. */
export interface ConsultaFeita {
  ferramenta: string;
  entrada: Record<string, unknown>;
  resultado: Record<string, unknown>;
}

export interface RespostaIa {
  resposta: string;
  consultas: ConsultaFeita[];
}

export interface StatusIa {
  habilitado: boolean;
  provedor: string;
  modelo: string;
}
