import type { Metadata } from "next";
import Script from "next/script";
import "./globals.css";
import { QueryProvider } from "@/lib/query-provider";

export const metadata: Metadata = {
  title: "Qodrion",
  description: "Software governance for AI-era engineering",
};

export default function RootLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return (
    <html lang="tr">
      <head>
        {/* QODR-0162 — çalışma zamanı yapılandırması (API adresi); hidrasyondan önce yüklenir. */}
        <Script src="/config.js" strategy="beforeInteractive" />
      </head>
      <body className="font-sans antialiased">
        <QueryProvider>{children}</QueryProvider>
      </body>
    </html>
  );
}
