import type { ModoAtualizacao } from "@/lib/useOrderStream";

const MODOS: Record<ModoAtualizacao, { texto: string; ponto: string; dica: string }> = {
  conectando: {
    texto: "Conectando…",
    ponto: "bg-zinc-400",
    dica: "Abrindo a conexão de tempo real com a API.",
  },
  "tempo-real": {
    texto: "Tempo real",
    ponto: "bg-emerald-500",
    dica: "As mudanças de status chegam assim que acontecem (Server-Sent Events).",
  },
  consultando: {
    texto: "Atualizando a cada 3 s",
    ponto: "bg-amber-500 animate-pulse",
    dica: "A conexão de tempo real caiu. A tela consulta a API a cada 3 segundos enquanto tenta reconectar.",
  },
};

export function IndicadorConexao({ modo }: { modo: ModoAtualizacao }) {
  const { texto, ponto, dica } = MODOS[modo];
  return (
    <span
      title={dica}
      role="status"
      className="inline-flex items-center gap-2 rounded-full border border-zinc-200 bg-white px-3 py-1 text-xs font-medium text-zinc-600"
    >
      <span className={`size-2 rounded-full ${ponto}`} aria-hidden />
      {texto}
    </span>
  );
}
