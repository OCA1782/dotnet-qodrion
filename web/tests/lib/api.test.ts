import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import * as api from "@/lib/api";
import { setToken } from "@/lib/auth";

const BASE = "http://localhost:8080";

function jsonResponse(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
}

let fetchMock: ReturnType<typeof vi.fn>;

beforeEach(() => {
  fetchMock = vi.fn().mockImplementation(async () => jsonResponse({}));
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  vi.unstubAllGlobals();
});

function lastCall() {
  const [url, init] = fetchMock.mock.calls.at(-1)!;
  return { url: String(url), init: (init ?? {}) as RequestInit };
}

describe("every API function targets the right endpoint and method", () => {
  const cases: Array<[string, () => Promise<unknown>, string, string]> = [
    ["getAuthStatus", () => api.getAuthStatus(), "GET", "/api/auth/status"],
    ["firstAdminSetup", () => api.firstAdminSetup({ tenantName: "t", displayName: "d", username: "u", password: "p" }), "POST", "/api/setup/first-admin"],
    ["createTenant", () => api.createTenant({ tenantName: "t", displayName: "d", username: "u", password: "p" }), "POST", "/api/tenants"],
    ["login", () => api.login("u", "p", true), "POST", "/api/auth/login"],
    ["getMe", () => api.getMe(), "GET", "/api/me"],
    ["listProjects", () => api.listProjects(), "GET", "/api/projects"],
    ["getProject", () => api.getProject("p1"), "GET", "/api/projects/p1"],
    ["createProject", () => api.createProject({ name: "n", domain: "d", criticality: "c", ignoreRules: [] }), "POST", "/api/projects"],
    ["updateProject", () => api.updateProject("p1", { name: "n", domain: "d", criticality: "c", ignoreRules: [] }), "PATCH", "/api/projects/p1"],
    ["updateProjectStatus", () => api.updateProjectStatus("p1", "Archived"), "PATCH", "/api/projects/p1/status"],
    ["listProjectScans", () => api.listProjectScans("p1"), "GET", "/api/projects/p1/scans"],
    ["getScan", () => api.getScan("s1"), "GET", "/api/scans/s1"],
    ["getAvailableAnalyzers", () => api.getAvailableAnalyzers(), "GET", "/api/scans/available-analyzers"],
    ["startScan", () => api.startScan("p1", {}), "POST", "/api/projects/p1/scans"],
    ["cancelScan", () => api.cancelScan("s1"), "POST", "/api/scans/s1/cancel"],
    ["getScanRiskScore", () => api.getScanRiskScore("s1"), "GET", "/api/scans/s1/risk-score"],
    ["overrideGateBlock", () => api.overrideGateBlock("s1", "reason", 24), "POST", "/api/scans/s1/gate-override"],
    ["generateModernizationRoadmap", () => api.generateModernizationRoadmap("s1"), "POST", "/api/ai/generate-modernization-roadmap"],
    ["explainFinding", () => api.explainFinding("f1"), "POST", "/api/ai/explain-finding"],
    ["suggestRemediation", () => api.suggestRemediation("f1"), "POST", "/api/ai/suggest-remediation"],
    ["generateReportNarrative", () => api.generateReportNarrative("s1"), "POST", "/api/ai/generate-report-narrative"],
    ["listPromptRuns", () => api.listPromptRuns(), "GET", "/api/ai/prompt-runs"],
    ["flagPromptRunForReview", () => api.flagPromptRunForReview("r1"), "POST", "/api/ai/prompt-runs/r1/mark-review"],
    ["resolvePromptRunReview", () => api.resolvePromptRunReview("r1", "note"), "POST", "/api/ai/prompt-runs/r1/resolve-review"],
    ["getGateThresholds", () => api.getGateThresholds(), "GET", "/api/risk/gate-thresholds"],
    ["updateGateThresholds", () => api.updateGateThresholds({ warnThreshold: 40, blockThreshold: 70 }), "PATCH", "/api/risk/gate-thresholds"],
    ["getAiProviderConfig", () => api.getAiProviderConfig(), "GET", "/api/settings/ai-provider"],
    ["updateAiProviderConfig", () => api.updateAiProviderConfig({ provider: "Anthropic", apiKey: "k", model: "m" }), "PUT", "/api/settings/ai-provider"],
    ["removeAiProviderConfig", () => api.removeAiProviderConfig(), "DELETE", "/api/settings/ai-provider"],
    ["listGitCredentials", () => api.listGitCredentials(), "GET", "/api/settings/git-credentials"],
    ["createGitCredential", () => api.createGitCredential({ name: "n", provider: "GitHub", host: "github.com", token: "t" }), "POST", "/api/settings/git-credentials"],
    ["deleteGitCredential", () => api.deleteGitCredential("c1"), "DELETE", "/api/settings/git-credentials/c1"],
    ["listScanFindings", () => api.listScanFindings("s1"), "GET", "/api/scans/s1/findings"],
    ["getFinding", () => api.getFinding("f1"), "GET", "/api/findings/f1"],
    ["getScanFindingsHeatmap", () => api.getScanFindingsHeatmap("s1"), "GET", "/api/scans/s1/findings/heatmap"],
    ["updateFindingStatus", () => api.updateFindingStatus("f1", { status: "InReview" }), "PATCH", "/api/findings/f1/status"],
    ["updateFindingAssignee", () => api.updateFindingAssignee("f1", null), "PATCH", "/api/findings/f1/assignee"],
    ["listScanReports", () => api.listScanReports("s1"), "GET", "/api/scans/s1/reports"],
    ["createReport", () => api.createReport("s1", "Pdf"), "POST", "/api/reports"],
    ["retryReport", () => api.retryReport("r1"), "POST", "/api/reports/r1/retry"],
    ["createRemediationPlan", () => api.createRemediationPlan(["f1"], "AutoTemplate", 2), "POST", "/api/remediation-plans"],
    ["getRemediationPlan", () => api.getRemediationPlan("pl1"), "GET", "/api/remediation-plans/pl1"],
    ["approveRemediationPlan", () => api.approveRemediationPlan("pl1"), "POST", "/api/remediation-plans/pl1/approve"],
    ["rejectRemediationPlan", () => api.rejectRemediationPlan("pl1", "no"), "POST", "/api/remediation-plans/pl1/reject"],
    ["triggerDryRun", () => api.triggerDryRun("pl1", "/p"), "POST", "/api/remediation-plans/pl1/dry-run"],
    ["getPatchRun", () => api.getPatchRun("pr1"), "GET", "/api/patch-runs/pr1"],
    ["getRemediationValidationResult", () => api.getRemediationValidationResult("pl1"), "GET", "/api/remediation-plans/pl1/validation-result"],
    ["listAuditLogs", () => api.listAuditLogs(), "GET", "/api/audit-logs"],
    ["listUsers", () => api.listUsers(), "GET", "/api/users"],
    ["createUser", () => api.createUser({ displayName: "d", username: "u", password: "p", role: "Viewer" }), "POST", "/api/users"],
    ["updateUserRole", () => api.updateUserRole("u1", "Reviewer"), "PATCH", "/api/users/u1/role"],
    ["updateUserStatus", () => api.updateUserStatus("u1", "Inactive"), "PATCH", "/api/users/u1/status"],
    ["getActivePolicy", () => api.getActivePolicy(), "GET", "/api/policies/active"],
    ["updatePolicyRule", () => api.updatePolicyRule("QD-1", { isEnabled: false, reason: "r" }), "PATCH", "/api/policies/rules/QD-1"],
    ["listPolicyPacks", () => api.listPolicyPacks(), "GET", "/api/policies/packs"],
    ["importPolicyPack", () => api.importPolicyPack("name: x"), "POST", "/api/policies/packs"],
    ["activatePolicyPack", () => api.activatePolicyPack("pk1"), "POST", "/api/policies/packs/pk1/activate"],
    ["getPolicyPackDiff", () => api.getPolicyPackDiff("pk1"), "GET", "/api/policies/packs/pk1/diff"],
    ["previewPolicyPackDiff", () => api.previewPolicyPackDiff("name: x"), "POST", "/api/policies/packs/preview-diff"],
    ["listPolicyChangeRequests", () => api.listPolicyChangeRequests(), "GET", "/api/policies/change-requests"],
    ["proposeRuleToggle", () => api.proposeRuleToggle("QD-1", false, "r", 2), "POST", "/api/policies/change-requests"],
    ["proposePackActivation", () => api.proposePackActivation("pk1", 2), "POST", "/api/policies/change-requests"],
    ["approvePolicyChangeRequest", () => api.approvePolicyChangeRequest("cr1"), "POST", "/api/policies/change-requests/cr1/approve"],
    ["rejectPolicyChangeRequest", () => api.rejectPolicyChangeRequest("cr1", "no"), "POST", "/api/policies/change-requests/cr1/reject"],
    ["getWindowsAgentStatus", () => api.getWindowsAgentStatus(), "GET", "/api/windows-agent/status"],
  ];

  it.each(cases)("%s", async (_name, call, method, path) => {
    await call();
    const { url, init } = lastCall();
    expect(url).toBe(`${BASE}${path}`);
    expect((init.method ?? "GET").toUpperCase()).toBe(method);
  });
});

