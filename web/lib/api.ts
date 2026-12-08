import type { ZodType } from "zod";
import { getToken } from "./auth";
import {
  loginResponseSchema,
  meResponseSchema,
  projectResponseSchema,
  scanRunResponseSchema,
} from "./schemas";

/**
 * QODR-0162 — API adresi çalışma zamanında `/config.js` ile (window.__QODRION_CONFIG__) gelir; böylece
 * `API_PORT`/host değişince imaj yeniden derlenmez. Yedek: build-time NEXT_PUBLIC_API_BASE_URL, sonra varsayılan.
 */
export function getApiBaseUrl(): string {
  const runtime =
    typeof window !== "undefined"
      ? (window as unknown as { __QODRION_CONFIG__?: { apiBaseUrl?: string } }).__QODRION_CONFIG__?.apiBaseUrl
      : undefined;
  return runtime ?? process.env.NEXT_PUBLIC_API_BASE_URL ?? "http://localhost:8080";
}

export type SetupStatusResponse = { setupRequired: boolean };
export type LoginResponse = { token: string; username: string; role: string };
export type MeResponse = {
  id: string;
  tenantId: string;
  displayName: string;
  username: string;
  role: string;
  status: string;
};
export type ProjectResponse = {
  id: string;
  name: string;
  domain: string;
  criticality: string;
  techStackJson: string | null;
  createdAtUtc: string;
  gitProvider: string | null;
  isGitSourced: boolean;
  status: string;
  ignoreRules: string[] | null;
};

export type ApiResult<T> = { ok: boolean; status: number; data: T | null; message?: string };

/**
 * `schema` verilirse BAŞARILI (2xx) yanıtın gövdesi çalışma zamanında doğrulanır; uyuşmazlıkta `ok: false`
 * ve anlaşılır bir mesaj döner (bileşenler beklenmeyen şekille çökmez).
 */
async function apiFetch<T>(path: string, options: RequestInit = {}, schema?: ZodType<T>): Promise<ApiResult<T>> {
  const token = getToken();
  const headers: HeadersInit = {
    "Content-Type": "application/json",
    ...(token ? { Authorization: `Bearer ${token}` } : {}),
    ...(options.headers ?? {}),
  };

  let response: Response;
  try {
    response = await fetch(`${getApiBaseUrl()}${path}`, { ...options, headers });
  } catch {
    return { ok: false, status: 0, data: null, message: "Qodrion API'ye ulaşılamadı." };
  }

  let data: T | null = null;
  let message: string | undefined;
  try {
    const json = await response.json();
    data = json as T;
    if (!response.ok && json && typeof json === "object" && "message" in json) {
      message = String((json as { message?: unknown }).message ?? "");
    }
  } catch {
    data = null;
  }

  if (response.ok && schema && data !== null) {
    const parsed = schema.safeParse(data);
    if (!parsed.success) {
      console.error(`API yanıtı sözleşmeye uymuyor (${path}):`, parsed.error.issues);
      return { ok: false, status: response.status, data: null, message: "Sunucu yanıtı beklenen biçimde değil." };
    }
  }

  return { ok: response.ok, status: response.status, data, message };
}

export function getAuthStatus() {
  return apiFetch<SetupStatusResponse>("/api/auth/status");
}

export function firstAdminSetup(input: {
  tenantName: string;
  displayName: string;
  username: string;
  password: string;
}) {
  return apiFetch<MeResponse>("/api/setup/first-admin", {
    method: "POST",
    body: JSON.stringify({
      tenantName: input.tenantName,
      displayName: input.displayName,
      username: input.username,
      password: input.password,
    }),
  });
}

// QODR-0095 — `first-admin-setup`'ın aksine hiçbir gate yok, her zaman
// yeni bir tenant + admin oluşturur.
export function createTenant(input: {
  tenantName: string;
  displayName: string;
  username: string;
  password: string;
}) {
  return apiFetch<MeResponse>("/api/tenants", {
    method: "POST",
    body: JSON.stringify({
      tenantName: input.tenantName,
      displayName: input.displayName,
      username: input.username,
      password: input.password,
    }),
  });
}

export function login(username: string, password: string, rememberMe = false) {
  return apiFetch<LoginResponse>(
    "/api/auth/login",
    { method: "POST", body: JSON.stringify({ username, password, rememberMe }) },
    loginResponseSchema,
  );
}

/** QODR-0181 — süresi dolmamış token ile yeni token alır (oturum uzatma). */
export function refreshSession(rememberMe: boolean) {
  return apiFetch<LoginResponse>(
    "/api/auth/refresh",
    { method: "POST", body: JSON.stringify({ rememberMe }) },
    loginResponseSchema,
  );
}

export function getMe() {
  return apiFetch<MeResponse>("/api/me", {}, meResponseSchema);
}

