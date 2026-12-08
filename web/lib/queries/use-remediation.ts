import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import {
  approveRemediationPlan,
  createRemediationPlan,
  getFinding,
  getPatchRun,
  getRemediationPlan,
  getRemediationValidationResult,
  markRemediationPlanApplied,
  rejectRemediationPlan,
  showRollbackGuidance,
  triggerDryRun,
} from "@/lib/api";

const PATCH_RUN_TERMINAL_STATUSES = new Set(["DryRunSucceeded", "DryRunFailed", "Failed"]);

export function useRemediationPlan(id: string) {
  return useQuery({
    queryKey: ["remediation-plan", id],
    queryFn: () => getRemediationPlan(id),
  });
}

export function usePlanFindings(findingIds: string[]) {
  return useQuery({
    queryKey: ["remediation-plan-findings", findingIds],
    queryFn: () => Promise.all(findingIds.map((findingId) => getFinding(findingId))),
    enabled: findingIds.length > 0,
  });
}

export function useCreateRemediationPlan() {
  return useMutation({
    mutationFn: ({ findingIds, requiredApprovalCount }: { findingIds: string[]; requiredApprovalCount?: number }) =>
      createRemediationPlan(findingIds, undefined, requiredApprovalCount),
  });
}

export function useApproveRemediationPlan(planId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => approveRemediationPlan(planId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["remediation-plan", planId] }),
  });
}

export function useRejectRemediationPlan(planId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (reason: string) => rejectRemediationPlan(planId, reason),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["remediation-plan", planId] }),
  });
}

export function useMarkRemediationApplied(planId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: { commitRef: string; branch?: string; note?: string }) => markRemediationPlanApplied(planId, input),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["remediation-plan", planId] }),
  });
}

export function useTriggerDryRun(planId: string) {
  return useMutation({
    mutationFn: (path: string) => triggerDryRun(planId, path),
  });
}

/**
 * Sayfa ilk açıldığında (daha önce tetiklenmiş bir dry-run varsa) en son
 * `PatchRun`'ı gösterebilmek için — hiç dry-run yoksa backend 404 döner,
 * bu beklenen bir durumdur (hata değil), bu yüzden `retry` kapalı.
 */
export function useLatestValidationResult(planId: string) {
  return useQuery({
    queryKey: ["remediation-validation-result", planId],
    queryFn: () => getRemediationValidationResult(planId),
    retry: false,
  });
}

export function useRollbackGuidance(patchRunId: string) {
  return useMutation({ mutationFn: () => showRollbackGuidance(patchRunId) });
}

export function usePatchRun(patchRunId: string | null) {
  return useQuery({
    queryKey: ["patch-run", patchRunId],
    queryFn: () => getPatchRun(patchRunId!),
    enabled: Boolean(patchRunId),
    refetchInterval: (query) => {
      const status = query.state.data?.data?.status;
      return status && PATCH_RUN_TERMINAL_STATUSES.has(status) ? false : 2000;
    },
  });
}
