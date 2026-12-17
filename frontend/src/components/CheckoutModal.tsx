"use client";

import { useRouter } from "next/navigation";
import { useEffect, useRef, useState, type FormEvent } from "react";
import { ApiError, createOrder } from "@/lib/api";
import { formatarValor } from "@/lib/format";
import { validarNome } from "@/lib/nome";
import type { Product } from "@/lib/products";
import { useAviso } from "./Toast";

const CHAVE_NOME = "gestao-pedidos:ultimo-cliente";
const TAMANHO_MAXIMO = 200;

function lerUltimoNome(): string {
  try {
    return localStorage.getItem(CHAVE_NOME) ?? "";
  } catch {
    return "";
  }
}

function salvarUltimoNome(nome: string) {
  try {
    localStorage.setItem(CHAVE_NOME, nome);
  } catch {
    // Sem armazenamento (aba anônima, bloqueado): só não lembra o nome.
  }
}

/**
 * Checkout em modal: o produto e o valor já vêm preenchidos, o usuário só digita o nome.
 * Usa o <dialog> nativo, que já cuida de foco, Esc e acessibilidade.
 * Montado só quando há produto escolhido (o pai controla com a key).
 */
export function CheckoutModal({ produto, aoFechar }: { produto: Product; aoFechar: () => void }) {
  const dialogo = useRef<HTMLDialogElement>(null);
  const cliqueComecouNoFundo = useRef(false);
  const router = useRouter();
  const avisar = useAviso();

  const [cliente, setCliente] = useState(lerUltimoNome);
  const [erroCampo, setErroCampo] = useState<string | null>(null);
  const [erroGeral, setErroGeral] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  useEffect(() => {
    const d = dialogo.current;
    if (d && !d.open) {
      d.showModal();
    }
  }, []);

  const fechar = () => {
    if (!enviando) {
      dialogo.current?.close();
    }
  };

  async function confirmar(evento: FormEvent) {
    evento.preventDefault();
    if (enviando) {
      return;
    }

    const nome = cliente.trim().replace(/\s+/g, " ");
    const erroNome = validarNome(nome);
    if (erroNome) {
      setErroCampo(erroNome);
      return;
    }

    setEnviando(true);
    setErroCampo(null);
    setErroGeral(null);

    try {
      const pedido = await createOrder({ cliente: nome, produto: produto.nome, valor: produto.preco });
      salvarUltimoNome(pedido.cliente);
      avisar({ tipo: "sucesso", mensagem: `Pedido de ${pedido.produto} realizado! Acompanhe o andamento abaixo.` });
      router.push(`/pedidos/${pedido.id}`);
    } catch (erro) {
      if (erro instanceof ApiError && erro.fieldErrors.cliente) {
        setErroCampo(erro.fieldErrors.cliente[0]);
      } else if (erro instanceof ApiError) {
        const detalhes = Object.values(erro.fieldErrors).flat();
        setErroGeral(detalhes.length > 0 ? detalhes.join(" ") : erro.message);
      } else {
        setErroGeral("Não foi possível criar o pedido. Tente de novo.");
      }
      setEnviando(false);
    }
  }

  return (
    <dialog
      ref={dialogo}
      onClose={aoFechar}
      onCancel={(e) => {
        // Esc durante o envio não fecha: o pedido pode já ter sido criado.
        if (enviando) e.preventDefault();
      }}
      onMouseDown={(e) => {
        cliqueComecouNoFundo.current = e.target === e.currentTarget;
      }}
      onClick={(e) => {
        // Só fecha se o clique começou e terminou no fundo escuro. Assim, selecionar o nome
        // e soltar o mouse fora do modal não o fecha.
        if (cliqueComecouNoFundo.current && e.target === e.currentTarget) fechar();
      }}
      aria-labelledby="checkout-titulo"
      className="m-auto w-[calc(100%-2rem)] max-w-md overflow-hidden rounded-2xl bg-white p-0 text-zinc-900 shadow-2xl ring-1 ring-zinc-900/5 backdrop:bg-tinta-950/60 backdrop:backdrop-blur-sm"
    >
      <form onSubmit={confirmar} noValidate>
        <div className="flex items-center gap-4 bg-tinta-900 p-5 text-white">
          <span className="text-4xl" aria-hidden>
            {produto.emoji}
          </span>
          <div className="min-w-0">
            <p className="text-xs font-semibold uppercase tracking-widest text-acento-300">Finalizar compra</p>
            <h2 id="checkout-titulo" className="truncate text-lg font-semibold">
              {produto.nome}
            </h2>
          </div>
        </div>

        <div className="space-y-4 p-5">
          <div>
            <label htmlFor="checkout-cliente" className="block text-sm font-medium">
              Nome completo
            </label>
            <input
              id="checkout-cliente"
              name="cliente"
              autoFocus
              autoComplete="name"
              maxLength={TAMANHO_MAXIMO}
              value={cliente}
              onChange={(e) => {
                setCliente(e.target.value);
                setErroCampo(null);
              }}
              disabled={enviando}
              aria-invalid={erroCampo ? true : undefined}
              aria-describedby={erroCampo ? "checkout-cliente-erro" : undefined}
              placeholder="Ex.: Maria Silva"
              className="mt-1.5 block w-full rounded-lg border border-zinc-300 bg-white px-3 py-2 text-sm shadow-xs outline-none transition placeholder:text-zinc-400 focus:border-tinta-700 focus:ring-2 focus:ring-tinta-700/15 disabled:opacity-60 aria-invalid:border-rose-500 aria-invalid:focus:ring-rose-500/20"
            />
            {erroCampo && (
              <p id="checkout-cliente-erro" className="mt-1.5 text-sm text-rose-600">
                {erroCampo}
              </p>
            )}
          </div>

          <dl className="flex items-center justify-between rounded-lg bg-areia-100 px-3 py-2 text-sm">
            <dt className="text-zinc-600">Total</dt>
            <dd className="font-semibold tabular-nums">{formatarValor(produto.preco)}</dd>
          </dl>

          {erroGeral && (
            <p
              role="alert"
              className="rounded-lg border border-rose-200 bg-rose-50 px-3 py-2 text-sm text-rose-800"
            >
              {erroGeral}
            </p>
          )}
        </div>

        <div className="flex flex-col-reverse gap-2 border-t border-zinc-200 p-4 sm:flex-row sm:justify-end">
          <button
            type="button"
            onClick={fechar}
            disabled={enviando}
            className="rounded-lg px-4 py-2 text-sm font-medium text-zinc-700 hover:bg-zinc-100 disabled:opacity-50"
          >
            Cancelar
          </button>
          <button
            type="submit"
            disabled={enviando}
            className="inline-flex items-center justify-center gap-2 rounded-lg bg-tinta-900 px-4 py-2 text-sm font-semibold text-white shadow-sm hover:bg-tinta-700 disabled:opacity-70"
          >
            {enviando && (
              <span
                aria-hidden
                className="size-4 animate-spin rounded-full border-2 border-current border-r-transparent"
              />
            )}
            {enviando ? "Enviando…" : "Confirmar pedido"}
          </button>
        </div>
      </form>
    </dialog>
  );
}
