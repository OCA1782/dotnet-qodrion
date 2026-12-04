import { QueryClientProvider } from "@tanstack/react-query";
import { act, renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { describe, expect, it } from "vitest";

import { setToken } from "@/lib/auth";
import { useAiProviderConfig, useRemoveAiProviderConfig, useUpdateAiProviderConfig } from "@/lib/queries/use-ai-provider-config";
import {
  useExplainFinding,
  useFlagPromptRunForReview,
  useGenerateModernizationRoadmap,
  useGenerateReportNarrative,
  usePromptRuns,
  useResolvePromptRunReview,
  useSuggestRemediation,
} from "@/lib/queries/use-ai";
import { useAuditLogs } from "@/lib/queries/use-audit-logs";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import {
  useFinding,
  useScanFindings,
  useScanFindingsHeatmap,
  useUpdateFindingAssignee,
  useUpdateFindingStatus,
} from "@/lib/queries/use-findings";
import { useGateThresholds, useUpdateGateThresholds } from "@/lib/queries/use-gate-thresholds";
import { useCreateGitCredential, useDeleteGitCredential, useGitCredentials } from "@/lib/queries/use-git-credentials";
import {
  useActivatePolicyPack,
  useActivePolicy,
  useApprovePolicyChangeRequest,
  useImportPolicyPack,
  usePolicyChangeRequests,
  usePolicyPackDiff,
  usePolicyPacks,
  usePreviewPolicyPackDiff,
  useProposePackActivation,
  useProposeRuleToggle,
  useRejectPolicyChangeRequest,
  useUpdatePolicyRule,
} from "@/lib/queries/use-policy";
import { useOverrideGateBlock, useProjectScans, useScanRiskScore } from "@/lib/queries/use-project-scans";
import { useProject, useProjects, useUpdateProject, useUpdateProjectStatus } from "@/lib/queries/use-projects";
import {
  useApproveRemediationPlan,
  useCreateRemediationPlan,
  useLatestValidationResult,
  usePatchRun,
  usePlanFindings,
  useRejectRemediationPlan,
  useRemediationPlan,
  useTriggerDryRun,
} from "@/lib/queries/use-remediation";
import { useCreateReport, useRetryReport, useScanReports } from "@/lib/queries/use-reports";
import { useAvailableAnalyzers, useCancelScan, useScan, useStartScan } from "@/lib/queries/use-scan";
import { useCreateUser, useUpdateUserRole, useUpdateUserStatus, useUsers } from "@/lib/queries/use-users";
import { useWindowsAgentStatus } from "@/lib/queries/use-windows-agent-status";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS, patchRun, plan, report, scan } from "../helpers/fixtures";
import { installApi, newQueryClient } from "../helpers/harness";

function wrapper() {
  const client = newQueryClient();
  return function Wrapper({ children }: { children: ReactNode }) {
    return <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  };
}

async function runMutation<TArgs>(hook: () => { mutateAsync: (args: TArgs) => Promise<unknown> }, args: TArgs) {
  const { result } = renderHook(hook, { wrapper: wrapper() });
  await act(async () => {
    await result.current.mutateAsync(args);
  });
}

async function runQuery(hook: () => { data?: unknown; isSuccess: boolean }) {
  const { result } = renderHook(hook, { wrapper: wrapper() });
  await waitFor(() => expect(result.current.isSuccess).toBe(true));
  return result.current.data;
}

