import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import { createReport, deleteReport, listScanReports, retryReport } from "@/lib/api";
import { markStepDone } from "@/lib/workflow-progress";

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
      // QODR-0159 — hata yanıtında (ok=false) `data` bir dizi değil `{ message }` nesnesidir;
      // önceden `reports?.some is not a function` TypeError'ı fırlatıyordu.
      const result = query.state.data;
      const reports = result?.ok && Array.isArray(result.data) ? result.data : null;
      const hasInProgress = reports?.some((report) => IN_PROGRESS_STATUSES.has(report.status));
      return hasInProgress ? 2000 : false;
    },
  });
}

export function useCreateReport(scanId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (format: string) => createReport(scanId, format),
    onSuccess: (result) => {
      // İş akışı şeridinde Adım 6 yalnızca BU kullanıcı rapor üretince "yapıldı" olur (eski raporlar saymaz).
      if (result.ok) markStepDone(scanId, 6);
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

export function useDeleteReport(scanId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (reportId: string) => deleteReport(reportId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["scan-reports", scanId] }),
  });
}
