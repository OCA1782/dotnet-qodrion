"use client";

import Link from "next/link";
import { use } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { BackLink } from "@/components/ui/back-link";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { GateBadge } from "@/components/scans/gate-badge";
import { ScanReportsPanel } from "@/components/reports/scan-reports-panel";
import { ModernizationRoadmapControl } from "@/components/scans/modernization-roadmap-control";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { WorkflowPageHeader } from "@/components/workflow-page-header";
import { canManageProjects } from "@/lib/roles";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useScanFindings } from "@/lib/queries/use-findings";
import { useScanRiskScore } from "@/lib/queries/use-project-scans";
import { useCancelScan, useScan } from "@/lib/queries/use-scan";

const IN_PROGRESS_STATUSES = new Set(["Queued", "DiscoveryRunning", "AnalyzerRunning", "RiskScoring"]);
const SCORED_STATUSES = new Set(["Completed", "PartialCompleted"]);

function parseFailureReason(scoreSummaryJson: string | null): string | null {
  if (!scoreSummaryJson) return null;
  try {
    const parsed = JSON.parse(scoreSummaryJson) as { reason?: string };
    return parsed.reason ?? null;
  } catch {
    return null;
  }
}

function scanWorkflowProps(status: string, projectId: string, scanId: string, canManage: boolean) {
  const base = { here: 3 as const, projectId, scanId };
  if (IN_PROGRESS_STATUSES.has(status)) {
    return {
      ...base,
      next: 3 as const,
      nextLabel: "Devam ediyor",
      message: "Tarama çalışıyor; sonuç hazır olunca bu sayfa kendiliğinden güncellenir.",
    };
  }
  if (status === "Failed" || status === "Cancelled") {
    return {
      ...base,
      next: 2 as const,
      message: `Tarama ${status === "Failed" ? "başarısız oldu" : "iptal edildi"}; yeniden deneyin.`,
      action: canManage ? { label: "Yeniden Dene →", href: `/projects/${projectId}/scan/new` } : undefined,
    };
  }
  return base; // sıradaki adım ve yönlendirme, yapılanlara göre şerit tarafından hesaplanır
}

export default function ScanDetailPage({ params }: { params: Promise<{ scanId: string }> }) {
  const { scanId } = use(params);
  const scanQuery = useScan(scanId);
  const currentUser = useCurrentUser();
  const cancelScan = useCancelScan(scanId);
  const canManage = Boolean(currentUser.data?.ok && canManageProjects(currentUser.data.data?.role));

  if (scanQuery.isLoading) {
    return (
      <div className="mx-auto max-w-4xl">
        <Skeleton className="h-8 w-64" />
      </div>
    );
  }

  if (!scanQuery.data?.ok || !scanQuery.data.data) {
    return (
      <div className="mx-auto max-w-4xl">
        <BackLink label="Geri Dön" />
        <Alert variant="destructive">
          <AlertDescription>{scanQuery.data?.message ?? "Scan bulunamadı."}</AlertDescription>
        </Alert>
      </div>
    );
  }

  const scan = scanQuery.data.data;

  return (
    <div className="mx-auto max-w-4xl">
      <WorkflowPageHeader
        backHref={`/projects/${scan.projectId}`}
        backLabel="Projeye Dön"
        title="Scan Sonucu"
        confirmLabel={SCORED_STATUSES.has(scan.status) ? "Risk skorunu okudum" : undefined}
        actions={<Badge variant={scan.status === "Failed" ? "destructive" : "secondary"}>{scan.status}</Badge>}
        {...scanWorkflowProps(scan.status, scan.projectId, scanId, canManage)}
      />

      <GuideBanner>
        <p>
          Bu ekran, bir taramanın ürettiği <strong>risk skorunu</strong>, <strong>bulguları</strong>{" "}
          ve <strong>rapor/remediation</strong> seçeneklerini bir araya getirir. Devam etmeden önce
          Risk Skoru kartındaki Gate sonucuna (Pass/Warn/Block) bakın — Block, Critical+Security
          bulgu varlığında veya skor eşiği aşıldığında otomatik olarak tetiklenir.
        </p>
      </GuideBanner>

      {IN_PROGRESS_STATUSES.has(scan.status) && (
        <Card>
          <CardContent className="flex flex-col items-center gap-2 py-10 text-center">
            <p>Scan çalışıyor: {scan.status}</p>
            <p className="text-sm text-muted-foreground">
              Bu sayfa 2 saniyede bir otomatik güncellenir.
            </p>
            {canManage && (
              <Button
                variant="outline"
                size="sm"
                className="mt-2"
                disabled={cancelScan.isPending}
                onClick={() => cancelScan.mutate()}
              >
                {cancelScan.isPending ? "İptal ediliyor..." : "İptal Et"}
              </Button>
            )}
          </CardContent>
        </Card>
      )}

      {scan.status === "Failed" && (
        <Alert variant="destructive">
          <AlertDescription className="flex flex-col gap-2">
            <span>
              Scan başarısız oldu.
              {parseFailureReason(scan.scoreSummaryJson) && (
                <> Sebep: {parseFailureReason(scan.scoreSummaryJson)}</>
              )}
            </span>
            {canManage && (
              <Button asChild variant="outline" size="sm" className="w-fit">
                <Link href={`/projects/${scan.projectId}/scan/new`}>Yeniden Dene</Link>
              </Button>
            )}
          </AlertDescription>
        </Alert>
      )}

      {scan.status === "Cancelled" && (
        <Alert>
          <AlertDescription>Scan iptal edildi.</AlertDescription>
        </Alert>
      )}

      {SCORED_STATUSES.has(scan.status) && <RiskScoreOverview scanId={scanId} />}
      {SCORED_STATUSES.has(scan.status) && <ReportSection scanId={scanId} />}
      {SCORED_STATUSES.has(scan.status) && <ModernizationRoadmapSection scanId={scanId} />}
    </div>
  );
}

