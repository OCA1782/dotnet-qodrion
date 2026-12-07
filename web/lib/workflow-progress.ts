import { useSyncExternalStore } from "react";

/**
 * İş akışı adımlarının "yapıldı" bilgisi. Sunucuda karşılığı olmayan adımlar (sonucu okudum / bulguları inceledim
 * onayı, düzeltme planı ve rapor üretimi) bu tarayıcıda, tarama başına localStorage'da tutulur; taramanın var olması
 * ve raporun üretilmesi ise sunucudan okunur. Böylece bir adımı atlayıp ilerlemek onu "yapıldı" göstermez,
 * yapılmış bir adım da istendiği kadar tekrarlanabilir.
 */
const KEY_PREFIX = "qodrion_workflow_v2:";
const CHANGE_EVENT = "qodrion-workflow-change";

function readRaw(scanId: string): string {
  try {
    return window.localStorage.getItem(KEY_PREFIX + scanId) ?? "";
  } catch {
    return "";
  }
}

function parse(raw: string): Set<number> {
  try {
    const parsed: unknown = JSON.parse(raw || "[]");
    return new Set(Array.isArray(parsed) ? parsed.filter((n): n is number => typeof n === "number") : []);
  } catch {
    return new Set();
  }
}

/** Bu taramada `step` adımını yapıldı (done=true) ya da yapılmadı olarak kaydeder; tekrarı zararsızdır. */
export function setStepDone(scanId: string, step: number, done = true): void {
  if (typeof window === "undefined" || !scanId) return;
  const raw = readRaw(scanId);
  const steps = parse(raw);
  if (steps.has(step) === done) return;
  if (done) steps.add(step);
  else steps.delete(step);
  try {
    window.localStorage.setItem(KEY_PREFIX + scanId, JSON.stringify([...steps].sort()));
  } catch {
    return; // depolama dolu/engelli: ilerleme göstergesi isteğe bağlıdır
  }
  window.dispatchEvent(new Event(CHANGE_EVENT));
}

/** `REJECTED_FLAG + adım`: o adımın reddedildiği (ör. düzeltme planı reddedildi) bilgisi aynı kümede saklanır. */
export const REJECTED_FLAG = 100;

/** Düzeltme planının durumunu (Adım 5) bu taramanın ilerlemesine yansıtır. */
export function recordRemediationPlanStatus(scanId: string, status: string): void {
  if (status === "Rejected") {
    setStepDone(scanId, 5, false);
    setStepDone(scanId, REJECTED_FLAG + 5, true);
  } else if (status === "Approved") {
    setStepDone(scanId, REJECTED_FLAG + 5, false);
    setStepDone(scanId, 5, true);
  } else {
    setStepDone(scanId, REJECTED_FLAG + 5, false);
  }
}

/** Bu taramada `step` adımının yapıldığını kaydeder. */
export function markStepDone(scanId: string, step: number): void {
  setStepDone(scanId, step, true);
}

function subscribe(callback: () => void) {
  window.addEventListener(CHANGE_EVENT, callback);
  window.addEventListener("storage", callback);
  return () => {
    window.removeEventListener(CHANGE_EVENT, callback);
    window.removeEventListener("storage", callback);
  };
}

/** Bu tarayıcıda yapıldı olarak işaretlenmiş adımlar (SSR'da boş). */
export function useDoneSteps(scanId?: string): Set<number> {
  const raw = useSyncExternalStore(
    subscribe,
    () => (scanId ? readRaw(scanId) : ""),
    () => "",
  );
  return parse(raw);
}

/** İstemcide hidrasyon tamamlandı mı (localStorage'a bağlı arayüzde ilk karede yanlış durum göstermemek için). */
export function useHydrated(): boolean {
  return useSyncExternalStore(
    () => () => {},
    () => true,
    () => false,
  );
}
