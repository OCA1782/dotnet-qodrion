import { useQuery } from "@tanstack/react-query";

import { getScanRiskScore, listProjectScans } from "@/lib/api";

export function useProjectScans(projectId: string) {
  return useQuery({
    queryKey: ["project-scans", projectId],
    queryFn: () => listProjectScans(projectId),
  });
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
