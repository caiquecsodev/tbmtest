"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { IndicadorConexao } from "@/components/IndicadorConexao";
import { StatusBadge } from "@/components/StatusBadge";
import { listOrders, mensagemDeErro } from "@/lib/api";
import { formatarDataHora, formatarValor, idCurto } from "@/lib/format";
import { ETAPA, STATUS, type Order, type OrderStatus, type StatusEvent } from "@/lib/types";
import { useDestaques } from "@/lib/useDestaques";
import { useOrderStream } from "@/lib/useOrderStream";

type Filtro = OrderStatus | "Todos";

export default function PedidosPage() {
  const router = useRouter();
  const [pedidos, setPedidos] = useState<Order[] | null>(null);
  const [erro, setErro] = useState<string | null>(null);
  const [filtro, setFiltro] = useState<Filtro>("Todos");
  const { destaques, destacar } = useDestaques();

  // Cópia síncrona da lista, para comparar o que mudou sem efeitos dentro do setState.
  const atual = useRef<Order[] | null>(null);
  const aplicar = useCallback((lista: Order[]) => {
    atual.current = lista;
    setPedidos(lista);
  }, []);

  const recarregar = useCallback(async () => {
    try {
      const lista = await listOrders();
      const anterior = atual.current;
      if (anterior) {
        const antes = new Map(anterior.map((p) => [p.id, p.status]));
        lista.filter((p) => antes.get(p.id) !== p.status).forEach((p) => destacar(p.id));
      }
      aplicar(lista);
      setErro(null);
    } catch (e) {
      setErro(mensagemDeErro(e));
    }
  }, [aplicar, destacar]);

  const aoMudarStatus = useCallback(
    (evento: StatusEvent) => {
      const lista = atual.current;
      if (!lista) return;

      const existente = lista.find((p) => p.id === evento.pedidoId);
      if (!existente) {
        // Pedido novo (criado nesta ou em outra aba): entra no topo.
        aplicar([
          {
            id: evento.pedidoId,
            cliente: evento.cliente,
            produto: evento.produto,
            valor: evento.valor,
            status: evento.status,
            dataCriacao: evento.dataCriacao,
          },
          ...lista,
        ]);
      } else if (ETAPA[evento.status] > ETAPA[existente.status]) {
        aplicar(lista.map((p) => (p.id === evento.pedidoId ? { ...p, status: evento.status } : p)));
      } else {
        return; // Evento repetido ou atrasado.
      }
      destacar(evento.pedidoId);
    },
    [aplicar, destacar],
  );

  const modo = useOrderStream({ aoMudarStatus, recarregar });

  useEffect(() => {
    void recarregar();
  }, [recarregar]);

  const contagem = useMemo(() => {
    const porStatus = new Map<Filtro, number>([["Todos", pedidos?.length ?? 0]]);
    for (const s of STATUS) porStatus.set(s, pedidos?.filter((p) => p.status === s).length ?? 0);
    return porStatus;
  }, [pedidos]);

  const visiveis = useMemo(
    () => (filtro === "Todos" ? pedidos : pedidos?.filter((p) => p.status === filtro)) ?? [],
    [pedidos, filtro],
  );

  return (
    <>
      <section className="rounded-3xl bg-tinta-900 p-6 text-white shadow-xl shadow-tinta-950/15 sm:p-8">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <h1 className="text-3xl font-bold tracking-tight">Pedidos</h1>
            <p className="mt-2 text-white/65">O status de cada pedido é atualizado automaticamente.</p>
          </div>
          <IndicadorConexao modo={modo} />
        </div>
        <dl className="mt-6 grid grid-cols-2 gap-3 sm:grid-cols-4">
          <Resumo rotulo="Total" valor={pedidos ? contagem.get("Todos") : undefined} destaque />
          <Resumo
            rotulo="Em andamento"
            valor={pedidos ? (contagem.get("Pendente") ?? 0) + (contagem.get("Processando") ?? 0) : undefined}
          />
          <Resumo rotulo="Finalizados" valor={pedidos ? contagem.get("Finalizado") : undefined} />
          <Resumo rotulo="Falharam" valor={pedidos ? contagem.get("Falhou") : undefined} />
        </dl>
      </section>

      {erro && (
        <p
          role="alert"
          className="mt-6 rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-800"
        >
          {erro}
        </p>
      )}

      {pedidos === null && !erro && <Esqueleto />}

      {pedidos !== null && pedidos.length === 0 && (
        <div className="mt-8 rounded-2xl bg-white px-6 py-16 ring-1 ring-areia-200 text-center">
          <p className="text-4xl" aria-hidden>
            🛒
          </p>
          <h2 className="mt-3 font-semibold">Nenhum pedido ainda</h2>
          <p className="mt-1 text-sm text-zinc-600">Os pedidos feitos na loja aparecem aqui.</p>
          <Link
            href="/"
            className="mt-5 inline-block rounded-lg bg-tinta-900 px-4 py-2 text-sm font-semibold text-white hover:bg-tinta-700"
          >
            Ir para a loja
          </Link>
        </div>
      )}

      {pedidos !== null && pedidos.length > 0 && (
        <>
          <div role="group" aria-label="Filtrar por status" className="mt-6 flex flex-wrap gap-2">
            {(["Todos", ...STATUS] as Filtro[]).map((f) => (
              <button
                key={f}
                type="button"
                onClick={() => setFiltro(f)}
                aria-pressed={filtro === f}
                className={`rounded-full border px-3 py-1 text-sm font-medium transition-colors ${
                  filtro === f
                    ? "border-tinta-900 bg-tinta-900 text-white"
                    : "border-areia-300 bg-white text-tinta-800 hover:border-tinta-700"
                }`}
              >
                {f} <span className="tabular-nums opacity-60">{contagem.get(f)}</span>
              </button>
            ))}
          </div>

          {visiveis.length === 0 ? (
            <p className="mt-6 text-sm text-areia-700">Nenhum pedido com status {filtro}.</p>
          ) : (
            <>
              {/* Telas largas: tabela. */}
              <div className="mt-4 hidden overflow-hidden rounded-2xl bg-white shadow-sm ring-1 ring-areia-200 md:block">
                <table className="w-full text-left text-sm">
                  <thead className="border-b border-areia-200 bg-areia-50 text-xs uppercase tracking-wide text-zinc-500">
                    <tr>
                      <th scope="col" className="px-4 py-3 font-medium">Pedido</th>
                      <th scope="col" className="px-4 py-3 font-medium">Cliente</th>
                      <th scope="col" className="px-4 py-3 font-medium">Produto</th>
                      <th scope="col" className="px-4 py-3 text-right font-medium">Valor</th>
                      <th scope="col" className="px-4 py-3 font-medium">Status</th>
                      <th scope="col" className="px-4 py-3 font-medium">Criado em</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-zinc-100">
                    {visiveis.map((p) => (
                      <tr
                        key={`${p.id}-${destaques.get(p.id) ?? 0}`}
                        onClick={() => router.push(`/pedidos/${p.id}`)}
                        className={`cursor-pointer transition-colors hover:bg-areia-50 ${
                          destaques.has(p.id) ? "destaque" : ""
                        }`}
                      >
                        <td className="px-4 py-3">
                          <Link
                            href={`/pedidos/${p.id}`}
                            onClick={(e) => e.stopPropagation()}
                            className="font-mono text-xs text-zinc-500 underline-offset-2 hover:text-tinta-900 hover:underline"
                          >
                            #{idCurto(p.id)}
                          </Link>
                        </td>
                        <td className="max-w-48 truncate px-4 py-3 font-medium">{p.cliente}</td>
                        <td className="max-w-56 truncate px-4 py-3 text-zinc-700">{p.produto}</td>
                        <td className="px-4 py-3 text-right tabular-nums">{formatarValor(p.valor)}</td>
                        <td className="px-4 py-3">
                          <StatusBadge status={p.status} />
                        </td>
                        <td className="whitespace-nowrap px-4 py-3 tabular-nums text-zinc-600">
                          {formatarDataHora(p.dataCriacao)}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>

              {/* Celular: cartões. */}
              <ul className="mt-4 space-y-3 md:hidden">
                {visiveis.map((p) => (
                  <li key={`${p.id}-${destaques.get(p.id) ?? 0}`}>
                    <Link
                      href={`/pedidos/${p.id}`}
                      className={`block rounded-2xl bg-white p-4 shadow-sm ring-1 ring-areia-200 ${
                        destaques.has(p.id) ? "destaque" : ""
                      }`}
                    >
                      <div className="flex items-start justify-between gap-3">
                        <div className="min-w-0">
                          <p className="truncate font-medium">{p.produto}</p>
                          <p className="truncate text-sm text-zinc-600">{p.cliente}</p>
                        </div>
                        <StatusBadge status={p.status} />
                      </div>
                      <div className="mt-3 flex items-center justify-between text-sm">
                        <span className="font-semibold tabular-nums">{formatarValor(p.valor)}</span>
                        <span className="tabular-nums text-zinc-500">
                          {formatarDataHora(p.dataCriacao)}
                        </span>
                      </div>
                    </Link>
                  </li>
                ))}
              </ul>
            </>
          )}
        </>
      )}
    </>
  );
}

function Esqueleto() {
  return (
    <div className="mt-6 space-y-3" aria-hidden>
      {Array.from({ length: 4 }, (_, i) => (
        <div key={i} className="h-14 animate-pulse rounded-xl bg-areia-200" />
      ))}
    </div>
  );
}

function Resumo({ rotulo, valor, destaque }: { rotulo: string; valor?: number; destaque?: boolean }) {
  return (
    <div className="rounded-2xl bg-white/5 px-4 py-3 ring-1 ring-white/10">
      <dt className="text-xs font-medium uppercase tracking-wide text-white/55">{rotulo}</dt>
      <dd className={`mt-1 text-2xl font-bold tabular-nums ${destaque ? "text-acento-400" : "text-white"}`}>
        {valor ?? "–"}
      </dd>
    </div>
  );
}
