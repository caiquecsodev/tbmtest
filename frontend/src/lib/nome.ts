/**
 * Mesmas regras de NomeCliente.cs (domínio), para avisar antes de enviar.
 * A API continua sendo quem decide: esta checagem só evita uma ida e volta.
 */
const VOGAIS = /[aeiouy]/;

function semAcento(texto: string) {
  return texto.normalize("NFD").replace(/\p{Mn}/gu, "");
}

function letras(parte: string) {
  return parte.replace(/[^\p{L}]/gu, "");
}

export function validarNome(nome: string): string | null {
  const limpo = nome.trim().replace(/\s+/g, " ");
  if (!limpo) return "Digite seu nome e sobrenome.";
  if (!/^[\p{L} '’-]+$/u.test(limpo)) return "Use só letras no nome, sem números ou símbolos.";

  const partes = limpo.split(" ");
  if (partes.length < 2) return "Informe nome e sobrenome.";
  if (letras(partes[0]).length < 2 || letras(partes[partes.length - 1]).length < 2) {
    return "Nome e sobrenome devem ter pelo menos 2 letras cada.";
  }

  const base = semAcento(limpo.toLowerCase());
  const letraRepetida = /(\p{L})\1\1/u.test(base);
  const palavraSemVogal = base.split(" ").some((p) => letras(p).length >= 2 && !VOGAIS.test(p));
  if (letraRepetida || palavraSemVogal) return "Esse nome não parece válido. Confira o que foi digitado.";

  return null;
}
