"use client";

import Link from "next/link";

import { GateBadge } from "@/components/scans/gate-badge";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import type { ScanRunResponse } from "@/lib/api";
import { useScanFindings, useScanFindingsHeatmap } from "@/lib/queries/use-findings";
import { useScanRiskScore } from "@/lib/queries/use-project-scans";

const SEVERITY_ORDER = ["Critical", "High", "Medium", "Low", "Info"];
const SEVERITY_LABEL: Record<string, string> = {
  Critical: "Kritik",
  High: "Yüksek",
  Medium: "Orta",
  Low: "Düşük",
  Info: "Bilgi",
};
const SEVERITY_CLASS: Record<string, string> = {
  Critical: "border-destructive/40 bg-destructive/10 text-destructive",
  High: "border-orange-500/40 bg-orange-500/10 text-orange-700 dark:text-orange-400",
  Medium: "border-amber-500/40 bg-amber-500/10 text-amber-700 dark:text-amber-400",
  Low: "border-sky-500/40 bg-sky-500/10 text-sky-700 dark:text-sky-400",
  Info: "border-border bg-muted text-muted-foreground",
};
const TERMINAL = new Set(["Completed", "PartialCompleted", "Failed", "Cancelled"]);

const GATE_GUIDANCE: Record<string, string> = {
  Block:
    "Gate BLOCK: bu projede birleştirmeyi/yayını engelleyen bulgular var. Önce Kritik ve Yüksek bulguları açıp her birinin durumunu belirleyin (inceleme, yanlış pozitif, kabul edilen risk…), düzeltme planı oluşturun, düzelttikten sonra yeniden tarayın.",
  Warn: "Gate WARN: engelleyici değil ama dikkat gerektiren bulgular var. Kritik/Yüksek bulguları gözden geçirip yeniden taramadan önce düzeltmeyi planlayın.",
  Pass: "Gate PASS: politika ihlali yok. Yine de bulguları gözden geçirip rapor oluşturabilirsiniz.",
};

function formatDuration(start: string | null, end: string | null): string | null {
  if (!start || !end) return null;
  const seconds = Math.max(0, Math.round((new Date(end).getTime() - new Date(start).getTime()) / 1000));
  return seconds < 60 ? `${seconds} sn` : `${Math.floor(seconds / 60)} dk ${seconds % 60} sn`;
}

const SCORED = new Set(["Completed", "PartialCompleted"]);

/**
 * Listelenen bulguların ORTAK klasör önekini atar (ör. "/host-projects/…/P02_X/appsettings.json:6" →
 * "appsettings.json:6"); konteyner yolu gürültüsünü azaltır. En az dosya adı kalır; ortak önek yoksa değişmez.
 */
export function relativizePaths(paths: string[]): string[] {
  const split = paths.map((p) => p.replace(/\\/g, "/").split("/"));
  if (split.length === 0) return paths;
  let common = 0;
  const maxCommon = Math.min(...split.map((s) => s.length - 1)); // son parça (dosya adı) hep kalır
  while (common < maxCommon && split.every((s) => s[common] === split[0][common])) {
    common++;
  }
  return split.map((s) => s.slice(common).join("/"));
}

