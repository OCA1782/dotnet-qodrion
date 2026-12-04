"use client";

import { use, useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { BackLink } from "@/components/ui/back-link";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { FindingDetailDialog } from "@/components/findings/finding-detail-dialog";
import { SeverityBadge } from "@/components/findings/severity-badge";
import { GateBadge } from "@/components/scans/gate-badge";
import { BuildTestSummary, RiskFactorGrid } from "@/components/scans/risk-factor-grid";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { isApprover } from "@/lib/roles";
import { cn } from "@/lib/utils";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useScan } from "@/lib/queries/use-scan";
import { useOverrideGateBlock, useScanRiskScore } from "@/lib/queries/use-project-scans";
import { useScanFindings, useScanFindingsHeatmap } from "@/lib/queries/use-findings";
import type { FindingsHeatmapCell } from "@/lib/api";

const CATEGORIES = [
  "Architecture",
  "Security",
  "ConfigDependency",
  "Maintainability",
  "Test",
  "DockerCi",
  "Legacy",
];
const SEVERITIES = ["Critical", "High", "Medium", "Low"] as const;

const SEVERITY_CELL_CLASSNAME: Record<(typeof SEVERITIES)[number], (count: number) => string> = {
  Critical: (count) =>
    count === 0
      ? "bg-muted/30 text-muted-foreground"
      : count <= 2
        ? "bg-red-100 text-red-800 dark:bg-red-950 dark:text-red-300"
        : "bg-red-300 text-red-900 dark:bg-red-900 dark:text-red-100",
  High: (count) =>
    count === 0
      ? "bg-muted/30 text-muted-foreground"
      : count <= 2
        ? "bg-orange-100 text-orange-800 dark:bg-orange-950 dark:text-orange-300"
        : "bg-orange-300 text-orange-900 dark:bg-orange-900 dark:text-orange-100",
  Medium: (count) =>
    count === 0
      ? "bg-muted/30 text-muted-foreground"
      : count <= 2
        ? "bg-amber-100 text-amber-800 dark:bg-amber-950 dark:text-amber-300"
        : "bg-amber-300 text-amber-900 dark:bg-amber-900 dark:text-amber-100",
  Low: (count) =>
    count === 0
      ? "bg-muted/30 text-muted-foreground"
      : "bg-slate-100 text-slate-800 dark:bg-slate-800 dark:text-slate-300",
};

function buildHeatmap(cells: FindingsHeatmapCell[]) {
  const grid = new Map<string, Record<string, number>>();
  for (const category of CATEGORIES) {
    grid.set(category, { Critical: 0, High: 0, Medium: 0, Low: 0 });
  }
  for (const cell of cells) {
    const row = grid.get(cell.category);
    if (row && cell.severity in row) {
      row[cell.severity] += cell.count;
    }
  }
  return grid;
}

