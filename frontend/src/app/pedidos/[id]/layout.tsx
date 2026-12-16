import type { Metadata } from "next";
import type { ReactNode } from "react";

export const metadata: Metadata = { title: "Detalhe do pedido" };

export default function DetalheLayout({ children }: { children: ReactNode }) {
  return children;
}
