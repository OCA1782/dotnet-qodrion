"use client";

import Link from "next/link";
import { use } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { useScanRiskScore } from "@/lib/queries/use-project-scans";
import { useScan } from "@/lib/queries/use-scan";

const IN_PROGRESS_STATUSES = new Set(["Queued", "DiscoveryRunning", "AnalyzerRunning", "RiskScoring"]);
const SCORED_STATUSES = new Set(["Completed", "PartialCompleted"]);

const GATE_BADGE_CLASSNAME: Record<string, string> = {
  Pass: "bg-green-100 text-green-800 border-green-200 dark:bg-green-950 dark:text-green-300 dark:border-green-900",
  Warn: "bg-amber-100 text-amber-800 border-amber-200 dark:bg-amber-950 dark:text-amber-300 dark:border-amber-900",
  Block: "",
};

function parseFailureReason(scoreSummaryJson: string | null): string | null {
  if (!scoreSummaryJson) return null;
  try {
    const parsed = JSON.parse(scoreSummaryJson) as { reason?: string };
    return parsed.reason ?? null;
  } catch {
    return null;
  }
}

export default function ScanDetailPage({ params }: { params: Promise<{ scanId: string }> }) {
  const { scanId } = use(params);
  const scanQuery = useScan(scanId);

  if (scanQuery.isLoading) {
    return (
      <div className="mx-auto max-w-2xl">
        <Skeleton className="h-8 w-64" />
      </div>
    );
  }

  if (!scanQuery.data?.ok || !scanQuery.data.data) {
    return (
      <div className="mx-auto max-w-2xl">
        <Alert variant="destructive">
          <AlertDescription>{scanQuery.data?.message ?? "Scan bulunamadı."}</AlertDescription>
        </Alert>
      </div>
    );
  }

  const scan = scanQuery.data.data;

  return (
    <div className="mx-auto max-w-2xl">
      <div className="mb-6 flex items-center justify-between gap-4">
        <h1 className="text-2xl font-semibold">Scan Sonucu</h1>
        <Badge variant={scan.status === "Failed" ? "destructive" : "secondary"}>{scan.status}</Badge>
      </div>

      {IN_PROGRESS_STATUSES.has(scan.status) && (
        <Card>
          <CardContent className="flex flex-col items-center gap-2 py-10 text-center">
            <p>Scan çalışıyor: {scan.status}</p>
            <p className="text-sm text-muted-foreground">
              Bu sayfa 2 saniyede bir otomatik güncellenir.
            </p>
          </CardContent>
        </Card>
      )}

      {scan.status === "Failed" && (
        <Alert variant="destructive">
          <AlertDescription>
            Scan başarısız oldu.
            {parseFailureReason(scan.scoreSummaryJson) && (
              <> Sebep: {parseFailureReason(scan.scoreSummaryJson)}</>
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
    </div>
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
          <Badge
            variant={score.gateResult === "Block" ? "destructive" : "outline"}
            className={GATE_BADGE_CLASSNAME[score.gateResult] ?? ""}
          >
            {score.gateResult} ({score.overallScore})
          </Badge>
        </div>
      </CardHeader>
      <CardContent className="flex flex-col gap-4">
        <dl className="grid grid-cols-2 gap-3 text-sm sm:grid-cols-3">
          <Factor label="Severity" value={score.severityFactor} />
          <Factor label="Business Criticality" value={score.businessCriticalityFactor} />
          <Factor label="Blast Radius" value={score.blastRadiusFactor} />
          <Factor label="Test Coverage Risk" value={score.testCoverageRiskFactor} />
          <Factor label="Confidence" value={score.confidenceFactor} />
        </dl>

        <div className="border-t pt-4 text-sm">
          <span className="text-muted-foreground">Legacy Obsolescence Index: </span>
          <span className="font-medium">
            {score.legacyObsolescenceIndex} ({score.legacyObsolescenceCategory})
          </span>
        </div>

        <div className="flex gap-2">
          <Button asChild variant="outline" size="sm">
            <Link href={`/scans/${scanId}/findings?severity=Critical`}>Top Critical Findings</Link>
          </Button>
        </div>
      </CardContent>
    </Card>
  );
}

function Factor({ label, value }: { label: string; value: number }) {
  return (
    <div>
      <dt className="text-muted-foreground">{label}</dt>
      <dd className="font-medium">{value}</dd>
    </div>
  );
}
