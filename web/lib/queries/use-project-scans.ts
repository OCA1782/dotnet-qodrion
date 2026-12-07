import { useMutation, useQueries, useQuery, useQueryClient } from "@tanstack/react-query";

import { getScanRiskScore, listProjectScans, overrideGateBlock } from "@/lib/api";

export function useProjectScans(projectId: string) {
  return useQuery({
    queryKey: ["project-scans", projectId],
    queryFn: () => listProjectScans(projectId),
    // Son tarama bitene kadar (Queued/Running…) sayfa kendiliğinden güncellensin.
    refetchInterval: (query) => {
      const latest = query.state.data?.ok ? query.state.data.data?.[0] : undefined;
      return latest && !["Completed", "PartialCompleted", "Failed", "Cancelled"].includes(latest.status) ? 3000 : false;
    },
  });
}

/**
 * Proje listesindeki "henüz hiç taranmamış" projeleri bulmak için: her proje için scan geçmişini çeker
 * (`LastScanCell` ile AYNI sorgu anahtarı → ek istek yok, önbellek paylaşılır). Yüklenmemiş projeler
 * `scanCounts`'a girmez; yani "taranmadı" yalnızca KESİN olarak 0 scan dönmüşse söylenir.
 */
export function useProjectScanCounts(projectIds: string[]) {
  const results = useQueries({
    queries: projectIds.map((id) => ({
      queryKey: ["project-scans", id],
      queryFn: () => listProjectScans(id),
    })),
  });

  const scanCounts = new Map<string, number>();
  results.forEach((result, index) => {
    if (result.data?.ok && result.data.data) {
      scanCounts.set(projectIds[index], result.data.data.length);
    }
  });
  return scanCounts;
}

/**
 * Yalnızca `Completed`/`PartialCompleted` bir scan için anlamlıdır —
 * diğer durumlarda (`Queued`/`Failed` vb.) `RiskScore` kaydı henüz/hiç
 * oluşmaz, bu yüzden `enabled` ile koşullu çalıştırılır.
 */
export function useScanRiskScore(scanId: string | undefined, enabled: boolean) {
  return useQuery({
    queryKey: ["scan-risk-score", scanId],
    queryFn: () => getScanRiskScore(scanId!),
    enabled: Boolean(scanId) && enabled,
  });
}

// QODR-0122 — Break-Glass: yalnızca Blocked bir gate'te, Approver/Admin
// rolündeki kullanıcının kullanabileceği override akışı.
export function useOverrideGateBlock(scanId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ reason, validHours }: { reason: string; validHours: number }) =>
      overrideGateBlock(scanId, reason, validHours),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ["scan-risk-score", scanId] });
    },
  });
}
