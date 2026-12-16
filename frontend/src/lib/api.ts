import type { CreateOrderRequest, Order, RespostaIa, StatusHistoryEntry, StatusIa } from "./types";

/** Endereço da API visto pelo navegador. Definido no build (NEXT_PUBLIC_API_URL). */
export const API_URL = (process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5000").replace(/\/$/, "");

/** Erro vindo da API (Problem Details) ou da rede, com os erros por campo quando houver. */
export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly fieldErrors: Record<string, string[]> = {},
  ) {
    super(message);
    this.name = "ApiError";
  }
}

interface ProblemDetails {
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  let response: Response;
  try {
    response = await fetch(`${API_URL}${path}`, {
      ...init,
      headers: { Accept: "application/json", ...init?.headers },
      cache: "no-store",
    });
  } catch {
    throw new ApiError("Não foi possível falar com a API. Verifique se ela está no ar.", 0);
  }

  if (!response.ok) {
    const problem = (await response.json().catch(() => null)) as ProblemDetails | null;
    throw new ApiError(
      problem?.detail ?? problem?.title ?? `A API respondeu com erro ${response.status}.`,
      response.status,
      problem?.errors ?? {},
    );
  }

  return (await response.json()) as T;
}

export const listOrders = () => request<Order[]>("/orders");

export const getOrder = (id: string) => request<Order>(`/orders/${encodeURIComponent(id)}`);

export const getHistory = (id: string) =>
  request<StatusHistoryEntry[]>(`/orders/${encodeURIComponent(id)}/history`);

export const createOrder = (body: CreateOrderRequest) =>
  request<Order>("/orders", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });

export const getStatusIa = () => request<StatusIa>("/ask/status");

export const perguntar = (pergunta: string) =>
  request<RespostaIa>("/ask", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ pergunta }),
  });

export function mensagemDeErro(error: unknown): string {
  return error instanceof ApiError ? error.message : "Algo deu errado. Tente de novo.";
}
