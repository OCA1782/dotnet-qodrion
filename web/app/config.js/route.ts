// QODR-0162 — ÇALIŞMA ZAMANI yapılandırması. `NEXT_PUBLIC_*` değerleri build anında istemci paketine
// gömülür; port/host değişince imaj yeniden derlenmeden bu route istemciye yeni adresi verir.
// Sunucu ortam değişkeni: QODRION_API_BASE_URL (yoksa NEXT_PUBLIC_API_BASE_URL, sonra varsayılan).
export const dynamic = "force-dynamic";

export function GET() {
  const apiBaseUrl =
    process.env.QODRION_API_BASE_URL ?? process.env.NEXT_PUBLIC_API_BASE_URL ?? "http://localhost:8080";
  return new Response(`window.__QODRION_CONFIG__=${JSON.stringify({ apiBaseUrl })};`, {
    headers: { "Content-Type": "application/javascript; charset=utf-8", "Cache-Control": "no-store" },
  });
}
