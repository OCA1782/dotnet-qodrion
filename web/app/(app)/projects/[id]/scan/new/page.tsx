"use client";

import { use, useState } from "react";
import type { FormEvent } from "react";
import { useRouter } from "next/navigation";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { useStartScan } from "@/lib/queries/use-scan";

export default function NewScanPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params);
  const router = useRouter();
  const [path, setPath] = useState("");
  const [error, setError] = useState<string | null>(null);
  const startScan = useStartScan(id);

  async function handleSubmit(e: FormEvent) {
    e.preventDefault();
    setError(null);

    const result = await startScan.mutateAsync(path);

    if (result.status === 401) {
      router.replace("/login");
      return;
    }

    if (!result.ok || !result.data) {
      setError(result.message ?? "Scan başlatılamadı.");
      return;
    }

    router.push(`/scans/${result.data.id}`);
  }

  return (
    <div className="mx-auto max-w-lg">
      <Card>
        <CardHeader>
          <CardTitle>Yeni Scan</CardTitle>
          <CardDescription>
            Yalnızca local klasör veya local Git working copy yolu desteklenir. Kaynak kodunuz bu
            makineden dışarı çıkmaz; path yalnızca bu istekte kullanılır, hiçbir yerde saklanmaz.
            Şu an yalnızca "Full Scan" profili desteklenir.
          </CardDescription>
        </CardHeader>
        <CardContent>
          <form onSubmit={handleSubmit} className="flex flex-col gap-4">
            <label className="flex flex-col gap-1 text-sm">
              Local klasör yolu
              <Input
                value={path}
                onChange={(e) => setPath(e.target.value)}
                placeholder="C:\Projeler\OrnekProje"
                required
              />
            </label>

            {error && (
              <Alert variant="destructive">
                <AlertDescription>{error}</AlertDescription>
              </Alert>
            )}

            <Button type="submit" disabled={startScan.isPending}>
              {startScan.isPending ? "Başlatılıyor..." : "Full Scan Başlat"}
            </Button>
          </form>
        </CardContent>
      </Card>
    </div>
  );
}
