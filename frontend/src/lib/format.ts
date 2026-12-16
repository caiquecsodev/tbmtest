const moeda = new Intl.NumberFormat("pt-BR", { style: "currency", currency: "BRL" });
const dataHora = new Intl.DateTimeFormat("pt-BR", { dateStyle: "short", timeStyle: "medium" });
const hora = new Intl.DateTimeFormat("pt-BR", { timeStyle: "medium" });
const segundos = new Intl.NumberFormat("pt-BR", { maximumFractionDigits: 1 });

export const formatarValor = (valor: number) => moeda.format(valor);

export const formatarDataHora = (iso: string) => dataHora.format(new Date(iso));

export const formatarHora = (iso: string) => hora.format(new Date(iso));

/** Tempo entre duas datas, como "+5,1 s" ou "+2 min 3 s". */
export function formatarIntervalo(deIso: string, ateIso: string): string {
  const ms = new Date(ateIso).getTime() - new Date(deIso).getTime();
  if (ms < 60_000) {
    return `+${segundos.format(ms / 1000)} s`;
  }
  const min = Math.floor(ms / 60_000);
  const s = Math.round((ms % 60_000) / 1000);
  return `+${min} min ${s} s`;
}

/** Primeiros 8 caracteres do id, para mostrar como número curto do pedido. */
export const idCurto = (id: string) => id.slice(0, 8);