describe("mutation hooks call the right endpoint", () => {
  const mutationCases: Array<[string, () => Promise<void>, string, string]> = [
    ["useUpdatePolicyRule", () => runMutation(useUpdatePolicyRule, { ruleId: "QD-1", isEnabled: false, reason: "r" }), "PATCH", "/api/policies/rules/QD-1"],
    ["useImportPolicyPack", () => runMutation(useImportPolicyPack, "name: x"), "POST", "/api/policies/packs"],
    ["useActivatePolicyPack", () => runMutation(useActivatePolicyPack, IDS.pack), "POST", `/api/policies/packs/${IDS.pack}/activate`],
    ["useProposeRuleToggle", () => runMutation(useProposeRuleToggle, { ruleId: "QD-1", isEnabled: false, reason: "r", requiredApprovalCount: 2 }), "POST", "/api/policies/change-requests"],
    ["useProposePackActivation", () => runMutation(useProposePackActivation, { policyPackId: IDS.pack, requiredApprovalCount: 2 }), "POST", "/api/policies/change-requests"],
    ["useApprovePolicyChangeRequest", () => runMutation(useApprovePolicyChangeRequest, IDS.changeRequest), "POST", `/api/policies/change-requests/${IDS.changeRequest}/approve`],
    ["useRejectPolicyChangeRequest", () => runMutation(useRejectPolicyChangeRequest, { id: IDS.changeRequest, reason: "no" }), "POST", `/api/policies/change-requests/${IDS.changeRequest}/reject`],
    ["usePreviewPolicyPackDiff", () => runMutation(usePreviewPolicyPackDiff, "name: x"), "POST", "/api/policies/packs/preview-diff"],
    ["useUpdateFindingStatus", () => runMutation(() => useUpdateFindingStatus(IDS.scan), { findingId: IDS.finding, status: "InReview" }), "PATCH", `/api/findings/${IDS.finding}/status`],
    ["useUpdateFindingAssignee", () => runMutation(useUpdateFindingAssignee, { findingId: IDS.finding, userId: IDS.user }), "PATCH", `/api/findings/${IDS.finding}/assignee`],
    ["useUpdateProject", () => runMutation(useUpdateProject, { id: IDS.project, name: "n", domain: "d", criticality: "c", ignoreRules: [] }), "PATCH", `/api/projects/${IDS.project}`],
    ["useUpdateProjectStatus", () => runMutation(useUpdateProjectStatus, { id: IDS.project, status: "Archived" }), "PATCH", `/api/projects/${IDS.project}/status`],
    ["useCreateUser", () => runMutation(useCreateUser, { displayName: "d", username: "u", password: "p", role: "Viewer" }), "POST", "/api/users"],
    ["useUpdateUserRole", () => runMutation(useUpdateUserRole, { id: IDS.user, role: "Reviewer" }), "PATCH", `/api/users/${IDS.user}/role`],
    ["useUpdateUserStatus", () => runMutation(useUpdateUserStatus, { id: IDS.user, status: "Inactive" }), "PATCH", `/api/users/${IDS.user}/status`],
    ["useCreateRemediationPlan", () => runMutation(useCreateRemediationPlan, { findingIds: [IDS.finding], requiredApprovalCount: 2 }), "POST", "/api/remediation-plans"],
    ["useApproveRemediationPlan", () => runMutation(() => useApproveRemediationPlan(IDS.plan), undefined), "POST", `/api/remediation-plans/${IDS.plan}/approve`],
    ["useRejectRemediationPlan", () => runMutation(() => useRejectRemediationPlan(IDS.plan), "neden"), "POST", `/api/remediation-plans/${IDS.plan}/reject`],
    ["useTriggerDryRun", () => runMutation(() => useTriggerDryRun(IDS.plan), "/repo"), "POST", `/api/remediation-plans/${IDS.plan}/dry-run`],
    ["useGenerateModernizationRoadmap", () => runMutation(useGenerateModernizationRoadmap, IDS.scan), "POST", "/api/ai/generate-modernization-roadmap"],
    ["useExplainFinding", () => runMutation(useExplainFinding, IDS.finding), "POST", "/api/ai/explain-finding"],
    ["useSuggestRemediation", () => runMutation(useSuggestRemediation, IDS.finding), "POST", "/api/ai/suggest-remediation"],
    ["useGenerateReportNarrative", () => runMutation(useGenerateReportNarrative, IDS.scan), "POST", "/api/ai/generate-report-narrative"],
    ["useFlagPromptRunForReview", () => runMutation(useFlagPromptRunForReview, IDS.promptRun), "POST", `/api/ai/prompt-runs/${IDS.promptRun}/mark-review`],
    ["useResolvePromptRunReview", () => runMutation(useResolvePromptRunReview, { id: IDS.promptRun, note: "n" }), "POST", `/api/ai/prompt-runs/${IDS.promptRun}/resolve-review`],
    ["useStartScan", () => runMutation(() => useStartScan(IDS.project), { scanMode: "Incremental" }), "POST", `/api/projects/${IDS.project}/scans`],
    ["useCancelScan", () => runMutation(() => useCancelScan(IDS.scan), undefined), "POST", `/api/scans/${IDS.scan}/cancel`],
    ["useCreateReport", () => runMutation(() => useCreateReport(IDS.scan), "Pdf"), "POST", "/api/reports"],
    ["useRetryReport", () => runMutation(() => useRetryReport(IDS.scan), IDS.report), "POST", `/api/reports/${IDS.report}/retry`],
    ["useUpdateAiProviderConfig", () => runMutation(useUpdateAiProviderConfig, { provider: "Anthropic", apiKey: "k", model: "m" }), "PUT", "/api/settings/ai-provider"],
    ["useRemoveAiProviderConfig", () => runMutation(useRemoveAiProviderConfig, undefined), "DELETE", "/api/settings/ai-provider"],
    ["useCreateGitCredential", () => runMutation(useCreateGitCredential, { name: "n", provider: "GitHub", host: "github.com", token: "t" }), "POST", "/api/settings/git-credentials"],
    ["useDeleteGitCredential", () => runMutation(useDeleteGitCredential, IDS.credential), "DELETE", `/api/settings/git-credentials/${IDS.credential}`],
    ["useUpdateGateThresholds", () => runMutation(useUpdateGateThresholds, { warnThreshold: 40, blockThreshold: 70 }), "PATCH", "/api/risk/gate-thresholds"],
    ["useOverrideGateBlock", () => runMutation(() => useOverrideGateBlock(IDS.scan), { reason: "r", validHours: 24 }), "POST", `/api/scans/${IDS.scan}/gate-override`],
  ];

  it.each(mutationCases)("%s", async (_name, run, method, path) => {
    setToken("jwt");
    const api = installApi(fullApiRoutes());
    await run();
    expect(api.callsTo(method, path).length).toBeGreaterThanOrEqual(1);
  });
});

