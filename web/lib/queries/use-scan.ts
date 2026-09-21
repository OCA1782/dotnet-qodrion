import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import { cancelScan, getScan, startScan } from "@/lib/api";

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
    mutationFn: (path: string) => startScan(projectId, path),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ["project-scans", projectId] });
    },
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
