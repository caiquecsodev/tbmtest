import type { Metadata } from "next";
import type { ReactNode } from "react";

export const metadata: Metadata = { title: "Pedidos" };

export default function PedidosLayout({ children }: { children: ReactNode }) {
  return children;
}
