import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import { getGateThresholds, updateGateThresholds } from "@/lib/api";

export function useGateThresholds() {
  return useQuery({
    queryKey: ["gate-thresholds"],
    queryFn: getGateThresholds,
  });
}

export function useUpdateGateThresholds() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: { warnThreshold: number; blockThreshold: number }) => updateGateThresholds(input),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["gate-thresholds"] }),
  });
}