/** Projenin son taramasının özeti: durum, risk skoru/gate kararı, önceki taramaya göre değişim, dağılım, öne çıkan bulgular. */
export function LatestScanCard({ scan, previousScan }: { scan: ScanRunResponse; previousScan?: ScanRunResponse }) {
  const scored = SCORED.has(scan.status);
  const riskQuery = useScanRiskScore(scan.id, scored);
  const previousRiskQuery = useScanRiskScore(previousScan?.id, !!previousScan && SCORED.has(previousScan.status));
  const heatmapQuery = useScanFindingsHeatmap(scan.id);

  const counts = new Map<string, number>();
  const categories = new Map<string, number>();
  for (const cell of heatmapQuery.data?.ok ? (heatmapQuery.data.data ?? []) : []) {
    counts.set(cell.severity, (counts.get(cell.severity) ?? 0) + cell.count);
    categories.set(cell.category, (categories.get(cell.category) ?? 0) + cell.count);
  }
  const total = [...counts.values()].reduce((a, b) => a + b, 0);
  const topSeverity = SEVERITY_ORDER.find((s) => (counts.get(s) ?? 0) > 0);
  const topFindingsQuery = useScanFindings(scan.id, { severity: topSeverity, take: 5 });
  const topFindings =
    topSeverity && topFindingsQuery.data?.ok ? (topFindingsQuery.data.data ?? []) : [];

  const risk = riskQuery.data?.ok ? riskQuery.data.data : null;
  const previousRisk = previousRiskQuery.data?.ok ? previousRiskQuery.data.data : null;
  const delta = risk && previousRisk ? risk.overallScore - previousRisk.overallScore : null;
  const shownPaths = relativizePaths(topFindings.map((f) => f.filePath));
  const duration = formatDuration(scan.startedAtUtc, scan.finishedAtUtc);

  return (
    <Card className="mb-6">
      <CardHeader>
        <div className="flex flex-wrap items-center justify-between gap-2">
          <CardTitle>Son Tarama Sonucu</CardTitle>
          {risk && <GateBadge gateResult={risk.gateResult} overallScore={risk.overallScore} />}
        </div>
        <CardDescription>
          {new Date(scan.createdAtUtc).toLocaleString("tr-TR")} · {scan.scanMode}
          {duration ? ` · ${duration}` : ""}
          {scan.branch ? ` · ${scan.branch}` : ""}
        </CardDescription>
      </CardHeader>
      <CardContent className="flex flex-col gap-4">
        {!TERMINAL.has(scan.status) && (
          <Alert>
            <AlertDescription>
              Tarama devam ediyor ({scan.status}). Bu sayfa kendiliğinden güncellenir; bitince sonuç burada görünür.
            </AlertDescription>
          </Alert>
        )}

        {scan.status === "Failed" && (
          <Alert variant="destructive">
            <AlertDescription>
              Tarama başarısız oldu. Yol erişilebilir mi (tarama köklerinden birinin altında mı) kontrol edip yeniden deneyin;
              ayrıntı için taramanın sayfasını açın.
            </AlertDescription>
          </Alert>
        )}

        {scored && riskQuery.isLoading && <Skeleton className="h-16 w-full" />}

        {risk && (
          <div className="flex flex-col gap-3">
            <div className="flex items-center gap-4 rounded-lg border bg-muted/20 p-4">
              <div className="text-4xl font-bold tabular-nums">{risk.overallScore}</div>
              <div className="flex flex-col gap-1 text-sm text-muted-foreground">
                <span>Genel risk skoru (0-100). {GATE_GUIDANCE[risk.gateResult] ?? ""}</span>
                {delta !== null && previousRisk && (
                  <span
                    className={
                      delta > 0
                        ? "font-medium text-destructive"
                        : delta < 0
                          ? "font-medium text-success"
                          : "font-medium text-foreground"
                    }
                  >
                    Önceki taramaya göre: {previousRisk.overallScore} → {risk.overallScore}{" "}
                    {delta > 0 ? `(+${delta}, kötüleşti)` : delta < 0 ? `(${delta}, iyileşti)` : "(değişmedi)"}
                  </span>
                )}
              </div>
            </div>

            {risk.gates && risk.gates.length > 0 && (
              <ul className="flex flex-col gap-1.5">
                {risk.gates.map((g) => (
                  <li key={g.gate} className="flex flex-wrap items-baseline gap-2 text-sm">
                    <Badge variant={g.result === "Block" ? "destructive" : "outline"}>{g.result}</Badge>
                    <span className="font-medium">{g.gate}</span>
                    <span className="text-muted-foreground">{g.reason}</span>
                  </li>
                ))}
              </ul>
            )}
          </div>
        )}

        {scored && (
          <div className="flex flex-col gap-2">
            <p className="text-sm font-medium">
              Bulgular {heatmapQuery.isLoading ? "" : `(${total})`}
            </p>
            {total === 0 && !heatmapQuery.isLoading ? (
              <p className="text-sm text-muted-foreground">Bu taramada bulgu çıkmadı.</p>
            ) : (
              <div className="flex flex-wrap gap-2">
                {SEVERITY_ORDER.filter((s) => (counts.get(s) ?? 0) > 0).map((s) => (
                  <span
                    key={s}
                    className={`rounded-md border px-2.5 py-1 text-sm font-medium ${SEVERITY_CLASS[s]}`}
                  >
                    {SEVERITY_LABEL[s]}: {counts.get(s)}
                  </span>
                ))}
              </div>
            )}
            {categories.size > 0 && (
              <p className="text-xs text-muted-foreground">
                Kategoriler:{" "}
                {[...categories.entries()]
                  .sort((a, b) => b[1] - a[1])
                  .map(([name, count]) => `${name} ${count}`)
                  .join(" · ")}
              </p>
            )}
          </div>
        )}

        {topFindings.length > 0 && (
          <div className="flex flex-col gap-1.5">
            <p className="text-sm font-medium">En önemli bulgular ({SEVERITY_LABEL[topSeverity!]})</p>
            <ul className="flex flex-col divide-y rounded-md border">
              {topFindings.map((f, index) => (
                <li key={f.id} className="flex flex-col gap-0.5 px-3 py-2 text-sm">
                  <span className="font-medium">{f.title}</span>
                  <span className="text-xs text-muted-foreground" title={f.filePath}>
                    {f.ruleId} · {shownPaths[index]}
                    {f.lineStart ? `:${f.lineStart}` : ""}
                  </span>
                </li>
              ))}
            </ul>
            {total > topFindings.length && (
              <p className="text-xs text-muted-foreground">
                İlk {topFindings.length} bulgu gösteriliyor; hepsi için &quot;Tüm bulgular&quot;a gidin. Dosya yolları ortak
                klasör öneki çıkarılarak kısaltıldı (tamamı için üzerine gelin).
              </p>
            )}
          </div>
        )}

        <div className="flex flex-wrap gap-2">
          <Button asChild>
            <Link href={`/scans/${scan.id}`}>Tarama sonucunu aç →</Link>
          </Button>
          {scored && (
            <>
              <Button asChild variant="outline">
                <Link href={`/scans/${scan.id}/findings`}>Tüm bulgular</Link>
              </Button>
              <Button asChild variant="outline">
                <Link href={`/scans/${scan.id}/risk-dashboard`}>Risk dashboard</Link>
              </Button>
              <Button asChild variant="outline">
                <Link href={`/scans/${scan.id}/reports`}>Raporlar</Link>
              </Button>
            </>
          )}
        </div>
      </CardContent>
    </Card>
  );
}
