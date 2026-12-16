export type OrderStatus = "Pendente" | "Processando" | "Finalizado";

export const STATUS: OrderStatus[] = ["Pendente", "Processando", "Finalizado"];

/** Posição no fluxo. Status só avançam; usado para ignorar eventos atrasados. */
export const ETAPA: Record<OrderStatus, number> = {
  Pendente: 0,
  Processando: 1,
  Finalizado: 2,
};

/** Pedido como a API devolve (campos do desafio: id, cliente, produto, valor, status e data_criacao). */
export interface Order {
  id: string;
  cliente: string;
  produto: string;
  valor: number;
  status: OrderStatus;
  data_criacao: string;
}

export interface StatusHistoryEntry {
  status: OrderStatus;
  data_hora: string;
}

/** Evento "status" do /orders/stream: o pedido completo e a mudança que aconteceu. */
export interface StatusEvent {
  id: string;
  cliente: string;
  produto: string;
  valor: number;
  data_criacao: string;
  status: OrderStatus;
  data_hora: string;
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
