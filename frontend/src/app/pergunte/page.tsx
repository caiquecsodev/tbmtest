"use client";

import { useEffect, useRef, useState, type FormEvent } from "react";
import { ApiError, getStatusIa, perguntar } from "@/lib/api";
import type { ConsultaFeita, StatusIa } from "@/lib/types";

const TAMANHO_MAXIMO = 500;

const SUGESTOES = [
  "Quantos pedidos estão pendentes?",
  "Qual o valor total dos pedidos finalizados?",
  "Qual o tempo médio de processamento?",
  "Qual o produto mais pedido?",
  "Quantos pedidos temos hoje?",
  "Qual o valor total de pedidos finalizados este mês?",
  "Quantas pessoas chamadas Maria fizeram pedidos?",
];

/** Nome amigável de cada função que a IA pode chamar. */
const NOMES: Record<string, string> = {
  contar_pedidos: "Contar pedidos",
  somar_valores: "Somar valores",
  tempo_medio_processamento: "Tempo de processamento",
  resumo_por_status: "Resumo por status",
  produtos_mais_pedidos: "Produtos mais pedidos",
  clientes_por_nome: "Clientes por nome",
};

interface Conversa {
  id: number;
  pergunta: string;
  resposta?: string;
  consultas?: ConsultaFeita[];
  erro?: string;
}

