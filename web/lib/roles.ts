const CAN_MANAGE_PROJECTS_ROLES = new Set(["Admin", "Reviewer"]);
const CAN_REVIEW_FINDINGS_ROLES = new Set(["Admin", "Reviewer", "Approver"]);
const ADMIN_OR_APPROVER_ROLES = new Set(["Admin", "Approver"]);
const CAN_ACCESS_SETTINGS_ROLES = new Set(["Admin", "Reviewer", "Approver"]);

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
 * v6.1 §4: remediation onay/red, accepted risk, suppression ve break-glass
 * yalnızca Approver rolünün yetkisidir (Admin değil). Backend'de
 * `Policies.ApproverOnly` ile birebir eşleşir; güvenlik sınırı DEĞİL, yalnızca
 * UI görünürlük kuralıdır.
 */
export function isApprover(role: string | undefined): boolean {
  return role === "Approver";
}

/**
 * Backend'in `Policies.AdminOrApprover`'ıyla birebir eşleşen kural.
 * Kullanım yerleri: Audit Log ve Prompt Runs ekranı görünürlüğü.
 */
export function isAdminOrApprover(role: string | undefined): boolean {
  return role !== undefined && ADMIN_OR_APPROVER_ROLES.has(role);
}

/**
 * QODR-0076 — Reviewer/Approver artık Settings'e (yalnızca Policy sekmesini
 * görmek üzere) erişebilir; Users/Retention/Windows Agent hâlâ Admin-only
 * kalır (bkz. `app/(app)/settings/page.tsx`).
 */
export function canAccessSettings(role: string | undefined): boolean {
  return role !== undefined && CAN_ACCESS_SETTINGS_ROLES.has(role);
}

/**
 * QODR-0106 — `GET /api/users` zaten `Policies.AdminOnly`; finding
 * assignment de tutarlı olarak Admin-only (atanabilecek kullanıcı
 * listesini yalnızca Admin çekebildiği için).
 */
export function isAdmin(role: string | undefined): boolean {
  return role === "Admin";
}