export function listProjects() {
  return apiFetch<ProjectResponse[]>("/api/projects", {}, projectResponseSchema.array());
}

export type FolderEntry = { name: string; path: string; looksLikeProject: boolean };
export type FolderListing = {
  /** Boşsa (isRootList) bu düzeyde klasör seçilemez. */
  current: string;
  /** null: üst düzey; "" : tarama kökleri listesine dön. */
  parent: string | null;
  directories: FolderEntry[];
  truncated: boolean;
  /** Birden çok tarama kökü varken en üst düzey: girdiler köklerin kendisidir. */
  isRootList: boolean;
};

/** Tarama kökü (QODRION_SCAN_ROOT) altındaki alt klasörleri listeler; `path` boşsa kök. */
export function browseFolders(path?: string) {
  const query = path ? `?path=${encodeURIComponent(path)}` : "";
  return apiFetch<FolderListing>(`/api/fs/browse${query}`);
}

export function getProject(id: string) {
  return apiFetch<ProjectResponse>(`/api/projects/${id}`, {}, projectResponseSchema);
}

/** QODR-0151 — `path` ve `gitUrl` birbirini dışlar: tam olarak biri verilmeli. */
export function createProject(input: {
  name: string;
  path?: string;
  domain: string;
  criticality: string;
  ignoreRules: string[];
  gitUrl?: string;
  gitRef?: string;
  gitCredentialId?: string;
}) {
  return apiFetch<ProjectResponse>("/api/projects", {
    method: "POST",
    body: JSON.stringify(input),
  });
}

/** QODR-0152 — Path/GitUrl kasıtlı olarak düzenlenemez: bir projenin kaynağı oluşturulduktan sonra sabittir. */
export function updateProject(
  id: string,
  input: { name: string; domain: string; criticality: string; ignoreRules: string[] },
) {
  return apiFetch<ProjectResponse>(`/api/projects/${id}`, {
    method: "PATCH",
    body: JSON.stringify(input),
  });
}

export function updateProjectStatus(id: string, status: string) {
  return apiFetch<ProjectResponse>(`/api/projects/${id}/status`, {
    method: "PATCH",
    body: JSON.stringify({ status }),
  });
}

/** Projeyi taramaları, bulguları ve raporlarıyla birlikte KALICI siler (yalnızca Admin). */
export function deleteProject(id: string) {
  return apiFetch<null>(`/api/projects/${id}`, { method: "DELETE" });
}

/** QODR-0167 — v6.1 §6 tarama türleri. Commit A–B farkı Faz 2, uzak PR analizi Faz 3 (roadmap; arayüzde pasif). */
export type ScanMode = "Full" | "Incremental" | "Differential";

export type ScanRunResponse = {
  id: string;
  projectId: string;
  status: string;
  profile: string;
  scanMode: string;
  buildTestEnabled: boolean;
  startedAtUtc: string | null;
  finishedAtUtc: string | null;
  scoreSummaryJson: string | null;
  createdAtUtc: string;
  // QODR-0171 — RepositorySnapshot: taranan kaynağın Git kimliği (Git yoksa null).
  commitSha: string | null;
  branch: string | null;
  // QODR-0173 — Worker'ın build/test sonucu; istenmediyse null.
  buildTest: BuildTestResultResponse | null;
};

/** QODR-0173 — `outcome`: NotRun | Passed | BuildFailed | TestsFailed | TimedOut. */
export type BuildTestResultResponse = {
  outcome: string;
  buildErrors: number;
  buildWarnings: number;
  testsTotal: number | null;
  testsPassed: number | null;
  testsFailed: number | null;
  testsSkipped: number | null;
  lineCoveragePercent: number | null;
  reason: string | null;
  outputTail: string | null;
};

export function listProjectScans(projectId: string) {
  return apiFetch<ScanRunResponse[]>(`/api/projects/${projectId}/scans`, {}, scanRunResponseSchema.array());
}

export function getScan(scanId: string) {
  return apiFetch<ScanRunResponse>(`/api/scans/${scanId}`, {}, scanRunResponseSchema);
}

export function getAvailableAnalyzers() {
  return apiFetch<string[]>("/api/scans/available-analyzers");
}