describe("request bodies", () => {
  it("startScan sends nulls for unset options and drops an empty analyzer list", async () => {
    await api.startScan("p1", { enabledAnalyzers: [] });
    expect(JSON.parse(lastCall().init.body as string)).toEqual({
      path: null,
      enabledAnalyzers: null,
      timeoutSeconds: null,
      scanMode: null,
      buildTestEnabled: false,
      gitUrl: null,
      gitRef: null,
      gitCredentialId: null,
    });
  });

  it("startScan forwards provided options", async () => {
    await api.startScan("p1", {
      path: "/p",
      enabledAnalyzers: ["A"],
      timeoutSeconds: 60,
      scanMode: "Differential",
      buildTestEnabled: true,
      gitUrl: "https://x/y.git",
      gitRef: "main",
      gitCredentialId: "c1",
    });
    expect(JSON.parse(lastCall().init.body as string)).toMatchObject({
      path: "/p",
      enabledAnalyzers: ["A"],
      timeoutSeconds: 60,
      scanMode: "Differential",
      buildTestEnabled: true,
      gitCredentialId: "c1",
    });
  });

  it("updateFindingStatus defaults reason/expiresAt to null", async () => {
    await api.updateFindingStatus("f1", { status: "Suppressed", reason: "r", expiresAt: "2030-01-01" });
    expect(JSON.parse(lastCall().init.body as string)).toEqual({ status: "Suppressed", reason: "r", expiresAt: "2030-01-01" });
    await api.updateFindingStatus("f1", { status: "InReview" });
    expect(JSON.parse(lastCall().init.body as string)).toEqual({ status: "InReview", reason: null, expiresAt: null });
  });

  it("createRemediationPlan sends finding ids, strategy and approval count", async () => {
    await api.createRemediationPlan(["f1", "f2"], "AutoTemplate", 3);
    expect(JSON.parse(lastCall().init.body as string)).toMatchObject({ findingIds: ["f1", "f2"], strategy: "AutoTemplate", requiredApprovalCount: 3 });
  });

  it("importPolicyPack sends the raw YAML as the body", async () => {
    await api.importPolicyPack("name: x\nversion: 1");
    expect(lastCall().init.body).toBe("name: x\nversion: 1");
  });
});

