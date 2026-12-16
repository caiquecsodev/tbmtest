"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";

const LINKS = [
  { href: "/", rotulo: "Loja" },
  { href: "/pedidos", rotulo: "Pedidos" },
  { href: "/pergunte", rotulo: "Pergunte" },
];

/** Menu escuro e fixo no topo: contrasta com o fundo areia em qualquer página e rolagem. */
export function Header() {
  const pathname = usePathname();

  return (
    <header className="sticky top-0 z-40 bg-tinta-900 text-white shadow-lg shadow-tinta-950/20">
      <div className="mx-auto flex h-16 w-full max-w-6xl items-center justify-between gap-4 px-4 sm:px-6">
        <Link href="/" className="flex items-center gap-2.5 font-semibold tracking-tight">
          <span className="grid size-8 place-items-center rounded-lg bg-acento-400 text-sm font-extrabold text-tinta-950">
            PS
          </span>
          <span className="hidden text-lg sm:inline">PokeShop</span>
        </Link>

        <nav aria-label="Principal" className="flex items-center gap-1">
          {LINKS.map(({ href, rotulo }) => {
            const ativo = href === "/" ? pathname === "/" : pathname.startsWith(href);
            return (
              <Link
                key={href}
                href={href}
                aria-current={ativo ? "page" : undefined}
                className={`rounded-lg px-3 py-2 text-sm font-semibold transition-colors ${
                  ativo
                    ? "bg-acento-400 text-tinta-950"
                    : "text-white/75 hover:bg-white/10 hover:text-white"
                }`}
              >
                {rotulo}
              </Link>
            );
          })}
        </nav>
      </div>
    </header>
  );
}