/** QODR-0151 — `path` ve `gitUrl` birbirini dışlar: tam olarak biri verilmeli. */
export function startScan(
  projectId: string,
  input: {
    path?: string;
    enabledAnalyzers?: string[];
    timeoutSeconds?: number;
    /** QODR-0167 — "Full" | "Incremental" | "Differential" (varsayılan Full). */
    scanMode?: ScanMode;
    /** QODR-0173 — build/test doğrulaması (yalnızca Worker'da operatör etkinleştirdiyse çalışır). */
    buildTestEnabled?: boolean;
    gitUrl?: string;
    gitRef?: string;
    gitCredentialId?: string;
  },
) {
  return apiFetch<ScanRunResponse>(`/api/projects/${projectId}/scans`, {
    method: "POST",
    body: JSON.stringify({
      path: input.path ?? null,
      enabledAnalyzers: input.enabledAnalyzers && input.enabledAnalyzers.length > 0 ? input.enabledAnalyzers : null,
      timeoutSeconds: input.timeoutSeconds ?? null,
      scanMode: input.scanMode ?? null,
      buildTestEnabled: input.buildTestEnabled ?? false,
      gitUrl: input.gitUrl ?? null,
      gitRef: input.gitRef ?? null,
      gitCredentialId: input.gitCredentialId ?? null,
    }),
  });
}

/** QODR-0172 — geri alma rehberi gösterildiğinde API `RollbackGuidanceShown` audit olayını yazar. */
export type RollbackGuidanceResponse = { patchRunId: string; autoRevert: boolean; steps: string[] };

export function showRollbackGuidance(patchRunId: string) {
  return apiFetch<RollbackGuidanceResponse>(`/api/patch-runs/${patchRunId}/rollback-guidance`, { method: "POST" });
}

export function cancelScan(scanId: string) {
  return apiFetch<ScanRunResponse>(`/api/scans/${scanId}/cancel`, {
    method: "POST",
  });
}

export type RiskScoreResponse = {
  scanRunId: string;
  overallScore: number;
  gateResult: string;
  severityFactor: number;
  businessCriticalityFactor: number;
  blastRadiusFactor: number;
  testCoverageRiskFactor: number;
  confidenceFactor: number;
  legacyObsolescenceIndex: number;
  legacyObsolescenceCategory: string;
  createdAtUtc: string;
  // QODR-0122 — Break-Glass: yalnızca AKTİF (süresi dolmamış) bir override varsa true.
  isGateOverridden: boolean;
  gateOverrideExpiresAtUtc: string | null;
  gateOverrideReason: string | null;
  // QODR-0171 — v6.1 RiskScore.scope_type / thresholds_json (gate'in hesaplandığı eşikler).
  scopeType: string;
  thresholdsJson: string | null;
  // QODR-0173 — beş gate'in ayrı kararları, kategori skorları ve faktör kaynakları (eski kayıtlarda null).
  gates: GateDecision[] | null;
  categoryScores: Record<string, number> | null;
  blastRadiusSource: string;
  testCoverageRiskSource: string;
};

/** `result`: Pass | Warn | Block | NotEvaluated. */
export type GateDecision = { gate: string; result: string; reason: string };

export function getScanRiskScore(scanId: string) {
  return apiFetch<RiskScoreResponse>(`/api/scans/${scanId}/risk-score`);
}

export type GateOverrideResponse = {
  id: string;
  scanRunId: string;
  approverUserId: string;
  reason: string;
  expiresAtUtc: string;
  createdAtUtc: string;
};

export function overrideGateBlock(scanId: string, reason: string, validHours: number) {
  return apiFetch<GateOverrideResponse>(`/api/scans/${scanId}/gate-override`, {
    method: "POST",
    body: JSON.stringify({ reason, validHours }),
  });
}

// QODR-0087 — Web Console'daki ilk AI-tetiklemeli ekran; yalnızca
// modernization roadmap endpoint'i için (bkz. QODR-0084'ün kapsam
// düzeltmesi — diğer 3 AI endpoint'inin hâlâ UI'ı yok).
export type AiCompletionResponse = {
  promptRunId: string;
  text: string;
  status: string;
  // QODR-0170 — yanıtı üreten sağlayıcı; isStub=true ise gerçek bir yapay zekâ DEĞİL, deterministik yer tutucu.
  model: string;
  isStub: boolean;
};

export function generateModernizationRoadmap(scanId: string) {
  return apiFetch<AiCompletionResponse>("/api/ai/generate-modernization-roadmap", {
    method: "POST",
    body: JSON.stringify({ scanRunId: scanId }),
  });
}

// QODR-0089 — Finding Detail Dialog'daki iki AI aksiyonu.
export function explainFinding(findingId: string) {
  return apiFetch<AiCompletionResponse>("/api/ai/explain-finding", {
    method: "POST",
    body: JSON.stringify({ findingId }),
  });
}

export function suggestRemediation(findingId: string) {
  return apiFetch<AiCompletionResponse>("/api/ai/suggest-remediation", {
    method: "POST",
    body: JSON.stringify({ findingId }),
  });
}

// QODR-0090 — Report Center'daki AI aksiyonu.
export function generateReportNarrative(scanId: string) {
  return apiFetch<AiCompletionResponse>("/api/ai/generate-report-narrative", {
    method: "POST",
    body: JSON.stringify({ scanRunId: scanId }),
  });
}

