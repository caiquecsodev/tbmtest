"use client";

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
      <section className="rounded-2xl bg-tinta-900 p-4 text-white shadow-xl shadow-tinta-950/15 sm:p-6">
        <h1 className="text-xl font-bold tracking-tight sm:text-3xl">
          Bem-vindo à <span className="text-acento-400">PokeShop</span>
        </h1>
        <p className="mt-1 text-sm text-white/70 sm:text-base">
          Compre e acompanhe seu pedido em tempo real.
        </p>

        {/* No celular os passos ficam escondidos para os produtos aparecerem logo na abertura. */}
        <ol className="mt-4 hidden gap-3 sm:grid sm:grid-cols-3" aria-label="Como funciona">
          {PASSOS.map((p) => (
            <li key={p.numero} className="flex items-start gap-3 rounded-xl bg-white/5 p-3 ring-1 ring-white/10">
              <span className="grid size-7 shrink-0 place-items-center rounded-full bg-acento-400 text-xs font-bold text-tinta-950">
                {p.numero}
              </span>
              <div>
                <p className="text-sm font-semibold">{p.titulo}</p>
                <p className="text-xs text-white/60">{p.texto}</p>
              </div>
            </li>
          ))}
        </ol>
      </section>

      <div className="mt-5 sm:mt-8">
        <h2 className="text-xl font-bold tracking-tight sm:text-2xl">Produtos</h2>
        <p className="mt-1 text-sm text-areia-700 sm:text-base">Clique em um produto para comprar.</p>
        <span className="mt-2 inline-block rounded-full bg-areia-200 px-3 py-1 text-xs font-medium text-areia-700 sm:text-sm">
          {PRODUTOS.length} itens
        </span>
      </div>

      <ul className="mt-4 grid grid-cols-1 gap-5 sm:grid-cols-2 lg:grid-cols-4">
        {PRODUTOS.map((produto) => (
          <li key={produto.id}>
            {/* O botão "Comprar" cobre o cartão inteiro (after:inset-0): clicar em qualquer ponto abre o checkout. */}
            <article className="group relative flex h-full flex-col overflow-hidden rounded-2xl bg-white shadow-sm ring-1 ring-areia-200 transition hover:-translate-y-1 hover:shadow-xl hover:shadow-tinta-950/10 has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-tinta-900">
              <div className="relative m-2 mb-0 grid h-24 sm:h-36 place-items-center rounded-xl bg-areia-100">
                <span className="text-5xl sm:text-6xl transition-transform group-hover:scale-110" aria-hidden>
                  {produto.emoji}
                </span>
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
