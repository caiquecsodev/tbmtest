import Link from "next/link";

export default function NotFound() {
  return (
    <div className="py-16 text-center">
      <p className="font-mono text-sm text-areia-700">404</p>
      <h1 className="mt-2 text-2xl font-semibold tracking-tight">Página não encontrada</h1>
      <Link
        href="/"
        className="mt-6 inline-block rounded-lg bg-tinta-900 px-4 py-2 text-sm font-semibold text-white hover:bg-tinta-700"
      >
        Voltar para a loja
      </Link>
    </div>
  );
}
