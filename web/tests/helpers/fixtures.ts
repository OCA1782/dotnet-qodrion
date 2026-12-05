import type {
  ActivePolicyResponse,
  AuditLogResponse,
  FindingResponse,
  GateThresholdResponse,
  GitCredentialResponse,
  MeResponse,
  PatchRunResponse,
  PolicyChangeRequestResponse,
  PolicyPackSummaryResponse,
  ProjectResponse,
  PromptRunResponse,
  RemediationPlanResponse,
  ReportResponse,
  RiskScoreResponse,
  ScanRunResponse,
  UserResponse,
} from "@/lib/api";

export const IDS = {
  tenant: "11111111-1111-1111-1111-111111111111",
  user: "22222222-2222-2222-2222-222222222222",
  project: "33333333-3333-3333-3333-333333333333",
  scan: "44444444-4444-4444-4444-444444444444",
  finding: "55555555-5555-5555-5555-555555555555",
  report: "66666666-6666-6666-6666-666666666666",
  plan: "77777777-7777-7777-7777-777777777777",
  patchRun: "88888888-8888-8888-8888-888888888888",
  pack: "99999999-9999-9999-9999-999999999999",
  promptRun: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
  changeRequest: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
  credential: "cccccccc-cccc-cccc-cccc-cccccccccccc",
};

const NOW = "2026-12-01T10:00:00Z";

export const me = (role = "Admin"): MeResponse => ({
  id: IDS.user,
  tenantId: IDS.tenant,
  displayName: `${role} User`,
  username: role.toLowerCase(),
  role,
  status: "Active",
});

export const project = (over: Partial<ProjectResponse> = {}): ProjectResponse => ({
  id: IDS.project,
  name: "Sample Project",
  domain: "Other",
  criticality: "High",
  techStackJson: JSON.stringify({ frameworks: ["net10.0"], hasDockerfile: true }),
  createdAtUtc: NOW,
  gitProvider: null,
  isGitSourced: false,
  status: "Active",
  ignoreRules: ["bin/", "obj/"],
  ...over,
});

export const scan = (over: Partial<ScanRunResponse> = {}): ScanRunResponse => ({
  id: IDS.scan,
  projectId: IDS.project,
  status: "Completed",
  profile: "Full",
  scanMode: "Full",
  buildTestEnabled: false,
  startedAtUtc: NOW,
  finishedAtUtc: NOW,
  scoreSummaryJson: null,
  createdAtUtc: NOW,
  commitSha: null,
  branch: null,
  buildTest: null,
  ...over,
});

export const finding = (over: Partial<FindingResponse> = {}): FindingResponse => ({
  id: IDS.finding,
  scanRunId: IDS.scan,
  ruleId: "QD-DOTNET-SEC-001",
  title: "Hardcoded secret detected",
  category: "Security",
  severity: "Critical",
  confidence: "High",
  filePath: "src/Settings.cs",
  lineStart: 12,
  lineEnd: 12,
  evidenceType: "redacted",
  evidenceHash: "abc",
  analyzerName: "GitleaksSecretScanner",
  analyzerVersion: "1.0.0",
  remediationHint: "Move the secret to an environment variable.",
  lifecycleStatus: "Open",
  createdAtUtc: NOW,
  assignedToUserId: null,
  ...over,
});

export const riskScore = (over: Partial<RiskScoreResponse> = {}): RiskScoreResponse => ({
  scanRunId: IDS.scan,
  overallScore: 75,
  gateResult: "Block",
  severityFactor: 100,
  businessCriticalityFactor: 75,
  blastRadiusFactor: 40,
  testCoverageRiskFactor: 100,
  confidenceFactor: 90,
  legacyObsolescenceIndex: 35,
  legacyObsolescenceCategory: "Medium",
  createdAtUtc: NOW,
  isGateOverridden: false,
  gateOverrideExpiresAtUtc: null,
  gateOverrideReason: null,
  scopeType: "Scan",
  thresholdsJson: null,
  gates: null,
  categoryScores: null,
  blastRadiusSource: "FileProxy",
  testCoverageRiskSource: "RuleProxy",
  ...over,
});

export const report = (over: Partial<ReportResponse> = {}): ReportResponse => ({
  id: IDS.report,
  scanRunId: IDS.scan,
  format: "Pdf",
  status: "Completed",
  failureReason: null,
  generatedAtUtc: NOW,
  templateVersion: "1",
  createdAtUtc: NOW,
  ...over,
});

