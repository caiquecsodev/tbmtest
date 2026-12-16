"use client";

import { useCallback, useEffect, useRef, useState } from "react";

const DURACAO_MS = 2000;

/**
 * Marca itens que acabaram de mudar, por 2 segundos. O número de cada destaque muda a
 * cada marcação; usado na key do elemento, faz a animação recomeçar mesmo se ele já
 * estava destacado.
 */
export function useDestaques() {
  const [destaques, setDestaques] = useState<ReadonlyMap<string, number>>(new Map());
  const timers = useRef(new Map<string, ReturnType<typeof setTimeout>>());
  const contador = useRef(0);

  const destacar = useCallback((id: string) => {
    contador.current += 1;
    const numero = contador.current;
    setDestaques((atual) => new Map(atual).set(id, numero));

    clearTimeout(timers.current.get(id));
    timers.current.set(
      id,
      setTimeout(() => {
        timers.current.delete(id);
        setDestaques((atual) => {
          const proximo = new Map(atual);
          proximo.delete(id);
          return proximo;
        });
      }, DURACAO_MS),
    );
  }, []);

  useEffect(() => {
    const ativos = timers.current;
    return () => ativos.forEach(clearTimeout);
  }, []);

  return { destaques, destacar };
}
