/** Catálogo fixo da loja (a spec não pede cadastro de produtos). */
export interface Product {
  id: string;
  nome: string;
  preco: number;
  emoji: string;
  descricao: string;
  demonstracao?: boolean;
}

export const PRODUTOS: Product[] = [
  {
    id: "notebook",
    nome: "Notebook Pro 14",
    preco: 6499,
    emoji: "💻",
    descricao: "Tela de 14 polegadas, 16 GB de memória e SSD de 512 GB.",
  },
  {
    id: "monitor",
    nome: "Monitor 27\"",
    preco: 1899,
    emoji: "🖥️",
    descricao: "Painel IPS 2K, 144 Hz, com ajuste de altura.",
  },
  {
    id: "teclado",
    nome: "Teclado Mecânico",
    preco: 529,
    emoji: "⌨️",
    descricao: "Switches lineares, layout ABNT2 e iluminação RGB.",
  },
  {
    id: "fone",
    nome: "Fone Bluetooth",
    preco: 349.9,
    emoji: "🎧",
    descricao: "Cancelamento de ruído e 30 horas de bateria.",
  },
  {
    id: "mouse",
    nome: "Mouse sem Fio",
    preco: 159.9,
    emoji: "🖱️",
    descricao: "Sensor de 16.000 DPI e receptor USB-C.",
  },
  {
    id: "webcam",
    nome: "Webcam Full HD",
    preco: 289,
    emoji: "📷",
    descricao: "1080p a 60 fps, com microfone estéreo.",
  },
  {
    id: "cadeira",
    nome: "Cadeira Ergonômica",
    preco: 1299,
    emoji: "🪑",
    descricao: "Apoio lombar ajustável e encosto em tela.",
  },
  {
    // Precisa ter o mesmo nome de PRODUTO_QUE_FALHA no .env para o worker falhar de propósito.
    id: "defeito",
    nome: "Produto com defeito",
    preco: 9.9,
    emoji: "⚠️",
    descricao: "Sempre falha no processamento: mostra o retry, a DLQ e o status Falhou.",
    demonstracao: true,
  },
];