describe("query string filters", () => {
  it("listScanFindings serialises every filter including zero values", async () => {
    await api.listScanFindings("s1", { severity: "High", category: "Security", status: "Open", skip: 0, take: 25 });
    expect(lastCall().url).toBe(`${BASE}/api/scans/s1/findings?severity=High&category=Security&status=Open&skip=0&take=25`);
  });

  it("listPromptRuns serialises filters", async () => {
    await api.listPromptRuns({ templateId: "t", status: "NeedsReview", skip: 10, take: 5 });
    expect(lastCall().url).toBe(`${BASE}/api/ai/prompt-runs?templateId=t&status=NeedsReview&skip=10&take=5`);
  });

  it("listAuditLogs serialises filters", async () => {
    await api.listAuditLogs({ action: "A", entityType: "E", projectId: "p", from: "2030-01-01", to: "2030-02-01", skip: 1, take: 2 });
    expect(lastCall().url).toBe(
      `${BASE}/api/audit-logs?action=A&entityType=E&projectId=p&from=2030-01-01&to=2030-02-01&skip=1&take=2`,
    );
  });

  it("omits the query string when no filters are given", async () => {
    await api.listScanFindings("s1");
    expect(lastCall().url).toBe(`${BASE}/api/scans/s1/findings`);
  });
});

describe("apiFetch behaviour", () => {
  it("sends the bearer token when one is stored and a JSON content type", async () => {
    setToken("tok123");
    await api.getMe();
    const headers = lastCall().init.headers as Record<string, string>;
    expect(headers.Authorization).toBe("Bearer tok123");
    expect(headers["Content-Type"]).toBe("application/json");
  });

  it("omits Authorization without a token", async () => {
    await api.getMe();
    expect((lastCall().init.headers as Record<string, string>).Authorization).toBeUndefined();
  });

  it("returns a friendly result when the network call throws", async () => {
    fetchMock.mockRejectedValueOnce(new TypeError("fetch failed"));
    const result = await api.getMe();
    expect(result).toEqual({ ok: false, status: 0, data: null, message: "Qodrion API'ye ulaşılamadı." });
  });

  it("extracts the message of a non-OK JSON response", async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ message: "Yetkisiz." }, 403));
    const result = await api.getMe();
    expect(result.ok).toBe(false);
    expect(result.status).toBe(403);
    expect(result.message).toBe("Yetkisiz.");
  });

  it("returns data for a successful response", async () => {
    fetchMock.mockResolvedValueOnce(
      jsonResponse({ id: "1", tenantId: "t", displayName: "A", username: "a", role: "Admin", status: "Active" }),
    );
    const result = await api.getMe();
    expect(result).toMatchObject({ ok: true, status: 200, data: { id: "1" } });
  });

  it("tolerates an empty/non-JSON body", async () => {
    fetchMock.mockResolvedValueOnce(new Response("", { status: 200 }));
    const result = await api.getMe();
    expect(result.data).toBeNull();
    expect(result.ok).toBe(true);
  });
});

