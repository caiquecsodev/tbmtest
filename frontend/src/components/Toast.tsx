"use client";

import { createContext, useCallback, useContext, useState, type ReactNode } from "react";

type TipoAviso = "sucesso" | "erro";

interface Aviso {
  id: number;
  tipo: TipoAviso;
  mensagem: string;
}

type Avisar = (aviso: { tipo: TipoAviso; mensagem: string }) => void;

const AvisoContext = createContext<Avisar>(() => {});

const DURACAO_MS = 5000;

/** Avisos rápidos no canto da tela. Fica no layout, então sobrevive à troca de página. */
export function ToastProvider({ children }: { children: ReactNode }) {
  const [avisos, setAvisos] = useState<Aviso[]>([]);

  const fechar = useCallback((id: number) => setAvisos((atual) => atual.filter((a) => a.id !== id)), []);

  const avisar = useCallback<Avisar>(
    ({ tipo, mensagem }) => {
      const id = Date.now() + Math.random();
      setAvisos((atual) => [...atual, { id, tipo, mensagem }]);
      setTimeout(() => fechar(id), DURACAO_MS);
    },
    [fechar],
  );

  return (
    <AvisoContext value={avisar}>
      {children}
      <div
        aria-live="polite"
        className="pointer-events-none fixed inset-x-4 bottom-4 z-50 flex flex-col items-end gap-2 sm:left-auto sm:right-6 sm:bottom-6"
      >
        {avisos.map((aviso) => (
          <div
            key={aviso.id}
            role={aviso.tipo === "erro" ? "alert" : "status"}
            className={`aviso pointer-events-auto flex w-full max-w-sm items-start gap-3 rounded-xl border px-4 py-3 text-sm shadow-lg ${
              aviso.tipo === "sucesso"
                ? "border-emerald-200 bg-white text-zinc-800"
                : "border-rose-200 bg-white text-zinc-800"
            }`}
          >
            <span
              aria-hidden
              className={`mt-0.5 grid size-5 shrink-0 place-items-center rounded-full text-xs font-bold text-white ${
                aviso.tipo === "sucesso" ? "bg-emerald-500" : "bg-rose-500"
              }`}
            >
              {aviso.tipo === "sucesso" ? "✓" : "!"}
            </span>
            <p className="flex-1 leading-5">{aviso.mensagem}</p>
            <button
              type="button"
              onClick={() => fechar(aviso.id)}
              className="-m-1 rounded p-1 text-zinc-400 hover:text-zinc-700"
              aria-label="Fechar aviso"
            >
              ✕
            </button>
          </div>
        ))}
      </div>
    </AvisoContext>
  );
}

export const useAviso = () => useContext(AvisoContext);
