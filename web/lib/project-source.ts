/**
 * Bir projenin yerel klasör yolunu YALNIZCA bu tarayıcıda hatırlar (localStorage).
 *
 * Neden sunucuda değil: Qodrion bilinçli olarak yerel yolu veritabanına açık metin yazmaz, yalnızca hash'ini
 * saklar (QODR-0151). Bu yüzden "Yeni Scan" formunu projenin yoluyla önceden doldurmak için son kullanılan
 * yol tarayıcıda tutulur; sunucu tarafındaki gizlilik kararı değişmez. Git URL'si tutulmaz (içinde gizli
 * bilgi olabilir).
 */
const KEY_PREFIX = "qodrion_project_path:";

export function getRememberedProjectPath(projectId: string): string {
  if (typeof window === "undefined") return "";
  try {
    return window.localStorage.getItem(KEY_PREFIX + projectId) ?? "";
  } catch {
    return "";
  }
}

export function rememberProjectPath(projectId: string, path: string): void {
  const trimmed = path.trim();
  if (typeof window === "undefined" || trimmed === "") return;
  try {
    window.localStorage.setItem(KEY_PREFIX + projectId, trimmed);
  } catch {
    // depolama dolu/engelli: hatırlama isteğe bağlıdır
  }
}

/** Proje silinince hatırlanan yolu da unutur. */
export function forgetProjectPath(projectId: string): void {
  if (typeof window === "undefined") return;
  try {
    window.localStorage.removeItem(KEY_PREFIX + projectId);
  } catch {
    // erişilemiyorsa yapılacak bir şey yok
  }
}
