"use client";

import { Badge } from "@/components/ui/badge";
import { Skeleton } from "@/components/ui/skeleton";
import { GateBadge } from "@/components/scans/gate-badge";
import { useScanRiskScore } from "@/lib/queries/use-project-scans";

const TERMINAL_SCORED_STATUSES = new Set(["Completed", "PartialCompleted"]);

/**
 * Bir scan'in durumunu gösterir: terminal olmayan durumlar için basit
 * bir durum rozeti, `Completed`/`PartialCompleted` için ayrıca risk
 * skoru çekilip gate sonucuna göre renkli bir rozet gösterilir.
 */
export function ScanStatusBadge({ scanId, status }: { scanId: string; status: string }) {
  if (!TERMINAL_SCORED_STATUSES.has(status)) {
    return <Badge variant={status === "Failed" ? "destructive" : "secondary"}>{status}</Badge>;
  }

  return <ScoredBadge scanId={scanId} />;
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
  return <GateBadge gateResult={gateResult} overallScore={overallScore} />;
}
