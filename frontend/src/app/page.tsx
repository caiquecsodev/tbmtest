"use client";

import Link from "next/link";
import { useState } from "react";
import { CheckoutModal } from "@/components/CheckoutModal";
import { formatarValor } from "@/lib/format";
import { PRODUTOS, type Product } from "@/lib/products";

const PASSOS = [
  { numero: "1", titulo: "Escolha", texto: "Selecione o produto e informe seu nome." },
  { numero: "2", titulo: "Confirme", texto: "O pedido é registrado na hora e entra na fila." },
  { numero: "3", titulo: "Acompanhe", texto: "Veja cada mudança de status ao vivo." },
];

export default function LojaPage() {
  const [escolhido, setEscolhido] = useState<Product | null>(null);

  return (
    <>
      <section className="grid gap-8 overflow-hidden rounded-3xl bg-tinta-900 p-6 text-white shadow-xl shadow-tinta-950/15 sm:p-10 lg:grid-cols-[1.3fr_1fr] lg:items-center">
        <div>
          <p className="inline-flex rounded-full bg-acento-400/15 px-3 py-1 text-xs font-semibold uppercase tracking-widest text-acento-300">
            Tecnologia com entrega acompanhada
          </p>
          <h1 className="mt-4 text-3xl font-bold tracking-tight sm:text-5xl">
            Bem-vindo à <span className="text-acento-400">PokeShop</span>
          </h1>
          <p className="mt-4 max-w-xl text-white/70 sm:text-lg">
            Escolha um produto e finalize sua compra. Depois, acompanhe cada etapa do seu pedido em tempo real.
          </p>
          <div className="mt-6 flex flex-wrap gap-3">
            <a
              href="#produtos"
              className="rounded-lg bg-acento-400 px-5 py-2.5 text-sm font-semibold text-tinta-950 transition hover:bg-acento-300"
            >
              Ver produtos
            </a>
            <Link
              href="/pedidos"
              className="rounded-lg border border-white/20 px-5 py-2.5 text-sm font-semibold text-white transition hover:bg-white/10"
            >
              Meus pedidos
            </Link>
          </div>
        </div>

        <ol className="grid gap-3" aria-label="Como funciona">
          {PASSOS.map((p) => (
            <li key={p.numero} className="flex items-start gap-4 rounded-2xl bg-white/5 p-4 ring-1 ring-white/10">
              <span className="grid size-9 shrink-0 place-items-center rounded-full bg-acento-400 text-sm font-bold text-tinta-950">
                {p.numero}
              </span>
              <div>
                <p className="font-semibold">{p.titulo}</p>
                <p className="text-sm text-white/60">{p.texto}</p>
              </div>
            </li>
          ))}
        </ol>
      </section>

      <div id="produtos" className="mt-12 flex scroll-mt-24 items-end justify-between gap-4">
        <div>
          <h2 className="text-2xl font-bold tracking-tight">Produtos</h2>
          <p className="mt-1 text-areia-700">Clique em um produto para comprar.</p>
        </div>
        <span className="rounded-full bg-areia-200 px-3 py-1 text-sm font-medium text-areia-700">
          {PRODUTOS.length} itens
        </span>
      </div>

      <ul className="mt-6 grid grid-cols-1 gap-5 sm:grid-cols-2 lg:grid-cols-4">
        {PRODUTOS.map((produto) => (
          <li key={produto.id}>
            {/* O botão "Comprar" cobre o cartão inteiro (after:inset-0): clicar em qualquer ponto abre o checkout. */}
            <article className="group relative flex h-full flex-col overflow-hidden rounded-2xl bg-white shadow-sm ring-1 ring-areia-200 transition hover:-translate-y-1 hover:shadow-xl hover:shadow-tinta-950/10 has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-tinta-900">
              <div className="relative m-2 mb-0 grid h-36 place-items-center rounded-xl bg-areia-100">
                <span className="text-6xl transition-transform group-hover:scale-110" aria-hidden>
                  {produto.emoji}
                </span>
                {produto.demonstracao && (
                  <span className="absolute left-2 top-2 rounded-full bg-tinta-900 px-2 py-0.5 text-[11px] font-medium text-acento-300">
                    Demonstração
                  </span>
                )}
              </div>
              <div className="flex flex-1 flex-col p-4">
                <h3 className="font-semibold">{produto.nome}</h3>
                <p className="mt-1 flex-1 text-sm text-zinc-600">{produto.descricao}</p>
                <div className="mt-4 flex items-center justify-between border-t border-areia-200 pt-3">
                  <span className="text-lg font-bold tabular-nums text-tinta-900">{formatarValor(produto.preco)}</span>
                  <button
                    type="button"
                    onClick={() => setEscolhido(produto)}
                    aria-label={`Comprar ${produto.nome}`}
                    className="rounded-lg bg-tinta-900 px-3.5 py-1.5 text-sm font-semibold text-white outline-none transition after:absolute after:inset-0 after:content-[''] group-hover:bg-acento-400 group-hover:text-tinta-950"
                  >
                    Comprar
                  </button>
                </div>
              </div>
            </article>
          </li>
        ))}
      </ul>

      {escolhido && <CheckoutModal key={escolhido.id} produto={escolhido} aoFechar={() => setEscolhido(null)} />}
    </>
  );
}