export const plan = (over: Partial<RemediationPlanResponse> = {}): RemediationPlanResponse => ({
  id: IDS.plan,
  findingIds: [IDS.finding],
  strategy: "AutoTemplate",
  status: "PendingApproval",
  rejectionReason: null,
  approvedByUserId: null,
  approvedAtUtc: null,
  createdAtUtc: NOW,
  approvedCount: 0,
  requiredApprovalCount: 1,
  ...over,
});

export const patchRun = (over: Partial<PatchRunResponse> = {}): PatchRunResponse => ({
  id: IDS.patchRun,
  remediationPlanId: IDS.plan,
  status: "DryRunSucceeded",
  diffText: "--- a/Dockerfile\n+++ b/Dockerfile\n@@ -1,2 +1,3 @@\n FROM x\n+USER app\n COPY . .\n",
  validationDiagnostics: null,
  createdAtUtc: NOW,
  completedAtUtc: NOW,
  buildOutcome: null,
  branchSuggestion: null,
  ...over,
});

export const auditLog = (over: Partial<AuditLogResponse> = {}): AuditLogResponse => ({
  id: "dddddddd-dddd-dddd-dddd-dddddddddddd",
  actorId: IDS.user,
  action: "RemediationApproved",
  entityType: "RemediationPlan",
  entityId: IDS.plan,
  metadataJson: JSON.stringify({ reason: "ok" }),
  timestampUtc: NOW,
  ...over,
});

export const user = (over: Partial<UserResponse> = {}): UserResponse => ({
  id: IDS.user,
  displayName: "Admin User",
  username: "admin",
  role: "Admin",
  status: "Active",
  createdAtUtc: NOW,
  ...over,
});

export const activePolicy = (): ActivePolicyResponse => ({
  policyPackId: IDS.pack,
  name: "Qodrion Default",
  version: "1.0",
  rules: [
    { id: "r1", ruleId: "QD-DOTNET-SEC-001", category: "Security", severity: "Critical", title: "Hardcoded secret", isEnabled: true, disabledReason: null, disabledAtUtc: null },
    { id: "r2", ruleId: "QD-DOTNET-ARCH-001", category: "Architecture", severity: "Medium", title: "Controller business logic", isEnabled: false, disabledReason: "Too noisy", disabledAtUtc: NOW },
  ],
});

export const policyPack = (over: Partial<PolicyPackSummaryResponse> = {}): PolicyPackSummaryResponse => ({
  id: IDS.pack,
  name: "Qodrion Default",
  version: "1.0",
  isActive: true,
  createdAtUtc: NOW,
  ...over,
});

export const changeRequest = (over: Partial<PolicyChangeRequestResponse> = {}): PolicyChangeRequestResponse => ({
  id: IDS.changeRequest,
  type: "RuleToggle",
  targetId: "QD-DOTNET-SEC-001",
  status: "Pending",
  proposedByUserId: IDS.user,
  createdAtUtc: NOW,
  reviewedByUserId: null,
  reviewedAtUtc: null,
  rejectionReason: null,
  proposedIsEnabled: false,
  ruleTitle: "Hardcoded secret",
  targetPackName: null,
  targetPackVersion: null,
  approvedCount: 0,
  requiredApprovalCount: 1,
  ...over,
});

export const promptRun = (over: Partial<PromptRunResponse> = {}): PromptRunResponse => ({
  id: IDS.promptRun,
  templateId: "finding-explanation",
  templateVersion: "2",
  model: "stub",
  tokenCount: 120,
  contextHash: "ctxhash",
  responseHash: "reshash",
  redactionApplied: true,
  status: "Ok",
  createdAtUtc: NOW,
  reviewedByUserId: null,
  reviewedAtUtc: null,
  reviewNote: null,
  ...over,
});

export const gateThresholds = (): GateThresholdResponse => ({
  warnThreshold: 40,
  blockThreshold: 70,
  updatedAtUtc: NOW,
  updatedByUserId: IDS.user,
});

export const gitCredential = (over: Partial<GitCredentialResponse> = {}): GitCredentialResponse => ({
  id: IDS.credential,
  name: "GitHub PAT",
  provider: "GitHub",
  host: "github.com",
  username: "octocat",
  createdAtUtc: NOW,
  updatedAtUtc: NOW,
  ...over,
});
