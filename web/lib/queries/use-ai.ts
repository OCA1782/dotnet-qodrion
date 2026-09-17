import { useMutation } from "@tanstack/react-query";

import { generateModernizationRoadmap } from "@/lib/api";

export function useGenerateModernizationRoadmap() {
  return useMutation({
    mutationFn: (scanId: string) => generateModernizationRoadmap(scanId),
  });
}
