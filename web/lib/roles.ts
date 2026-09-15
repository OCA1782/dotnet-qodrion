const CAN_MANAGE_PROJECTS_ROLES = new Set(["Admin", "Reviewer"]);

/**
 * Backend'in `Policies.AdminOrReviewer`'ıyla eşleşen UI görünürlük kuralı
 * (proje oluşturma, scan başlatma). Bir güvenlik sınırı DEĞİLDİR — gerçek
 * yetkilendirme her zaman backend'de uygulanır (bkz. QODR-0060 kararı).
 */
export function canManageProjects(role: string | undefined): boolean {
  return role !== undefined && CAN_MANAGE_PROJECTS_ROLES.has(role);
}