// QODR-0091 — PromptRun geçmişi (audit/metadata trail; gerçek prompt/
// response metni hiçbir zaman saklanmadığı için burada da yok).
export type PromptRunResponse = {
  id: string;
  templateId: string;
  templateVersion: string;
  model: string;
  tokenCount: number;
  contextHash: string;
  responseHash: string;
  redactionApplied: boolean;
  status: string;
  createdAtUtc: string;
  reviewedByUserId: string | null;
  reviewedAtUtc: string | null;
  reviewNote: string | null;
  /** NeedsReview'e düşme nedeni (doğrulayıcı gerekçesi). */
  reviewReason?: string | null;
  /** Kaydın ait olduğu proje/tarama; kaynak silinmişse null. */
  projectId?: string | null;
  projectName?: string | null;
  scanRunId?: string | null;
  /** Kaynak proje arşivliyse true. */
  projectArchived?: boolean | null;
};

export type PromptRunFindingItem = {
  id: string;
  ruleId: string;
  title: string;
  severity: string;
  category: string;
  filePath: string;
  lineStart: number | null;
};

export type PromptRunDetailResponse = {
  run: PromptRunResponse;
  findingCount: number;
  findings: PromptRunFindingItem[];
  reviewedByName: string | null;
};

export function getPromptRunDetail(id: string) {
  return apiFetch<PromptRunDetailResponse>(`/api/ai/prompt-runs/${id}/detail`);
}

export type PromptRunFilters = {
  templateId?: string;
  status?: string;
  includeArchived?: boolean;
  skip?: number;
  take?: number;
};

export function listPromptRuns(filters: PromptRunFilters = {}) {
  const params = new URLSearchParams();
  if (filters.templateId) params.set("templateId", filters.templateId);
  if (filters.status) params.set("status", filters.status);
  if (filters.includeArchived) params.set("includeArchived", "true");
  if (filters.skip !== undefined) params.set("skip", String(filters.skip));
  if (filters.take !== undefined) params.set("take", String(filters.take));
  const qs = params.toString();
  return apiFetch<PromptRunResponse[]>(`/api/ai/prompt-runs${qs ? `?${qs}` : ""}`);
}

export function flagPromptRunForReview(id: string) {
  return apiFetch<PromptRunResponse>(`/api/ai/prompt-runs/${id}/mark-review`, { method: "POST" });
}

/** Kaynağı (proje/tarama) silinmiş yetim bir AI kaydını siler (Admin). */
export function deletePromptRun(id: string) {
  return apiFetch<null>(`/api/ai/prompt-runs/${id}`, { method: "DELETE" });
}

// QODR-0148 — NeedsReview'i kapatan tek aksiyon. Yalnızca mevcut durum
// NeedsReview iken izinlidir (backend'de de doğrulanır).
export function resolvePromptRunReview(id: string, note?: string) {
  return apiFetch<PromptRunResponse>(`/api/ai/prompt-runs/${id}/resolve-review`, {
    method: "POST",
    body: JSON.stringify({ note: note?.trim() || undefined }),
  });
}

// QODR-0082 — tenant başına yapılandırılabilir gate eşikleri.
export type GateThresholdResponse = {
  warnThreshold: number;
  blockThreshold: number;
  updatedAtUtc: string | null;
  updatedByUserId: string | null;
};

export function getGateThresholds() {
  return apiFetch<GateThresholdResponse>("/api/risk/gate-thresholds");
}

export function updateGateThresholds(input: { warnThreshold: number; blockThreshold: number }) {
  return apiFetch<GateThresholdResponse>("/api/risk/gate-thresholds", {
    method: "PATCH",
    body: JSON.stringify(input),
  });
}

/** QODR-0109 — `provider`/`model` `null` olabilir (hiç yapılandırılmamış). API key hiçbir zaman döndürülmez. */
export type TenantAiConfigResponse = {
  provider: string | null;
  model: string | null;
  hasApiKey: boolean;
  updatedAtUtc: string | null;
};

export function getAiProviderConfig() {
  return apiFetch<TenantAiConfigResponse>("/api/settings/ai-provider");
}

export function updateAiProviderConfig(input: { provider: string; apiKey: string; model: string }) {
  return apiFetch<TenantAiConfigResponse>("/api/settings/ai-provider", {
    method: "PUT",
    body: JSON.stringify(input),
  });
}

export type TestAiProviderResponse = {
  ok: boolean;
  message: string;
  provider: string | null;
  model: string | null;
  latencyMs: number;
};

/** Bağlantı testi: apiKey boşsa kayıtlı yapılandırma kullanılır. Anahtar yanıtta dönmez. */
export function testAiProviderConfig(input: { provider?: string; apiKey?: string; model?: string }) {
  return apiFetch<TestAiProviderResponse>("/api/settings/ai-provider/test", {
    method: "POST",
    body: JSON.stringify(input),
  });
}

