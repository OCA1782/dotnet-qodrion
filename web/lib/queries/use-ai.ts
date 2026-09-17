import { useMutation } from "@tanstack/react-query";

import { explainFinding, generateModernizationRoadmap, generateReportNarrative, suggestRemediation } from "@/lib/api";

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
