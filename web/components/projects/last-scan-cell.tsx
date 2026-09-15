"use client";

import { Badge } from "@/components/ui/badge";
import { Skeleton } from "@/components/ui/skeleton";
import { useProjectScans, useScanRiskScore } from "@/lib/queries/use-project-scans";

const TERMINAL_SCORED_STATUSES = new Set(["Completed", "PartialCompleted"]);

const GATE_BADGE_CLASSNAME: Record<string, string> = {
  Pass: "bg-green-100 text-green-800 border-green-200 dark:bg-green-950 dark:text-green-300 dark:border-green-900",
  Warn: "bg-amber-100 text-amber-800 border-amber-200 dark:bg-amber-950 dark:text-amber-300 dark:border-amber-900",
  Block: "",
};

/**
 * QODR-0062 — Dashboard'ın "son scan durumu, gate sonucu" sütunu.
 * Önce projenin scan geçmişini çeker, en son scan'i alır; yalnızca
 * `Completed`/`PartialCompleted` ise (RiskScore kaydı bu durumlarda
 * var olur) ayrıca risk skorunu çeker.
 */
export function LastScanCell({ projectId }: { projectId: string }) {
  const scansQuery = useProjectScans(projectId);

  if (scansQuery.isLoading) {
    return <Skeleton className="h-5 w-24" />;
  }

  if (!scansQuery.data?.ok || !scansQuery.data.data) {
    return <span className="text-sm text-muted-foreground">—</span>;
  }

  const latestScan = scansQuery.data.data[0];
  if (!latestScan) {
    return <span className="text-sm text-muted-foreground">Henüz taranmadı</span>;
  }

  if (!TERMINAL_SCORED_STATUSES.has(latestScan.status)) {
    return <Badge variant={latestScan.status === "Failed" ? "destructive" : "secondary"}>{latestScan.status}</Badge>;
  }

  return <ScoredBadge scanId={latestScan.id} />;
}

function ScoredBadge({ scanId }: { scanId: string }) {
  const riskScoreQuery = useScanRiskScore(scanId, true);

  if (riskScoreQuery.isLoading) {
    return <Skeleton className="h-5 w-24" />;
  }

  if (!riskScoreQuery.data?.ok || !riskScoreQuery.data.data) {
    return <span className="text-sm text-muted-foreground">—</span>;
  }

  const { gateResult, overallScore } = riskScoreQuery.data.data;

  return (
    <Badge
      variant={gateResult === "Block" ? "destructive" : "outline"}
      className={GATE_BADGE_CLASSNAME[gateResult] ?? ""}
    >
      {gateResult} ({overallScore})
    </Badge>
  );
}