/** `tier`: Economy | Balanced | Performance | Premium | Unknown. Etiket/yorum model adı ailesine göre GENEL bir değerlendirmedir. */
export type AiModelOption = {
  id: string;
  displayName: string | null;
  tier: string;
  tierLabel: string;
  comment: string;
  recommended: boolean;
};

export type ListAiModelsResponse = { ok: boolean; message: string; models: AiModelOption[] };

/** "Hesabınızdaki modeller": apiKey boşsa (aynı sağlayıcı için) kayıtlı anahtar kullanılır. */
export function listAiProviderModels(input: { provider: string; apiKey?: string }) {
  return apiFetch<ListAiModelsResponse>("/api/settings/ai-provider/models", {
    method: "POST",
    body: JSON.stringify(input),
  });
}

export function removeAiProviderConfig() {
  return apiFetch<void>("/api/settings/ai-provider", { method: "DELETE" });
}

/**
 * QODR-0151 — bir tenant birden fazla Git kimlik bilgisi tutabilir (TenantAiConfig'in aksine, tekil değil). Token hiçbir zaman döndürülmez.
 * QODR-0155 — `host`, bu credential'ın kullanılabileceği TEK host'tur (ör. "github.com"); credential, GitUrl'de yazılan başka bir host'a kullanılamaz.
 */
export type GitCredentialResponse = {
  id: string;
  name: string;
  provider: string;
  host: string | null;
  username: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
};

export function listGitCredentials() {
  return apiFetch<GitCredentialResponse[]>("/api/settings/git-credentials");
}

export function createGitCredential(input: { name: string; provider: string; host: string; username?: string; token: string }) {
  return apiFetch<GitCredentialResponse>("/api/settings/git-credentials", {
    method: "POST",
    body: JSON.stringify(input),
  });
}

export function deleteGitCredential(id: string) {
  return apiFetch<void>(`/api/settings/git-credentials/${id}`, { method: "DELETE" });
}

export type FindingResponse = {
  id: string;
  scanRunId: string;
  ruleId: string;
  title: string;
  category: string;
  severity: string;
  confidence: string;
  filePath: string;
  lineStart: number | null;
  lineEnd: number | null;
  evidenceType: string;
  evidenceHash: string | null;
  analyzerName: string;
  analyzerVersion: string;
  remediationHint: string | null;
  lifecycleStatus: string;
  createdAtUtc: string;
  assignedToUserId: string | null;
  // QODR-0171 — yalnızca bulgu DETAYINDA dolu (ayrı FindingEvidence tablosu).
  evidence?: FindingEvidenceResponse[] | null;
};

/** QODR-0171 — konum + hash + (varsa) redakte/kırpılmış kısa bağlam; tam kaynak kod hiçbir zaman saklanmaz. */
export type FindingEvidenceResponse = {
  id: string;
  evidenceType: string;
  location: string;
  snippetHash: string | null;
  redactedSnippet: string | null;
};

export type FindingFilters = {
  severity?: string;
  category?: string;
  status?: string;
  skip?: number;
  take?: number;
};

export function listScanFindings(scanId: string, filters: FindingFilters = {}) {
  const params = new URLSearchParams();
  if (filters.severity) params.set("severity", filters.severity);
  if (filters.category) params.set("category", filters.category);
  if (filters.status) params.set("status", filters.status);
  if (filters.skip !== undefined) params.set("skip", String(filters.skip));
  if (filters.take !== undefined) params.set("take", String(filters.take));
  const qs = params.toString();
  return apiFetch<FindingResponse[]>(`/api/scans/${scanId}/findings${qs ? `?${qs}` : ""}`);
}

export function getFinding(findingId: string) {
  return apiFetch<FindingResponse>(`/api/findings/${findingId}`);
}

export type FindingsHeatmapCell = {
  category: string;
  severity: string;
  count: number;
};

export function getScanFindingsHeatmap(scanId: string) {
  return apiFetch<FindingsHeatmapCell[]>(`/api/scans/${scanId}/findings/heatmap`);
}

export function updateFindingStatus(
  findingId: string,
  input: { status: string; reason?: string; expiresAt?: string },
) {
  return apiFetch<FindingResponse>(`/api/findings/${findingId}/status`, {
    method: "PATCH",
    body: JSON.stringify({
      status: input.status,
      reason: input.reason ?? null,
      expiresAt: input.expiresAt ?? null,
    }),
  });
}

export function updateFindingAssignee(findingId: string, userId: string | null) {
  return apiFetch<FindingResponse>(`/api/findings/${findingId}/assignee`, {
    method: "PATCH",
    body: JSON.stringify({ userId }),
  });
}