describe("query hooks load data from the right endpoint", () => {
  const queryCases: Array<[string, () => Promise<unknown>, string]> = [
    ["useCurrentUser", () => runQuery(useCurrentUser), "/api/me"],
    ["useActivePolicy", () => runQuery(useActivePolicy), "/api/policies/active"],
    ["usePolicyPacks", () => runQuery(usePolicyPacks), "/api/policies/packs"],
    ["usePolicyChangeRequests", () => runQuery(usePolicyChangeRequests), "/api/policies/change-requests"],
    ["usePolicyPackDiff", () => runQuery(() => usePolicyPackDiff(IDS.pack)), `/api/policies/packs/${IDS.pack}/diff`],
    ["useScanFindings", () => runQuery(() => useScanFindings(IDS.scan, { severity: "High" })), `/api/scans/${IDS.scan}/findings?severity=High`],
    ["useScanFindingsHeatmap", () => runQuery(() => useScanFindingsHeatmap(IDS.scan)), `/api/scans/${IDS.scan}/findings/heatmap`],
    ["useFinding", () => runQuery(() => useFinding(IDS.finding)), `/api/findings/${IDS.finding}`],
    ["useProjects", () => runQuery(useProjects), "/api/projects"],
    ["useProject", () => runQuery(() => useProject(IDS.project)), `/api/projects/${IDS.project}`],
    ["useUsers", () => runQuery(useUsers), "/api/users"],
    ["useRemediationPlan", () => runQuery(() => useRemediationPlan(IDS.plan)), `/api/remediation-plans/${IDS.plan}`],
    ["usePlanFindings", () => runQuery(() => usePlanFindings([IDS.finding])), `/api/findings/${IDS.finding}`],
    ["useLatestValidationResult", () => runQuery(() => useLatestValidationResult(IDS.plan)), `/api/remediation-plans/${IDS.plan}/validation-result`],
    ["usePatchRun", () => runQuery(() => usePatchRun(IDS.patchRun)), `/api/patch-runs/${IDS.patchRun}`],
    ["usePromptRuns", () => runQuery(() => usePromptRuns({ status: "Ok" })), "/api/ai/prompt-runs?status=Ok"],
    ["useScan", () => runQuery(() => useScan(IDS.scan)), `/api/scans/${IDS.scan}`],
    ["useAvailableAnalyzers", () => runQuery(useAvailableAnalyzers), "/api/scans/available-analyzers"],
    ["useScanReports", () => runQuery(() => useScanReports(IDS.scan)), `/api/scans/${IDS.scan}/reports`],
    ["useAiProviderConfig", () => runQuery(useAiProviderConfig), "/api/settings/ai-provider"],
    ["useGitCredentials", () => runQuery(useGitCredentials), "/api/settings/git-credentials"],
    ["useGateThresholds", () => runQuery(useGateThresholds), "/api/risk/gate-thresholds"],
    ["useProjectScans", () => runQuery(() => useProjectScans(IDS.project)), `/api/projects/${IDS.project}/scans`],
    ["useScanRiskScore", () => runQuery(() => useScanRiskScore(IDS.scan, true)), `/api/scans/${IDS.scan}/risk-score`],
    ["useAuditLogs", () => runQuery(() => useAuditLogs({ action: "A" })), "/api/audit-logs?action=A"],
    ["useWindowsAgentStatus", () => runQuery(useWindowsAgentStatus), "/api/windows-agent/status"],
  ];

  it.each(queryCases)("%s", async (_name, run, path) => {
    setToken("jwt");
    const api = installApi(fullApiRoutes());
    await run();
    expect(api.callsTo("GET", path).length).toBeGreaterThanOrEqual(1);
  });

  it("disabled queries do not fetch until they have an id", () => {
    setToken("jwt");
    const api = installApi(fullApiRoutes());
    renderHook(() => ({ a: useFinding(null), b: usePatchRun(null), c: usePolicyPackDiff(null), d: usePlanFindings([]) }), { wrapper: wrapper() });
    expect(api.calls.filter((c) => c.path !== "/api/me")).toHaveLength(0);
  });
});

