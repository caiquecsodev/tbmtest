"use client";

import { useEffect, useRef, useState } from "react";
import { API_URL } from "./api";
import type { StatusEvent } from "./types";

/**
 * conectando: abrindo a conexão SSE pela primeira vez.
 * tempo-real: recebendo eventos de /orders/stream.
 * consultando: a conexão caiu; a tela consulta a API a cada 3 s até ela voltar.
 */
export type ModoAtualizacao = "conectando" | "tempo-real" | "consultando";

const INTERVALO_CONSULTA_MS = 3000;
const ESPERA_RECONEXAO_MS = 5000;

interface Opcoes {
  /** Chamado a cada mudança de status de qualquer pedido. */
  aoMudarStatus: (evento: StatusEvent) => void;
  /** Recarrega os dados da API: no modo de consulta e quando eventos podem ter se perdido. */
  recarregar: () => void;
}

/**
 * Atualização em tempo real com plano B: usa Server-Sent Events e, se a conexão cair,
 * consulta a API a cada 3 segundos enquanto tenta reconectar.
 */
export function useOrderStream({ aoMudarStatus, recarregar }: Opcoes): ModoAtualizacao {
  const [modo, setModo] = useState<ModoAtualizacao>("conectando");

  // Sempre a versão mais recente dos callbacks, sem reabrir a conexão quando eles mudam.
  const callbacks = useRef({ aoMudarStatus, recarregar });
  useEffect(() => {
    callbacks.current = { aoMudarStatus, recarregar };
  });

  useEffect(() => {
    let fonte: EventSource | null = null;
    let timerReconexao: ReturnType<typeof setTimeout> | undefined;
    let caiu = false;
    let encerrado = false;

    const conectar = () => {
      fonte = new EventSource(`${API_URL}/orders/stream`);

      fonte.addEventListener("conectado", () => {
        setModo("tempo-real");
        // Voltou depois de cair: busca o que mudou enquanto estava desconectado.
        if (caiu) {
          callbacks.current.recarregar();
        }
        caiu = false;
      });

      fonte.addEventListener("status", (e) => {
        try {
          callbacks.current.aoMudarStatus(JSON.parse((e as MessageEvent<string>).data) as StatusEvent);
        } catch {
          // Evento malformado: ignora; a próxima consulta corrige o estado.
        }
      });

      fonte.addEventListener("resincronizar", () => callbacks.current.recarregar());

      fonte.onerror = () => {
        caiu = true;
        setModo("consultando");
        // CONNECTING: o navegador já está tentando de novo. CLOSED: ele desistiu; reabre na mão.
        if (fonte?.readyState === EventSource.CLOSED && !encerrado) {
          fonte.close();
          timerReconexao = setTimeout(conectar, ESPERA_RECONEXAO_MS);
        }
      };
    };

    conectar();

    return () => {
      encerrado = true;
      clearTimeout(timerReconexao);
      fonte?.close();
    };
  }, []);

  // Plano B: sem tempo real, consulta a API a cada 3 segundos.
  useEffect(() => {
    if (modo !== "consultando") {
      return;
    }
    const timer = setInterval(() => callbacks.current.recarregar(), INTERVALO_CONSULTA_MS);
    return () => clearInterval(timer);
  }, [modo]);

  return modo;
}