export type ReportResponse = {
  id: string;
  scanRunId: string;
  format: string;
  status: string;
  failureReason: string | null;
  generatedAtUtc: string | null;
  templateVersion: string;
  createdAtUtc: string;
};

export function listScanReports(scanId: string) {
  return apiFetch<ReportResponse[]>(`/api/scans/${scanId}/reports`);
}

export function createReport(scanRunId: string, format: string) {
  return apiFetch<ReportResponse>("/api/reports", {
    method: "POST",
    body: JSON.stringify({ scanRunId, format }),
  });
}

/** Rapor kaydını ve dosyasını siler; üretimi süren rapor silinemez (409). */
export function deleteReport(reportId: string) {
  return apiFetch<null>(`/api/reports/${reportId}`, { method: "DELETE" });
}

export function retryReport(reportId: string) {
  return apiFetch<ReportResponse>(`/api/reports/${reportId}/retry`, {
    method: "POST",
  });
}

const REPORT_FORMAT_EXTENSIONS: Record<string, string> = {
  Markdown: "md",
  Docx: "docx",
  Pdf: "pdf",
};

/**
 * `Content-Disposition` cross-origin fetch'te CORS `exposeHeaders`
 * yapılandırılmadığından okunamayabilir; bu yüzden dosya adı format'a
 * göre client-side üretilir (backend değişikliği gerektirmez).
 */
export async function downloadReport(
  report: Pick<ReportResponse, "id" | "format">,
): Promise<{ ok: boolean; message?: string }> {
  const token = getToken();
  let response: Response;
  try {
    response = await fetch(`${getApiBaseUrl()}/api/reports/${report.id}/download`, {
      headers: token ? { Authorization: `Bearer ${token}` } : {},
    });
  } catch {
    return { ok: false, message: "Qodrion API'ye ulaşılamadı." };
  }

  if (!response.ok) {
    let message: string | undefined;
    try {
      const json = await response.json();
      message = typeof json?.message === "string" ? json.message : undefined;
    } catch {
      message = undefined;
    }
    return { ok: false, message: message ?? "Rapor indirilemedi." };
  }

  const extension = REPORT_FORMAT_EXTENSIONS[report.format] ?? "bin";
  const blob = await response.blob();
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = `report-${report.id}.${extension}`;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);

  return { ok: true };
}

export type ReportPreview =
  | { ok: true; kind: "pdf"; blobUrl: string }
  | { ok: true; kind: "markdown"; text: string }
  | { ok: false; message: string };

/**
 * QODR-0107 — yalnızca tarayıcıda gerçekten önizlenebilen formatlar
 * (Pdf: yerleşik viewer, Markdown: ham metin). Docx için çağrılmaz —
 * tarayıcılar bunu render edemez, "İndir" davranışı değişmeden kalır.
 */
export async function fetchReportPreview(report: Pick<ReportResponse, "id" | "format">): Promise<ReportPreview> {
  const token = getToken();
  let response: Response;
  try {
    response = await fetch(`${getApiBaseUrl()}/api/reports/${report.id}/download`, {
      headers: token ? { Authorization: `Bearer ${token}` } : {},
    });
  } catch {
    return { ok: false, message: "Qodrion API'ye ulaşılamadı." };
  }

  if (!response.ok) {
    let message: string | undefined;
    try {
      const json = await response.json();
      message = typeof json?.message === "string" ? json.message : undefined;
    } catch {
      message = undefined;
    }
    return { ok: false, message: message ?? "Rapor önizlemesi yüklenemedi." };
  }

  if (report.format === "Markdown") {
    return { ok: true, kind: "markdown", text: await response.text() };
  }

  const blob = await response.blob();
  return { ok: true, kind: "pdf", blobUrl: URL.createObjectURL(blob) };
}

export type RemediationPlanResponse = {
  id: string;
  findingIds: string[];
  strategy: string;
  status: string;
  rejectionReason: string | null;
  approvedByUserId: string | null;
  approvedAtUtc: string | null;
  createdAtUtc: string;
  // QODR-0116 — "N-of-M" onay: approvedCount, requiredApprovalCount'a ulaşınca plan Approved'a geçer.
  approvedCount: number;
  requiredApprovalCount: number;
  // Araç commit/push yapmaz; geliştirici uyguladığını bildirir (commit/dal/not) ve audit log'a işlenir.
  appliedByUserId?: string | null;
  appliedAtUtc?: string | null;
  appliedCommitRef?: string | null;
  appliedBranch?: string | null;
  appliedNote?: string | null;
};

export function markRemediationPlanApplied(id: string, input: { commitRef: string; branch?: string; note?: string }) {
  return apiFetch<RemediationPlanResponse>(`/api/remediation-plans/${id}/mark-applied`, {
    method: "POST",
    body: JSON.stringify({ commitRef: input.commitRef, branch: input.branch ?? null, note: input.note ?? null }),
  });
}