function ModernizationRoadmapSection({ scanId }: { scanId: string }) {
  const currentUser = useCurrentUser();
  const canGenerate = Boolean(currentUser.data?.ok && canManageProjects(currentUser.data.data?.role));

  // QODR-0087 — LegacyObsolescenceIndex, sabit/nötr bir "build ortamı"
  // faktörü (%15, varsayılan 50) içerdiği için hiç Legacy bulgusu
  // olmadığında bile 0'dan büyük çıkar; bu yüzden risk skorunu değil,
  // gerçek Legacy kategorisi bulgu varlığını (mevcut findings
  // endpoint'i, take=1) kontrol ediyoruz.
  const legacyFindingsQuery = useScanFindings(scanId, { category: "Legacy", take: 1 });
  const hasLegacyFindings = Boolean(legacyFindingsQuery.data?.ok && (legacyFindingsQuery.data.data?.length ?? 0) > 0);

  if (!canGenerate || !hasLegacyFindings) {
    return null;
  }

  return (
    <Card className="mt-6">
      <CardHeader>
        <CardTitle className="inline-flex items-center gap-1">
          Modernization Roadmap
          <InfoHint text="Taramada Legacy kategorisinde bulgu bulunduğunda görünür. Eski .NET sürümü/desen envanterine göre AI destekli, adım adım bir modernizasyon planı önerisi üretir — otomatik uygulanmaz, yalnızca bir öneridir." />
        </CardTitle>
      </CardHeader>
      <CardContent>
        <ModernizationRoadmapControl scanId={scanId} />
      </CardContent>
    </Card>
  );
}

function ReportSection({ scanId }: { scanId: string }) {
  const currentUser = useCurrentUser();
  const canManage = Boolean(currentUser.data?.ok && canManageProjects(currentUser.data.data?.role));

  return (
    <Card className="mt-6">
      <CardHeader>
        <CardTitle className="inline-flex items-center gap-1">
          Rapor
          <InfoHint text="Üretilen rapor; yönetici özeti, risk skoru, en kritik bulgular, quick-win'ler ve remediation önerilerini tek bir belgede toplar. Markdown anında görüntülenebilir; DOCX/PDF üretimi birkaç saniye sürebilir, 'Rapor Merkezi'nden durumunu takip edip indirebilirsiniz." />
        </CardTitle>
      </CardHeader>
      <CardContent className="flex flex-col gap-4">
        <ScanReportsPanel scanId={scanId} canManage={canManage} />
        <Button asChild variant="outline" size="sm" className="w-fit">
          <Link href={`/scans/${scanId}/reports`}>Rapor Merkezi</Link>
        </Button>
      </CardContent>
    </Card>
  );
}

function RiskScoreOverview({ scanId }: { scanId: string }) {
  const riskScoreQuery = useScanRiskScore(scanId, true);

  if (riskScoreQuery.isLoading) {
    return <Skeleton className="h-40 w-full" />;
  }

  if (!riskScoreQuery.data?.ok || !riskScoreQuery.data.data) {
    return (
      <Alert variant="destructive">
        <AlertDescription>{riskScoreQuery.data?.message ?? "Risk skoru yüklenemedi."}</AlertDescription>
      </Alert>
    );
  }

  const score = riskScoreQuery.data.data;

  return (
    <Card>
      <CardHeader>
        <div className="flex items-center justify-between">
          <CardTitle>Risk Skoru</CardTitle>
          <span className="inline-flex items-center gap-1">
            <GateBadge gateResult={score.gateResult} overallScore={score.overallScore} />
            <InfoHint text="Pass (<40): sorun yok. Warn (40-69): dikkat gerekir ama engel değil. Block (≥70, veya skordan bağımsız olarak herhangi bir Critical+Security bulgu varsa): politika ihlali — Settings → Policy → Gate Thresholds'tan tenant bazında eşikler değiştirilebilir." />
          </span>
        </div>
      </CardHeader>
      <CardContent className="flex flex-col gap-4">
        <div className="flex items-center gap-4 rounded-lg border bg-muted/20 p-4">
          <div className="text-4xl font-bold tabular-nums">{score.overallScore}</div>
          <div className="flex flex-col gap-0.5">
            <span className="inline-flex items-center gap-1 text-sm font-medium">
              Genel Risk Skoru (0-100)
              <InfoHint text="Severity %40 + Business Criticality %20 + Blast Radius %20 + Test Coverage Risk %10 + Confidence %10 ağırlıklı toplamıdır. Her faktörün puana katkısını ve dağılımını görmek için Risk Dashboard'ı açın." />
            </span>
            <span className="text-xs text-muted-foreground">
              5 risk faktörünün ağırlıklı toplamı. Faktör bazlı dağılım için Risk Dashboard&apos;a bakın.
            </span>
          </div>
        </div>

        <div className="flex gap-2">
          <Button asChild variant="outline" size="sm">
            <Link href={`/scans/${scanId}/findings?severity=Critical`}>Top Critical Findings</Link>
          </Button>
          <Button asChild variant="outline" size="sm">
            <Link href={`/scans/${scanId}/risk-dashboard`}>Risk Dashboard</Link>
          </Button>
        </div>
      </CardContent>
    </Card>
  );
}