export default function PerguntePage() {
  const [status, setStatus] = useState<StatusIa | null>(null);
  const [pergunta, setPergunta] = useState("");
  const [conversas, setConversas] = useState<Conversa[]>([]);
  const [enviando, setEnviando] = useState(false);
  const campo = useRef<HTMLTextAreaElement>(null);

  useEffect(() => {
    getStatusIa()
      .then(setStatus)
      .catch(() => setStatus({ habilitado: false, provedor: "", modelo: "" }));
  }, []);

  const desligado = status !== null && !status.habilitado;

  async function enviar(texto: string) {
    const p = texto.trim();
    if (!p || enviando || desligado) return;

    const id = Date.now();
    setConversas((c) => [{ id, pergunta: p }, ...c]);
    setPergunta("");
    setEnviando(true);

    try {
      const r = await perguntar(p);
      setConversas((c) => c.map((x) => (x.id === id ? { ...x, resposta: r.resposta, consultas: r.consultas } : x)));
    } catch (e) {
      const erro =
        e instanceof ApiError
          ? (Object.values(e.fieldErrors).flat()[0] ?? e.message)
          : "Algo deu errado. Tente de novo.";
      setConversas((c) => c.map((x) => (x.id === id ? { ...x, erro } : x)));
    } finally {
      setEnviando(false);
      campo.current?.focus();
    }
  }

  function aoEnviar(evento: FormEvent) {
    evento.preventDefault();
    void enviar(pergunta);
  }

  return (
    <div className="mx-auto max-w-3xl">
      <section className="rounded-3xl bg-tinta-900 p-6 text-white shadow-xl shadow-tinta-950/15 sm:p-8">
        <p className="inline-flex rounded-full bg-acento-400/15 px-3 py-1 text-xs font-semibold uppercase tracking-widest text-acento-300">
          Assistente com IA
        </p>
        <h1 className="mt-3 text-3xl font-bold tracking-tight">Pergunte</h1>
        <p className="mt-2 text-white/65">
          Pergunte sobre os pedidos em linguagem natural. A IA escolhe uma consulta pronta, a API a executa no banco
          e a resposta usa só os números que voltaram de lá.
        </p>
        {status?.habilitado && (
          <p className="mt-3 text-xs text-white/45">
            Modelo: <span className="font-mono text-white/70">{status.modelo}</span> via {status.provedor}
          </p>
        )}
      </section>

      {desligado && (
        <div
          role="status"
          className="mt-6 rounded-xl border border-amber-200 bg-amber-50 px-4 py-3 text-sm text-amber-900"
        >
          <p className="font-semibold">Módulo de IA desligado</p>
          <p className="mt-1">
            Para ligar, crie uma chave gratuita em{" "}
            <a href="https://console.groq.com/keys" target="_blank" rel="noreferrer" className="underline">
              console.groq.com/keys
            </a>
            , defina <code className="rounded bg-amber-100 px-1">IA_API_KEY</code>{" "}
            no <code className="rounded bg-amber-100 px-1">.env</code> e reinicie a API (
            <code className="rounded bg-amber-100 px-1">docker compose up -d api</code>). O resto do
            sistema funciona normalmente sem ela.
          </p>
        </div>
      )}

      <form onSubmit={aoEnviar} className="mt-6">
        <label htmlFor="pergunta" className="sr-only">
          Sua pergunta
        </label>
        <div className="rounded-2xl border border-areia-300 bg-white p-2 shadow-sm focus-within:border-tinta-700 focus-within:ring-2 focus-within:ring-tinta-700/15">
          <textarea
            id="pergunta"
            ref={campo}
            rows={2}
            maxLength={TAMANHO_MAXIMO}
            value={pergunta}
            onChange={(e) => setPergunta(e.target.value)}
            onKeyDown={(e) => {
              // Enter envia; Shift+Enter quebra a linha.
              if (e.key === "Enter" && !e.shiftKey) {
                e.preventDefault();
                void enviar(pergunta);
              }
            }}
            disabled={desligado}
            placeholder="Ex.: Quantos pedidos foram finalizados hoje?"
            className="block w-full resize-none bg-transparent px-2 py-1.5 text-base outline-none placeholder:text-zinc-400 disabled:cursor-not-allowed disabled:opacity-60"
          />
          <div className="flex items-center justify-between gap-3 px-2 pt-1">
            <span className="text-xs tabular-nums text-zinc-400">
              {pergunta.length}/{TAMANHO_MAXIMO}
            </span>
            <button
              type="submit"
              disabled={desligado || enviando || !pergunta.trim()}
              className="inline-flex items-center gap-2 rounded-lg bg-tinta-900 px-4 py-2 text-sm font-semibold text-white hover:bg-tinta-700 disabled:cursor-not-allowed disabled:opacity-50"
            >
              {enviando && (
                <span aria-hidden className="size-4 animate-spin rounded-full border-2 border-current border-r-transparent" />
              )}
              Perguntar
            </button>
          </div>
        </div>
      </form>

      <div className="mt-4 flex flex-wrap gap-2" aria-label="Sugestões de perguntas">
        {SUGESTOES.map((s) => (
          <button
            key={s}
            type="button"
            onClick={() => void enviar(s)}
            disabled={desligado || enviando}
            className="rounded-full border border-areia-300 bg-white px-3 py-1 text-sm text-tinta-800 transition hover:border-tinta-900 hover:bg-tinta-900 hover:text-white disabled:cursor-not-allowed disabled:opacity-50"
          >
            {s}
          </button>
        ))}
      </div>

      <ol className="mt-8 space-y-4" aria-live="polite">
        {conversas.map((c) => (
          <li
            key={c.id}
            className="rounded-2xl bg-white p-5 shadow-sm ring-1 ring-areia-200"
          >
            <p className="font-medium">{c.pergunta}</p>

            {!c.resposta && !c.erro && (
              <p className="mt-3 flex items-center gap-2 text-sm text-zinc-500">
                <span aria-hidden className="size-4 animate-spin rounded-full border-2 border-current border-r-transparent" />
                Consultando os pedidos…
              </p>
            )}

            {c.erro && (
              <p role="alert" className="mt-3 text-sm text-rose-700">
                {c.erro}
              </p>
            )}

            {c.resposta && (
              <>
                <p className="mt-3 whitespace-pre-line text-zinc-800">{c.resposta}</p>
                {c.consultas && c.consultas.length > 0 && <Consultas consultas={c.consultas} />}
              </>
            )}
          </li>
        ))}
      </ol>
    </div>
  );
}

/** "Como cheguei nisso": as funções chamadas, com os filtros e os números que voltaram do banco. */
function Consultas({ consultas }: { consultas: ConsultaFeita[] }) {
  return (
    <details className="group mt-4 rounded-xl bg-areia-50 text-sm ring-1 ring-areia-200">
      <summary className="cursor-pointer select-none px-3 py-2 font-medium text-zinc-600 marker:text-zinc-400">
        Como cheguei nessa resposta ({consultas.length} {consultas.length === 1 ? "consulta" : "consultas"})
      </summary>
      <ul className="space-y-3 px-3 pb-3">
        {consultas.map((c, i) => (
          <li key={i}>
            <p className="font-medium text-zinc-800">
              {NOMES[c.ferramenta] ?? c.ferramenta}
              <span className="ml-2 font-mono text-xs font-normal text-zinc-500">{c.ferramenta}</span>
            </p>
            <pre className="mt-1 overflow-x-auto rounded-lg bg-white p-2 font-mono text-xs leading-5 text-zinc-700 ring-1 ring-zinc-200">
              {JSON.stringify(c.resultado, null, 2)}
            </pre>
          </li>
        ))}
      </ul>
    </details>
  );
}
