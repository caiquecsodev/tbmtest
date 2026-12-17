import type { Metadata } from "next";
import type { ReactNode } from "react";
import { Header } from "@/components/Header";
import { ToastProvider } from "@/components/Toast";
import "./globals.css";

export const metadata: Metadata = {
  title: { default: "PokeShop", template: "%s · PokeShop" },
  description: "Crie pedidos e acompanhe o processamento assíncrono em tempo real.",
};

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="pt-BR">
      <body className="flex min-h-dvh flex-col bg-areia-100 text-tinta-900 antialiased">
        <ToastProvider>
          <Header />
          <main className="mx-auto w-full max-w-6xl flex-1 px-4 py-8 sm:px-6 sm:py-10">{children}</main>
          <footer className="bg-tinta-950 text-sm">
            <div className="mx-auto w-full max-w-6xl px-4 py-6 sm:px-6">
              <p className="font-semibold text-white">PokeShop</p>
            </div>
          </footer>
        </ToastProvider>
      </body>
    </html>
  );
}
