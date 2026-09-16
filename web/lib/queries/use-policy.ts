import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import { getActivePolicy, updatePolicyRule } from "@/lib/api";

export function useActivePolicy() {
  return useQuery({
    queryKey: ["active-policy"],
    queryFn: getActivePolicy,
  });
}

export function useUpdatePolicyRule() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ ruleId, isEnabled, reason }: { ruleId: string; isEnabled: boolean; reason?: string }) =>
      updatePolicyRule(ruleId, { isEnabled, reason }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["active-policy"] }),
  });
}
