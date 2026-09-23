import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import {
  activatePolicyPack,
  approvePolicyChangeRequest,
  getActivePolicy,
  getPolicyPackDiff,
  importPolicyPack,
  listPolicyChangeRequests,
  listPolicyPacks,
  previewPolicyPackDiff,
  proposePackActivation,
  proposeRuleToggle,
  rejectPolicyChangeRequest,
  updatePolicyRule,
} from "@/lib/api";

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

export function usePolicyPacks() {
  return useQuery({
    queryKey: ["policy-packs"],
    queryFn: listPolicyPacks,
  });
}

export function useImportPolicyPack() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (yaml: string) => importPolicyPack(yaml),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["policy-packs"] }),
  });
}

export function useActivatePolicyPack() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => activatePolicyPack(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ["policy-packs"] });
      queryClient.invalidateQueries({ queryKey: ["active-policy"] });
    },
  });
}

export function usePolicyChangeRequests() {
  return useQuery({
    queryKey: ["policy-change-requests"],
    queryFn: listPolicyChangeRequests,
  });
}

export function useProposeRuleToggle() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({
      ruleId,
      isEnabled,
      reason,
      requiredApprovalCount,
    }: { ruleId: string; isEnabled: boolean; reason?: string; requiredApprovalCount?: number }) =>
      proposeRuleToggle(ruleId, isEnabled, reason, requiredApprovalCount),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["policy-change-requests"] }),
  });
}

export function useProposePackActivation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ policyPackId, requiredApprovalCount }: { policyPackId: string; requiredApprovalCount?: number }) =>
      proposePackActivation(policyPackId, requiredApprovalCount),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["policy-change-requests"] }),
  });
}

export function useApprovePolicyChangeRequest() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => approvePolicyChangeRequest(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ["policy-change-requests"] });
      queryClient.invalidateQueries({ queryKey: ["active-policy"] });
      queryClient.invalidateQueries({ queryKey: ["policy-packs"] });
    },
  });
}

export function useRejectPolicyChangeRequest() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) => rejectPolicyChangeRequest(id, reason),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["policy-change-requests"] }),
  });
}

export function usePolicyPackDiff(id: string | null) {
  return useQuery({
    queryKey: ["policy-pack-diff", id],
    queryFn: () => getPolicyPackDiff(id!),
    enabled: Boolean(id),
  });
}

export function usePreviewPolicyPackDiff() {
  return useMutation({
    mutationFn: (yaml: string) => previewPolicyPackDiff(yaml),
  });
}
