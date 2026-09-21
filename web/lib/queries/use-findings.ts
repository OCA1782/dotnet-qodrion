import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import {
  getFinding,
  getScanFindingsHeatmap,
  listScanFindings,
  updateFindingAssignee,
  updateFindingStatus,
  type FindingFilters,
} from "@/lib/api";

export function useScanFindings(scanId: string, filters: FindingFilters) {
  return useQuery({
    queryKey: ["scan-findings", scanId, filters],
    queryFn: () => listScanFindings(scanId, filters),
  });
}

export function useScanFindingsHeatmap(scanId: string) {
  return useQuery({
    queryKey: ["scan-findings-heatmap", scanId],
    queryFn: () => getScanFindingsHeatmap(scanId),
  });
}

export function useFinding(findingId: string | null) {
  return useQuery({
    queryKey: ["finding", findingId],
    queryFn: () => getFinding(findingId!),
    enabled: Boolean(findingId),
  });
}

export function useUpdateFindingStatus(scanId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: { findingId: string; status: string; reason?: string; expiresAt?: string }) =>
      updateFindingStatus(input.findingId, input),
    onSuccess: (_, variables) => {
      queryClient.invalidateQueries({ queryKey: ["scan-findings", scanId] });
      queryClient.invalidateQueries({ queryKey: ["finding", variables.findingId] });
    },
  });
}

export function useUpdateFindingAssignee() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: { findingId: string; userId: string | null }) =>
      updateFindingAssignee(input.findingId, input.userId),
    onSuccess: (_, variables) => {
      queryClient.invalidateQueries({ queryKey: ["finding", variables.findingId] });
    },
  });
}
