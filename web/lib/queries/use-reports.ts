import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import { createReport, listScanReports, retryReport } from "@/lib/api";

const IN_PROGRESS_STATUSES = new Set(["Queued", "Generating"]);

/**
 * QODR-0066 — Report Center: `Queued`/`Generating` bir rapor varken
 * 2 saniyede bir polling yapar (Scan Progress'teki desenle tutarlı,
 * bkz. QODR-0063 `use-scan.ts`), tüm raporlar terminal olunca durur.
 */
export function useScanReports(scanId: string) {
  return useQuery({
    queryKey: ["scan-reports", scanId],
    queryFn: () => listScanReports(scanId),
    refetchInterval: (query) => {
      const reports = query.state.data?.data;
      const hasInProgress = reports?.some((report) => IN_PROGRESS_STATUSES.has(report.status));
      return hasInProgress ? 2000 : false;
    },
  });
}

export function useCreateReport(scanId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (format: string) => createReport(scanId, format),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ["scan-reports", scanId] });
    },
  });
}

export function useRetryReport(scanId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (reportId: string) => retryReport(reportId),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ["scan-reports", scanId] });
    },
  });
}
