const CAN_MANAGE_PROJECTS_ROLES = new Set(["Admin", "Reviewer"]);
const CAN_REVIEW_FINDINGS_ROLES = new Set(["Admin", "Reviewer", "Approver"]);
const CAN_APPROVE_FINDINGS_ROLES = new Set(["Admin", "Approver"]);

/**
 * Backend'in `Policies.AdminOrReviewer`'ıyla eşleşen UI görünürlük kuralı
 * (proje oluşturma, scan başlatma). Bir güvenlik sınırı DEĞİLDİR — gerçek
 * yetkilendirme her zaman backend'de uygulanır (bkz. QODR-0060 kararı).
 */
export function canManageProjects(role: string | undefined): boolean {
  return role !== undefined && CAN_MANAGE_PROJECTS_ROLES.has(role);
}

/**
 * `Open → InReview` ve `→ FalsePositive` geçişleri için — backend'de
 * `Policies.AdminOrReviewerOrApprover` (bkz. `FindingEndpoints`).
 */
export function canReviewFindings(role: string | undefined): boolean {
  return role !== undefined && CAN_REVIEW_FINDINGS_ROLES.has(role);
}

/**
 * `InReview → AcceptedRisk`/`Suppressed` geçişleri için — backend'de
 * yalnızca Admin/Approver (`isApprover` kontrolü, Reviewer YETERLİ
 * DEĞİL — bkz. `FindingEndpoints.MapFindingEndpoints`).
 */
export function canApproveFindings(role: string | undefined): boolean {
  return role !== undefined && CAN_APPROVE_FINDINGS_ROLES.has(role);
}
