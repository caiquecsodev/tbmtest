"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useCallback, useEffect, useRef, useState } from "react";
import { IndicadorConexao } from "@/components/IndicadorConexao";
import { StatusBadge } from "@/components/StatusBadge";
import { ApiError, getHistory, getOrder, mensagemDeErro } from "@/lib/api";
import { formatarDataHora, formatarHora, formatarIntervalo, formatarValor, idCurto } from "@/lib/format";
import { ETAPA, type Order, type OrderStatus, type StatusEvent, type StatusHistoryEntry } from "@/lib/types";
import { useOrderStream } from "@/lib/useOrderStream";

type Estado = "carregando" | "pronto" | "nao-encontrado" | "erro";

const EXPLICACAO: Record<OrderStatus, string> = {
  Pendente: "Recebemos seu pedido. Em instantes ele começará a ser processado.",
  Processando: "Estamos processando seu pedido. Aguarde e acompanhe o andamento por aqui.",
  Finalizado: "Seu pedido foi concluído com sucesso. Obrigado por comprar na PokeShop!",
  Falhou:
    "Não foi possível concluir seu pedido. Nossa equipe já foi notificada e vai analisar o ocorrido.",
};

export default function DetalhePedidoPage() {
  const { id } = useParams<{ id: string }>();
  const [pedido, setPedido] = useState<Order | null>(null);
  const [historico, setHistorico] = useState<StatusHistoryEntry[]>([]);
  const [estado, setEstado] = useState<Estado>("carregando");
  const [erro, setErro] = useState<string | null>(null);
  // Muda a cada troca de status; usado na key do cartão para reiniciar a animação de destaque.
  const [versaoDestaque, setVersaoDestaque] = useState(0);

  const atual = useRef<Order | null>(null);

  const recarregar = useCallback(async () => {
    try {
      const [p, h] = await Promise.all([getOrder(id), getHistory(id)]);
      if (atual.current && atual.current.status !== p.status) {
        setVersaoDestaque((v) => v + 1);
      }
      atual.current = p;
      setPedido(p);
      setHistorico(h);
      setEstado("pronto");
      setErro(null);
    } catch (e) {
      if (e instanceof ApiError && e.status === 404) {
        setEstado("nao-encontrado");
      } else {
        setErro(mensagemDeErro(e));
        setEstado((anterior) => (anterior === "pronto" ? "pronto" : "erro"));
      }
    }
  }, [id]);

  const aoMudarStatus = useCallback(
    (evento: StatusEvent) => {
      const p = atual.current;
      if (evento.pedidoId !== id || !p || ETAPA[evento.status] <= ETAPA[p.status]) {
        return;
      }
      const novo = { ...p, status: evento.status };
      atual.current = novo;
      setPedido(novo);
      setHistorico((h) =>
        h.some((x) => x.status === evento.status) ? h : [...h, { status: evento.status, dataHora: evento.dataHora }],
      );
      setVersaoDestaque((v) => v + 1);
    },
    [id],
  );

  const modo = useOrderStream({ aoMudarStatus, recarregar });

  useEffect(() => {
    void recarregar();
  }, [recarregar]);

  return (
    <>
      <Link
        href="/pedidos"
        className="inline-flex items-center gap-1 text-sm font-medium text-areia-700 hover:text-tinta-900"
      >
        <span aria-hidden>←</span> Pedidos
      </Link>

      {estado === "carregando" && (
        <div className="mt-6 space-y-4" aria-hidden>
          <div className="h-9 w-64 animate-pulse rounded-lg bg-areia-200" />
          <div className="h-48 animate-pulse rounded-2xl bg-areia-200" />
        </div>
      )}

      {estado === "nao-encontrado" && (
        <div className="mt-8 rounded-2xl bg-white px-6 py-16 ring-1 ring-areia-200 text-center">
          <h1 className="text-xl font-semibold">Pedido não encontrado</h1>
          <p className="mt-1 text-sm text-zinc-600">
            Confira o endereço ou volte para a lista de pedidos.
          </p>
        </div>
      )}

      {erro && (
        <p
          role="alert"
          className="mt-6 rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-800"
        >
          {erro}
        </p>
      )}

      {estado === "pronto" && pedido && (
        <>
          <div className="mt-4 flex flex-wrap items-start justify-between gap-4 rounded-3xl bg-tinta-900 p-6 text-white shadow-xl shadow-tinta-950/15 sm:p-8">
            <div className="min-w-0">
              <p className="font-mono text-sm text-acento-300">Pedido #{idCurto(pedido.id)}</p>
              <h1 className="mt-1 break-words text-3xl font-bold tracking-tight">{pedido.produto}</h1>
              <p className="mt-2 text-white/65">
                {pedido.cliente} · {formatarValor(pedido.valor)}
              </p>
            </div>
            <IndicadorConexao modo={modo} />
          </div>

          <div className="mt-6 grid items-start gap-6 lg:grid-cols-[1fr_22rem]">
            <section
              key={versaoDestaque}
              aria-labelledby="status-atual"
              className={`rounded-2xl bg-white p-6 shadow-sm ring-1 ring-areia-200 ${
                versaoDestaque > 0 ? "destaque" : ""
              }`}
            >
              <div className="flex flex-wrap items-center justify-between gap-3">
                <h2 id="status-atual" className="text-sm font-medium text-zinc-500">
                  Status atual
                </h2>
                <StatusBadge status={pedido.status} grande />
              </div>
              <p className="mt-3 text-zinc-700" aria-live="polite">
                {EXPLICACAO[pedido.status]}
              </p>
              <Etapas status={pedido.status} />
            </section>

            <section
              aria-labelledby="dados"
              className="rounded-2xl bg-white p-6 shadow-sm ring-1 ring-areia-200"
            >
              <h2 id="dados" className="text-sm font-medium text-zinc-500">
                Dados do pedido
              </h2>
              <dl className="mt-4 space-y-3 text-sm">
                <Campo rotulo="Cliente" valor={pedido.cliente} />
                <Campo rotulo="Valor" valor={formatarValor(pedido.valor)} />
                <Campo rotulo="Criado em" valor={formatarDataHora(pedido.dataCriacao)} />
                <div>
                  <dt className="text-zinc-500">Identificador</dt>
                  <dd className="mt-0.5 break-all font-mono text-xs">{pedido.id}</dd>
                </div>
              </dl>
            </section>
          </div>

          <section
            aria-labelledby="historico"
            className="mt-6 rounded-2xl bg-white p-6 shadow-sm ring-1 ring-areia-200"
          >
            <h2 id="historico" className="text-sm font-medium text-zinc-500">
              Histórico de status
            </h2>
            <ol className="mt-4">
              {historico.map((h, i) => (
                <li key={`${h.status}-${h.dataHora}`} className="relative flex gap-4 pb-6 last:pb-0">
                  {i < historico.length - 1 && (
                    <span aria-hidden className="absolute left-[7px] top-5 h-full w-px bg-zinc-200" />
                  )}
                  <span
                    aria-hidden
                    className="relative mt-1 size-[15px] shrink-0 rounded-full border-4 border-white bg-zinc-400 ring-1 ring-zinc-300"
                  />
                  <div className="flex flex-1 flex-wrap items-center justify-between gap-x-4 gap-y-1">
                    <StatusBadge status={h.status} />
                    <span className="text-sm tabular-nums text-zinc-600">
                      {formatarHora(h.dataHora)}
                      {i > 0 && (
                        <span className="ml-2 text-zinc-400">
                          {formatarIntervalo(historico[i - 1].dataHora, h.dataHora)}
                        </span>
                      )}
                    </span>
                  </div>
                </li>
              ))}
            </ol>
          </section>
        </>
      )}
    </>
  );
}