describe("downloadReport", () => {
  it("returns a friendly error when the network fails", async () => {
    fetchMock.mockRejectedValueOnce(new Error("down"));
    expect(await api.downloadReport({ id: "r1", format: "Pdf" })).toEqual({ ok: false, message: "Qodrion API'ye ulaşılamadı." });
  });

  it("surfaces the server message on a non-OK response", async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ message: "Rapor hazır değil." }, 409));
    expect(await api.downloadReport({ id: "r1", format: "Pdf" })).toEqual({ ok: false, message: "Rapor hazır değil." });
  });

  it("falls back to a default message when the error body is not JSON", async () => {
    fetchMock.mockResolvedValueOnce(new Response("oops", { status: 500 }));
    expect(await api.downloadReport({ id: "r1", format: "Pdf" })).toEqual({ ok: false, message: "Rapor indirilemedi." });
  });

  it.each([
    ["Markdown", "md"],
    ["Docx", "docx"],
    ["Pdf", "pdf"],
    ["Other", "bin"],
  ])("downloads %s via a temporary link named with the .%s extension", async (format, extension) => {
    fetchMock.mockResolvedValueOnce(new Response("data", { status: 200 }));
    const createObjectURL = vi.fn(() => "blob:fake");
    const revokeObjectURL = vi.fn();
    vi.stubGlobal("URL", Object.assign(URL, { createObjectURL, revokeObjectURL }));
    const clicks: string[] = [];
    const clickSpy = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
      clicks.push(this.download);
    });

    const result = await api.downloadReport({ id: "r1", format });

    expect(result).toEqual({ ok: true });
    expect(clicks).toEqual([`report-r1.${extension}`]);
    expect(revokeObjectURL).toHaveBeenCalledWith("blob:fake");
    clickSpy.mockRestore();
  });
});

describe("fetchReportPreview", () => {
  it("returns a friendly error on network failure", async () => {
    fetchMock.mockRejectedValueOnce(new Error("down"));
    expect(await api.fetchReportPreview({ id: "r1", format: "Pdf" })).toEqual({ ok: false, message: "Qodrion API'ye ulaşılamadı." });
  });

  it("returns the server message or a default for non-OK responses", async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ message: "Yok." }, 404));
    expect(await api.fetchReportPreview({ id: "r1", format: "Pdf" })).toEqual({ ok: false, message: "Yok." });
    fetchMock.mockResolvedValueOnce(new Response("x", { status: 500 }));
    expect(await api.fetchReportPreview({ id: "r1", format: "Pdf" })).toEqual({ ok: false, message: "Rapor önizlemesi yüklenemedi." });
  });

  it("returns raw text for Markdown", async () => {
    fetchMock.mockResolvedValueOnce(new Response("# Başlık", { status: 200 }));
    expect(await api.fetchReportPreview({ id: "r1", format: "Markdown" })).toEqual({ ok: true, kind: "markdown", text: "# Başlık" });
  });

  it("returns an object URL for PDF", async () => {
    vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: vi.fn(() => "blob:pdf") }));
    fetchMock.mockResolvedValueOnce(new Response("%PDF", { status: 200 }));
    expect(await api.fetchReportPreview({ id: "r1", format: "Pdf" })).toEqual({ ok: true, kind: "pdf", blobUrl: "blob:pdf" });
  });
});

describe("exportPolicyPack", () => {
  it("returns the YAML text on success", async () => {
    setToken("t");
    fetchMock.mockResolvedValueOnce(new Response("name: x", { status: 200 }));
    expect(await api.exportPolicyPack("pk1")).toEqual({ ok: true, text: "name: x" });
    expect(((lastCall().init.headers ?? {}) as Record<string, string>).Authorization).toBe("Bearer t");
  });

  it("returns the body as the message on failure", async () => {
    fetchMock.mockResolvedValueOnce(new Response("Bulunamadı", { status: 404 }));
    expect(await api.exportPolicyPack("pk1")).toEqual({ ok: false, text: null, message: "Bulunamadı" });
  });

  it("returns a friendly error on network failure", async () => {
    fetchMock.mockRejectedValueOnce(new Error("down"));
    expect(await api.exportPolicyPack("pk1")).toEqual({ ok: false, text: null, message: "Qodrion API'ye ulaşılamadı." });
  });
});