export default function RiskDashboardPage({ params }: { params: Promise<{ scanId: string }> }) {
  const { scanId } = use(params);
  const riskScoreQuery = useScanRiskScore(scanId, true);
  const scanQuery = useScan(scanId);
  const scan = scanQuery.data?.ok ? scanQuery.data.data : undefined;
  const heatmapQuery = useScanFindingsHeatmap(scanId);
  const currentUser = useCurrentUser();
  const overrideGate = useOverrideGateBlock(scanId);

  const [showOverrideForm, setShowOverrideForm] = useState(false);
  const [reason, setReason] = useState("");
  const [validHours, setValidHours] = useState("24");
  const [overrideError, setOverrideError] = useState<string | null>(null);
  const [selectedCell, setSelectedCell] = useState<{ category: string; severity: string } | null>(null);
  const [selectedFindingId, setSelectedFindingId] = useState<string | null>(null);

  const cells = heatmapQuery.data?.ok ? (heatmapQuery.data.data ?? []) : [];
  const heatmap = buildHeatmap(cells);
  const canOverride = isApprover(currentUser.data?.ok ? currentUser.data.data?.role : undefined);
  const riskScore = riskScoreQuery.data?.ok ? riskScoreQuery.data.data : null;

  async function handleOverride() {
    setOverrideError(null);
    if (!reason.trim()) {
      setOverrideError("Gerekçe (Reason) zorunludur.");
      return;
    }
    const hours = Number(validHours);
    if (!Number.isInteger(hours) || hours < 1 || hours > 72) {
      setOverrideError("Geçerlilik süresi 1-72 saat arasında olmalıdır.");
      return;
    }

    const result = await overrideGate.mutateAsync({ reason: reason.trim(), validHours: hours });
    if (!result.ok) {
      setOverrideError(result.message ?? "Override başarısız oldu.");
      return;
    }
    setShowOverrideForm(false);
    setReason("");
  }

  return (
    <div className="mx-auto max-w-4xl">
      <BackLink href={`/scans/${scanId}`} label="Scan Sonucuna Dön" />
      <h1 className="mb-6 text-2xl font-semibold">Risk Dashboard</h1>

      <GuideBanner>
        <p>
          Risk skorunu, kategori/severity dağılımını (heatmap) ve gerekirse bir{" "}
          <strong>Break-Glass override</strong>&apos;u bir arada görürsünüz. Break-Glass, yalnızca gate
          Block durumundayken ve Approver rolündeyken kullanılabilir; gerçek risk skorunu
          DEĞİŞTİRMEZ, yalnızca denetlenebilir bir istisna kaydı (gerekçe + süre sınırlı) oluşturarak
          ilerlemenize izin verir.
        </p>
      </GuideBanner>

      {riskScoreQuery.isLoading && <Skeleton className="h-40 w-full" />}

      {riskScoreQuery.data && !riskScoreQuery.data.ok && (
        <Alert variant="destructive">
          <AlertDescription>{riskScoreQuery.data.message ?? "Risk skoru yüklenemedi."}</AlertDescription>
        </Alert>
      )}

      {riskScore && (
        <Card className="mb-4">
          <CardHeader>
            <div className="flex items-center justify-between">
              <CardTitle>Risk Skoru</CardTitle>
              <GateBadge gateResult={riskScore.gateResult} overallScore={riskScore.overallScore} />
            </div>
          </CardHeader>
          <CardContent className="flex flex-col gap-4">
            <RiskFactorGrid score={riskScore} />
            {scan?.buildTest && <BuildTestSummary result={scan.buildTest} />}

            {riskScore.isGateOverridden && (
              <Alert>
                <AlertDescription>
                  Bu Block gate, {riskScore.gateOverrideExpiresAtUtc &&
                    new Date(riskScore.gateOverrideExpiresAtUtc).toLocaleString("tr-TR")} tarihine kadar
                  geçerli bir Break-Glass override ile aşıldı. Gerekçe: {riskScore.gateOverrideReason}
                </AlertDescription>
              </Alert>
            )}

            {riskScore.gateResult === "Block" && !riskScore.isGateOverridden && canOverride && (
              <div className="flex flex-col gap-2 rounded-md border p-3">
                {!showOverrideForm ? (
                  <span className="inline-flex w-fit items-center gap-1">
                    <Button size="sm" variant="destructive" onClick={() => setShowOverrideForm(true)}>
                      Break-Glass Override
                    </Button>
                    <InfoHint text="Acil durumlarda, onaylı bir gerekçeyle Block sonucunu geçici olarak (en fazla 72 saat) aşmanızı sağlar. Bu bir 'hile' değildir: audit log'a SecurityGateBypassed olayı olarak yazılır ve risk skorunun kendisini değiştirmez — yalnızca ilerlemenize izin veren ayrı bir kayıttır." />
                  </span>
                ) : (
                  <div className="flex flex-col gap-2">
                    <label className="flex flex-col gap-1 text-sm">
                      Gerekçe
                      <Input value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Gerekçe" required />
                    </label>
                    <label className="flex flex-col gap-1 text-sm">
                      Geçerlilik süresi (saat, 1-72)
                      <Input
                        type="number"
                        min={1}
                        max={72}
                        value={validHours}
                        onChange={(e) => setValidHours(e.target.value)}
                      />
                    </label>
                    {overrideError && <p className="text-xs text-destructive">{overrideError}</p>}
                    <div className="flex justify-end gap-2">
                      <Button size="sm" variant="outline" onClick={() => setShowOverrideForm(false)}>
                        Vazgeç
                      </Button>
                      <Button size="sm" variant="destructive" onClick={handleOverride} disabled={overrideGate.isPending}>
                        Override&apos;ı Onayla
                      </Button>
                    </div>
                  </div>
                )}
              </div>
            )}
          </CardContent>
        </Card>
      )}

      <Card>
        <CardHeader>
          <CardTitle className="inline-flex items-center gap-1">
            Kategori × Severity Heatmap
            <InfoHint text="Her hücre, o kategori+severity kombinasyonundaki bulgu sayısını gösterir. Renk koyulaştıkça (2'den fazla bulgu) o alanda birikme olduğu anlamına gelir — önceliklendirme için hangi kategoride yoğunlaşmanız gerektiğini hızlıca gösterir. Dolu bir hücreye tıklayarak o bulguların dosya/satır bilgisini görebilirsiniz." />
          </CardTitle>
        </CardHeader>
        <CardContent>
          {heatmapQuery.isLoading && <Skeleton className="h-64 w-full" />}

          {!heatmapQuery.isLoading && (
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead>
                  <tr>
                    <th className="p-2 text-left font-medium text-muted-foreground">Category</th>
                    {SEVERITIES.map((severity) => (
                      <th key={severity} className="p-2 text-center font-medium text-muted-foreground">
                        {severity}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {CATEGORIES.map((category) => {
                    const row = heatmap.get(category)!;
                    return (
                      <tr key={category}>
                        <td className="p-2 font-medium">{category}</td>
                        {SEVERITIES.map((severity) => {
                          const count = row[severity];
                          const isSelected =
                            selectedCell?.category === category && selectedCell.severity === severity;
                          return (
                            <td key={severity} className="p-1 text-center">
                              <button
                                type="button"
                                disabled={count === 0}
                                onClick={() => setSelectedCell(isSelected ? null : { category, severity })}
                                className={cn(
                                  "w-full rounded-md py-2 font-medium transition-all",
                                  SEVERITY_CELL_CLASSNAME[severity](count),
                                  count > 0 && "cursor-pointer hover:brightness-95",
                                  count === 0 && "cursor-default",
                                  isSelected && "ring-2 ring-primary ring-offset-1",
                                )}
                              >
                                {count}
                              </button>
                            </td>
                          );
                        })}
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}
        </CardContent>
      </Card>

      {selectedCell && (
        <HeatmapCellDrillDown
          scanId={scanId}
          category={selectedCell.category}
          severity={selectedCell.severity}
          onSelectFinding={setSelectedFindingId}
        />
      )}

      <FindingDetailDialog
        findingId={selectedFindingId}
        scanId={scanId}
        onOpenChange={(open) => !open && setSelectedFindingId(null)}
      />
    </div>
  );
}

function HeatmapCellDrillDown({
  scanId,
  category,
  severity,
  onSelectFinding,
}: {
  scanId: string;
  category: string;
  severity: string;
  onSelectFinding: (findingId: string) => void;
}) {
  const findingsQuery = useScanFindings(scanId, { category, severity, take: 50 });
  const findings = findingsQuery.data?.ok ? (findingsQuery.data.data ?? []) : [];

  return (
    <Card className="mt-4">
      <CardHeader>
        <CardTitle className="inline-flex items-center gap-1 text-base">
          {category} × {severity} bulguları ({findings.length})
          <InfoHint text="Bu bulguların gerçek kaynak kod içeriği (git diff benzeri bir görünüm) gösterilmez — Qodrion, gizlilik ilkesi gereği kaynak kodu veya secret değerlerini hiçbir zaman kalıcı olarak saklamaz; yalnızca dosya yolu, satır aralığı ve kanıt hash'i tutulur. Tam detay ve remediation önerisi için bir satıra tıklayın." />
        </CardTitle>
      </CardHeader>
      <CardContent className="px-0">
        {findingsQuery.isLoading && (
          <div className="flex flex-col gap-2 px-6">
            <Skeleton className="h-8 w-full" />
            <Skeleton className="h-8 w-full" />
          </div>
        )}

        {!findingsQuery.isLoading && findings.length === 0 && (
          <p className="px-6 text-sm text-muted-foreground">Bulgu bulunamadı.</p>
        )}

        {!findingsQuery.isLoading && findings.length > 0 && (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Rule</TableHead>
                <TableHead>Title</TableHead>
                <TableHead>Severity</TableHead>
                <TableHead>Dosya / Satır</TableHead>
                <TableHead />
              </TableRow>
            </TableHeader>
            <TableBody>
              {findings.map((finding) => (
                <TableRow key={finding.id} className="cursor-pointer" onClick={() => onSelectFinding(finding.id)}>
                  <TableCell className="font-mono text-xs">{finding.ruleId}</TableCell>
                  <TableCell className="font-medium">{finding.title}</TableCell>
                  <TableCell>
                    <SeverityBadge severity={finding.severity} />
                  </TableCell>
                  <TableCell className="max-w-72 truncate text-xs text-muted-foreground">
                    {finding.filePath}
                    {finding.lineStart && `:${finding.lineStart}${finding.lineEnd ? `-${finding.lineEnd}` : ""}`}
                  </TableCell>
                  <TableCell className="text-right text-xs text-primary">Detay →</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </CardContent>
    </Card>
  );
}
