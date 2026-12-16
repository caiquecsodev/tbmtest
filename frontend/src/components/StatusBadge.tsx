import type { OrderStatus } from "@/lib/types";

const ESTILOS: Record<OrderStatus, { etiqueta: string; ponto: string }> = {
  Pendente: {
    etiqueta: "bg-amber-50 text-amber-800 ring-amber-600/25",
    ponto: "bg-amber-500",
  },
  Processando: {
    etiqueta: "bg-sky-50 text-sky-800 ring-sky-600/25",
    ponto: "bg-sky-500 animate-pulse",
  },
  Finalizado: {
    etiqueta: "bg-emerald-50 text-emerald-800 ring-emerald-600/25",
    ponto: "bg-emerald-500",
  },
  Falhou: {
    etiqueta: "bg-rose-50 text-rose-800 ring-rose-600/25",
    ponto: "bg-rose-500",
  },
};

export function StatusBadge({ status, grande = false }: { status: OrderStatus; grande?: boolean }) {
  const estilo = ESTILOS[status];
  const tamanho = grande ? "gap-2 px-3 py-1 text-sm" : "gap-1.5 px-2.5 py-0.5 text-xs";
  return (
    <span
      className={`inline-flex items-center whitespace-nowrap rounded-full font-medium ring-1 ring-inset ${tamanho} ${estilo.etiqueta}`}
    >
      <span className={`rounded-full ${grande ? "size-2" : "size-1.5"} ${estilo.ponto}`} aria-hidden />
      {status}
    </span>
  );
}
