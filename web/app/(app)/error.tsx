"use client";

import { useEffect } from "react";

import { Button } from "@/components/ui/button";

/**
 * QODR-0163 — beklenmeyen bir render hatasında beyaz ekran yerine anlaşılır bir hata ve "Tekrar dene".
 * (Next.js route-segment error boundary.)
 */
export default function RootError({ error, reset }: { error: Error & { digest?: string }; reset: () => void }) {
  useEffect(() => {
    console.error("Beklenmeyen arayüz hatası:", error);
  }, [error]);

  return (
    <div className="mx-auto flex min-h-[50vh] max-w-md flex-col items-center justify-center gap-4 p-6 text-center" role="alert">
      <h2 className="text-xl font-semibold">Beklenmeyen bir hata oluştu</h2>
      <p className="text-sm text-muted-foreground">
        Sayfa yüklenirken bir sorun çıktı. Tekrar deneyebilirsiniz; sorun sürerse sayfayı yenileyin.
        {error.digest ? ` (Referans: ${error.digest})` : ""}
      </p>
      <Button onClick={reset}>Tekrar dene</Button>
    </div>
  );
}
