import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import {
  explainFinding,
  generateModernizationRoadmap,
  generateReportNarrative,
  deletePromptRun,
  getPromptRunDetail,
  listPromptRuns,
  flagPromptRunForReview,
  resolvePromptRunReview,
  suggestRemediation,
  type PromptRunFilters,
} from "@/lib/api";

export function useGenerateModernizationRoadmap() {
  return useMutation({
    mutationFn: (scanId: string) => generateModernizationRoadmap(scanId),
  });
}

export function useExplainFinding() {
  return useMutation({
    mutationFn: (findingId: string) => explainFinding(findingId),
  });
}

export function useSuggestRemediation() {
  return useMutation({
    mutationFn: (findingId: string) => suggestRemediation(findingId),
  });
}

export function useGenerateReportNarrative() {
  return useMutation({
    mutationFn: (scanId: string) => generateReportNarrative(scanId),
  });
}

export function usePromptRuns(filters: PromptRunFilters) {
  return useQuery({
    queryKey: ["prompt-runs", filters],
    queryFn: () => listPromptRuns(filters),
  });
}

export function useFlagPromptRunForReview() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => flagPromptRunForReview(id),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["prompt-runs"] }),
  });
}

export function useResolvePromptRunReview() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ id, note }: { id: string; note?: string }) => resolvePromptRunReview(id, note),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["prompt-runs"] }),
  });
}

export function useDeletePromptRun() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => deletePromptRun(id),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["prompt-runs"] }),
  });
}

export function usePromptRunDetail(id: string | null) {
  return useQuery({
    queryKey: ["prompt-runs", "detail", id],
    queryFn: () => getPromptRunDetail(id!),
    enabled: id !== null,
  });
}