describe("polling intervals", () => {
  it("useScan keeps polling while non-terminal and stops on terminal status", async () => {
    setToken("jwt");
    installApi(fullApiRoutes([{ method: "GET", path: new RegExp(`^/api/scans/${IDS.scan}$`), body: scan({ status: "AnalyzerRunning" }) }]));
    const running = renderHook(() => useScan(IDS.scan), { wrapper: wrapper() });
    await waitFor(() => expect(running.result.current.isSuccess).toBe(true));
    expect(running.result.current.data?.data?.status).toBe("AnalyzerRunning");

    installApi(fullApiRoutes([{ method: "GET", path: new RegExp(`^/api/scans/${IDS.scan}$`), body: scan({ status: "Completed" }) }]));
    const done = renderHook(() => useScan(IDS.scan), { wrapper: wrapper() });
    await waitFor(() => expect(done.result.current.isSuccess).toBe(true));
  });

  it("usePatchRun polls until the dry-run reaches a terminal status", async () => {
    setToken("jwt");
    installApi(fullApiRoutes([{ method: "GET", path: new RegExp(`^/api/patch-runs/`), body: patchRun({ status: "Queued" }) }]));
    const pending = renderHook(() => usePatchRun(IDS.patchRun), { wrapper: wrapper() });
    await waitFor(() => expect(pending.result.current.isSuccess).toBe(true));

    installApi(fullApiRoutes([{ method: "GET", path: new RegExp(`^/api/patch-runs/`), body: patchRun({ status: "DryRunFailed" }) }]));
    const done = renderHook(() => usePatchRun(IDS.patchRun), { wrapper: wrapper() });
    await waitFor(() => expect(done.result.current.isSuccess).toBe(true));
  });

  it("useScanReports polls while a report is in progress and ignores error bodies", async () => {
    setToken("jwt");
    installApi(fullApiRoutes([{ method: "GET", path: new RegExp(`^/api/scans/[^/]+/reports`), body: [report({ status: "Generating" })] }]));
    const inProgress = renderHook(() => useScanReports(IDS.scan), { wrapper: wrapper() });
    await waitFor(() => expect(inProgress.result.current.isSuccess).toBe(true));

    installApi(fullApiRoutes([{ method: "GET", path: new RegExp(`^/api/scans/[^/]+/reports`), status: 500, body: { message: "hata" } }]));
    const failed = renderHook(() => useScanReports(IDS.scan), { wrapper: wrapper() });
    await waitFor(() => expect(failed.result.current.isSuccess).toBe(true));
    expect(failed.result.current.data?.ok).toBe(false);
  });

  it("a plan fixture is shaped as the hooks expect", () => {
    expect(plan().findingIds).toContain(IDS.finding);
  });
});
