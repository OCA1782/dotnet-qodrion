"use client";

import { Skeleton } from "@/components/ui/skeleton";
import { ScanStatusBadge } from "@/components/scans/scan-status-badge";
import { useProjectScans } from "@/lib/queries/use-project-scans";

/**
 * QODR-0062 — Dashboard'ın "son scan durumu, gate sonucu" sütunu.
 * Projenin scan geçmişini çeker, en son scan'i alır ve durumunu
 * `ScanStatusBadge` ile gösterir.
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
    return (
      <span className="inline-flex items-center gap-1.5 text-sm text-sky-700 dark:text-sky-400">
        <span aria-hidden className="size-1.5 rounded-full bg-sky-500" />
        Henüz taranmadı — tarama bekliyor
      </span>
    );
  }

  return <ScanStatusBadge scanId={latestScan.id} status={latestScan.status} />;
}