export function createRemediationPlan(findingIds: string[], strategy?: string, requiredApprovalCount?: number) {
  return apiFetch<RemediationPlanResponse>("/api/remediation-plans", {
    method: "POST",
    body: JSON.stringify({ findingIds, strategy: strategy ?? null, requiredApprovalCount: requiredApprovalCount ?? null }),
  });
}

export function getRemediationPlan(id: string) {
  return apiFetch<RemediationPlanResponse>(`/api/remediation-plans/${id}`);
}

export function approveRemediationPlan(id: string) {
  return apiFetch<RemediationPlanResponse>(`/api/remediation-plans/${id}/approve`, {
    method: "POST",
  });
}

export function rejectRemediationPlan(id: string, reason: string) {
  return apiFetch<RemediationPlanResponse>(`/api/remediation-plans/${id}/reject`, {
    method: "POST",
    body: JSON.stringify({ reason }),
  });
}

export type PatchRunResponse = {
  id: string;
  remediationPlanId: string;
  status: string;
  diffText: string | null;
  validationDiagnostics: string | null;
  createdAtUtc: string;
  completedAtUtc: string | null;
  // QODR-0175 — geçici kopyada yamalı build/test sonucu (NotRun | Passed | BuildFailed | TestsFailed | TimedOut) ve yerel dal önerisi.
  buildOutcome?: string | null;
  branchSuggestion?: string | null;
};

export function triggerDryRun(planId: string, path: string) {
  return apiFetch<PatchRunResponse>(`/api/remediation-plans/${planId}/dry-run`, {
    method: "POST",
    body: JSON.stringify({ path }),
  });
}

export function getPatchRun(id: string) {
  return apiFetch<PatchRunResponse>(`/api/patch-runs/${id}`);
}

export function getRemediationValidationResult(planId: string) {
  return apiFetch<PatchRunResponse>(`/api/remediation-plans/${planId}/validation-result`);
}

export type AuditLogResponse = {
  id: string;
  actorId: string | null;
  action: string;
  entityType: string;
  entityId: string;
  metadataJson: string | null;
  timestampUtc: string;
};

export type AuditLogFilters = {
  action?: string;
  entityType?: string;
  projectId?: string;
  from?: string;
  to?: string;
  skip?: number;
  take?: number;
};

export function listAuditLogs(filters: AuditLogFilters = {}) {
  const params = new URLSearchParams();
  if (filters.action) params.set("action", filters.action);
  if (filters.entityType) params.set("entityType", filters.entityType);
  if (filters.projectId) params.set("projectId", filters.projectId);
  if (filters.from) params.set("from", filters.from);
  if (filters.to) params.set("to", filters.to);
  if (filters.skip !== undefined) params.set("skip", String(filters.skip));
  if (filters.take !== undefined) params.set("take", String(filters.take));
  const qs = params.toString();
  return apiFetch<AuditLogResponse[]>(`/api/audit-logs${qs ? `?${qs}` : ""}`);
}

export type UserResponse = {
  id: string;
  displayName: string;
  username: string;
  role: string;
  status: string;
  createdAtUtc: string;
};

export function listUsers() {
  return apiFetch<UserResponse[]>("/api/users");
}

export function createUser(input: { displayName: string; username: string; password: string; role: string }) {
  return apiFetch<UserResponse>("/api/users", {
    method: "POST",
    body: JSON.stringify(input),
  });
}

export function updateUserRole(id: string, role: string) {
  return apiFetch<UserResponse>(`/api/users/${id}/role`, {
    method: "PATCH",
    body: JSON.stringify({ role }),
  });
}

export function updateUserStatus(id: string, status: string) {
  return apiFetch<UserResponse>(`/api/users/${id}/status`, {
    method: "PATCH",
    body: JSON.stringify({ status }),
  });
}

export type PolicyRuleResponse = {
  id: string;
  ruleId: string;
  category: string;
  severity: string;
  title: string;
  isEnabled: boolean;
  disabledReason: string | null;
  disabledAtUtc: string | null;
};

export type ActivePolicyResponse = {
  policyPackId: string;
  name: string;
  version: string;
  rules: PolicyRuleResponse[];
};

export function getActivePolicy() {
  return apiFetch<ActivePolicyResponse>("/api/policies/active");
}

export function updatePolicyRule(ruleId: string, input: { isEnabled: boolean; reason?: string }) {
  return apiFetch<PolicyRuleResponse>(`/api/policies/rules/${ruleId}`, {
    method: "PATCH",
    body: JSON.stringify({ isEnabled: input.isEnabled, reason: input.reason ?? null }),
  });
}

