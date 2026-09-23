import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import { cancelScan, getAvailableAnalyzers, getScan, startScan } from "@/lib/api";

const TERMINAL_STATUSES = new Set(["Completed", "PartialCompleted", "Failed", "Cancelled"]);

/**
 * QODR-0063 — Scan Progress: scan terminal bir duruma ulaşana kadar
 * 2 saniyede bir polling yapar (ayrı bir WebSocket/SignalR altyapısı
 * yok), terminal durumda otomatik durur.
 */
export function useScan(scanId: string) {
  return useQuery({
    queryKey: ["scan", scanId],
    queryFn: () => getScan(scanId),
    refetchInterval: (query) => {
      const status = query.state.data?.data?.status;
      return status && TERMINAL_STATUSES.has(status) ? false : 2000;
    },
  });
}

export function useStartScan(projectId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({
      path,
      enabledAnalyzers,
      timeoutSeconds,
      incrementalScan,
    }: {
      path: string;
      enabledAnalyzers?: string[];
      timeoutSeconds?: number;
      incrementalScan?: boolean;
    }) => startScan(projectId, path, enabledAnalyzers, timeoutSeconds, incrementalScan),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ["project-scans", projectId] });
    },
  });
}

// QODR-0115 — sabit bir liste olduğundan tenant/proje bağlamına ihtiyaç
// duymaz; New Scan formundaki analyzer seçim checkbox listesini besler.
export function useAvailableAnalyzers() {
  return useQuery({
    queryKey: ["available-analyzers"],
    queryFn: getAvailableAnalyzers,
    staleTime: Infinity,
  });
}

export function useCancelScan(scanId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => cancelScan(scanId),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ["scan", scanId] });
    },
  });
}
