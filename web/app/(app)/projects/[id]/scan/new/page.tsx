"use client";

import { use, useState } from "react";
import type { FormEvent } from "react";
import { useRouter } from "next/navigation";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Checkbox } from "@/components/ui/checkbox";
import { InfoHint } from "@/components/ui/info-hint";
import { Input } from "@/components/ui/input";
import { useAvailableAnalyzers, useStartScan } from "@/lib/queries/use-scan";

export default function NewScanPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params);
  const router = useRouter();
  const [path, setPath] = useState("");
  const [selectedAnalyzers, setSelectedAnalyzers] = useState<string[]>([]);
  const [timeoutSeconds, setTimeoutSeconds] = useState("");
  const [incrementalScan, setIncrementalScan] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const startScan = useStartScan(id);
  const availableAnalyzers = useAvailableAnalyzers();

  function toggleAnalyzer(name: string, checked: boolean) {
    setSelectedAnalyzers((prev) => (checked ? [...prev, name] : prev.filter((n) => n !== name)));
  }

  async function handleSubmit(e: FormEvent) {
    e.preventDefault();
    setError(null);

    const parsedTimeout = timeoutSeconds.trim() === "" ? undefined : Number(timeoutSeconds);
    const result = await startScan.mutateAsync({
      path,
      enabledAnalyzers: selectedAnalyzers.length > 0 ? selectedAnalyzers : undefined,
      timeoutSeconds: parsedTimeout,
      incrementalScan,
    });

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

            <div className="flex flex-col gap-2 text-sm">
              <span className="inline-flex items-center gap-1">
                Analyzer seçimi (boş bırakılırsa tümü çalışır)
                <InfoHint text="Her analyzer belirli bir konuya odaklanır: ör. GitleaksSecretScanner gizli bilgi/şifre arar, LegacyDotNetAnalyzer eski .NET sürümlerini tespit eder, RoslynArchitectureAnalyzer katman ihlallerini bulur. Belirli bir konuya odaklanmak için burada seçim yapabilirsiniz; aksi halde hepsi çalışır." />
              </span>
              <div className="flex flex-col gap-2 rounded-md border p-3">
                {availableAnalyzers.isLoading && (
                  <span className="text-muted-foreground text-xs">Yükleniyor...</span>
                )}
                {availableAnalyzers.data?.data?.map((name) => (
                  <label key={name} className="flex items-center gap-2">
                    <Checkbox
                      checked={selectedAnalyzers.includes(name)}
                      onCheckedChange={(checked) => toggleAnalyzer(name, checked === true)}
                    />
                    {name}
                  </label>
                ))}
              </div>
            </div>

            <label className="flex flex-col gap-1 text-sm">
              <span className="inline-flex items-center gap-1">
                Zaman aşımı (saniye, opsiyonel — 10-3600 arası)
                <InfoHint text="Tarama bu süreyi aşarsa durdurulur. Boş bırakılırsa varsayılan zaman aşımı kullanılır. Çok büyük repolarda yetersiz kalırsa artırabilirsiniz." />
              </span>
              <Input
                type="number"
                min={10}
                max={3600}
                value={timeoutSeconds}
                onChange={(e) => setTimeoutSeconds(e.target.value)}
                placeholder="Örn. 300"
              />
            </label>

            <label className="flex items-center gap-2 text-sm">
              <Checkbox checked={incrementalScan} onCheckedChange={(checked) => setIncrementalScan(checked === true)} />
              <span className="inline-flex items-center gap-1">
                Incremental (değişmemiş dosyaları atla, varsa önceki taramaya göre)
                <InfoHint text="Yalnızca bu projenin daha önce tamamlanmış bir taraması varsa ve yalnızca değişen dosyaları yeniden analiz etmek isterseniz işaretleyin — daha hızlı sonuç verir. İlk taramada (referans yoksa) bu seçenek otomatik olarak tam taramaya döner." />
              </span>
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
