import type { Metadata } from "next";
import type { ReactNode } from "react";

export const metadata: Metadata = { title: "Pergunte" };

export default function PergunteLayout({ children }: { children: ReactNode }) {
  return children;
}