function Campo({ rotulo, valor }: { rotulo: string; valor: string }) {
  return (
    <div>
      <dt className="text-zinc-500">{rotulo}</dt>
      <dd className="mt-0.5 break-words font-medium">{valor}</dd>
    </div>
  );
}

/** Pendente → Processando → Finalizado (ou Falhou), marcando até onde o pedido chegou. */
function Etapas({ status }: { status: OrderStatus }) {
  const final: OrderStatus = status === "Falhou" ? "Falhou" : "Finalizado";
  const etapas: OrderStatus[] = ["Pendente", "Processando", final];
  const atual = ETAPA[status];

  return (
    <ol className="mt-6 grid grid-cols-3 gap-2" aria-label="Etapas do processamento">
      {etapas.map((etapa, i) => {
        const concluida = i < atual || (i === atual && i === etapas.length - 1);
        const emAndamento = i === atual && !concluida;
        const cor =
          etapa === "Falhou" && i <= atual
            ? "bg-rose-500"
            : concluida
              ? "bg-emerald-500"
              : emAndamento
                ? etapa === "Pendente"
                  ? "bg-amber-500"
                  : "bg-sky-500"
                : "bg-zinc-200";
        return (
          <li key={etapa} aria-current={i === atual ? "step" : undefined}>
            <div className={`h-1.5 rounded-full ${cor} ${emAndamento ? "animate-pulse" : ""}`} />
            <p
              className={`mt-2 text-xs font-medium ${
                i <= atual ? "text-zinc-900" : "text-zinc-400"
              }`}
            >
              {etapa}
            </p>
          </li>
        );
      })}
    </ol>
  );
}