// QODR-0074/0075 — çoklu pack (import/export/activate) + öner/onayla/reddet akışı.
export type PolicyPackSummaryResponse = {
  id: string;
  name: string;
  version: string;
  isActive: boolean;
  createdAtUtc: string;
};

export function listPolicyPacks() {
  return apiFetch<PolicyPackSummaryResponse[]>("/api/policies/packs");
}

export function importPolicyPack(yaml: string) {
  return apiFetch<PolicyPackSummaryResponse>("/api/policies/packs", {
    method: "POST",
    headers: { "Content-Type": "application/x-yaml" },
    body: yaml,
  });
}

export function activatePolicyPack(id: string) {
  return apiFetch<PolicyPackSummaryResponse>(`/api/policies/packs/${id}/activate`, { method: "POST" });
}

/// `apiFetch` her zaman JSON gövde bekler; export yanıtı düz YAML metni olduğundan ayrı bir raw-text fetch kullanılır.
export async function exportPolicyPack(id: string): Promise<{ ok: boolean; text: string | null; message?: string }> {
  const token = getToken();
  try {
    const response = await fetch(`${getApiBaseUrl()}/api/policies/packs/${id}/export`, {
      headers: token ? { Authorization: `Bearer ${token}` } : {},
    });
    const text = await response.text();
    return response.ok ? { ok: true, text } : { ok: false, text: null, message: text };
  } catch {
    return { ok: false, text: null, message: "Qodrion API'ye ulaşılamadı." };
  }
}

export type PolicyChangeRequestResponse = {
  id: string;
  type: string;
  targetId: string;
  status: string;
  proposedByUserId: string | null;
  createdAtUtc: string;
  reviewedByUserId: string | null;
  reviewedAtUtc: string | null;
  rejectionReason: string | null;
  // QODR-0086 — RuleToggle için proposedIsEnabled/ruleTitle, PackActivation için targetPackName/targetPackVersion dolu.
  proposedIsEnabled: boolean | null;
  ruleTitle: string | null;
  targetPackName: string | null;
  targetPackVersion: string | null;
  // QODR-0116 — "N-of-M" onay: approvedCount, requiredApprovalCount'a ulaşınca kayıt Approved'a geçer.
  approvedCount: number;
  requiredApprovalCount: number;
};

// QODR-0086 — kural-seviyesi diff (pack activation önerileri + YAML import önizlemesi için).
export type PolicyRuleDiffEntry = {
  ruleId: string;
  changeType: "Added" | "Removed" | "Changed" | "Unchanged";
  title: string;
  currentSeverity: string | null;
  proposedSeverity: string | null;
  currentEnabled: boolean | null;
  proposedEnabled: boolean | null;
};

export function getPolicyPackDiff(id: string) {
  return apiFetch<PolicyRuleDiffEntry[]>(`/api/policies/packs/${id}/diff`);
}

export function previewPolicyPackDiff(yaml: string) {
  return apiFetch<PolicyRuleDiffEntry[]>("/api/policies/packs/preview-diff", {
    method: "POST",
    headers: { "Content-Type": "application/x-yaml" },
    body: yaml,
  });
}

export function listPolicyChangeRequests() {
  return apiFetch<PolicyChangeRequestResponse[]>("/api/policies/change-requests");
}

export function proposeRuleToggle(ruleId: string, isEnabled: boolean, reason?: string, requiredApprovalCount?: number) {
  return apiFetch<PolicyChangeRequestResponse>("/api/policies/change-requests", {
    method: "POST",
    body: JSON.stringify({
      type: "RuleToggle",
      ruleId,
      isEnabled,
      reason: reason ?? null,
      policyPackId: null,
      requiredApprovalCount: requiredApprovalCount ?? null,
    }),
  });
}

export function proposePackActivation(policyPackId: string, requiredApprovalCount?: number) {
  return apiFetch<PolicyChangeRequestResponse>("/api/policies/change-requests", {
    method: "POST",
    body: JSON.stringify({
      type: "PackActivation",
      ruleId: null,
      isEnabled: null,
      reason: null,
      policyPackId,
      requiredApprovalCount: requiredApprovalCount ?? null,
    }),
  });
}

export function approvePolicyChangeRequest(id: string) {
  return apiFetch<PolicyChangeRequestResponse>(`/api/policies/change-requests/${id}/approve`, { method: "POST" });
}

export function rejectPolicyChangeRequest(id: string, reason: string) {
  return apiFetch<PolicyChangeRequestResponse>(`/api/policies/change-requests/${id}/reject`, {
    method: "POST",
    body: JSON.stringify({ reason }),
  });
}

export type WindowsAgentStatusResponse = {
  connected: boolean;
  lastHeartbeatAtUtc: string | null;
};

export function getWindowsAgentStatus() {
  return apiFetch<WindowsAgentStatusResponse>("/api/windows-agent/status");
}
