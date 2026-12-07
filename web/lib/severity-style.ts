/**
 * Önem (severity) ve kritiklik (criticality) renkleri — TEK kaynak.
 * Birbirine yakın tonlar kullanılmaz: Critical bordo, High kırmızı, Medium sarı/amber, Low mavi, Info/Normal gri.
 */
/** Dolu rozet (SeverityBadge/CriticalityBadge). */
export const SEVERITY_BADGE_CLASS: Record<string, string> = {
  Critical: "border-transparent bg-[#6b0f2a] text-white",
  High: "border-transparent bg-red-600 text-white",
  Medium: "border-transparent bg-amber-400 text-amber-950",
  Low: "border-sky-300 bg-sky-100 text-sky-800 dark:border-sky-800 dark:bg-sky-950 dark:text-sky-300",
  Normal: "border-slate-300 bg-slate-100 text-slate-700 dark:border-slate-700 dark:bg-slate-800 dark:text-slate-300",
  Info: "border-border bg-muted text-muted-foreground",
};

/** Açık tonlu çip (özet sayaçları). */
export const SEVERITY_CHIP_CLASS: Record<string, string> = {
  Critical: "border-[#6b0f2a]/50 bg-[#6b0f2a]/10 text-[#6b0f2a] dark:border-rose-400/50 dark:bg-rose-400/10 dark:text-rose-300",
  High: "border-red-500/40 bg-red-500/10 text-red-700 dark:text-red-400",
  Medium: "border-amber-500/40 bg-amber-500/10 text-amber-700 dark:text-amber-400",
  Low: "border-sky-500/40 bg-sky-500/10 text-sky-700 dark:text-sky-400",
  Info: "border-border bg-muted text-muted-foreground",
};

const EMPTY_CELL = "bg-muted/30 text-muted-foreground";

/** Isı haritası hücresi: sayı arttıkça aynı rengin koyulaşan tonu. */
export const SEVERITY_CELL_CLASS: Record<string, (count: number) => string> = {
  Critical: (c) => (c === 0 ? EMPTY_CELL : c <= 2 ? "bg-[#6b0f2a]/20 text-[#6b0f2a] dark:text-rose-300" : "bg-[#6b0f2a] text-white"),
  High: (c) => (c === 0 ? EMPTY_CELL : c <= 2 ? "bg-red-100 text-red-800 dark:bg-red-950 dark:text-red-300" : "bg-red-600 text-white"),
  Medium: (c) => (c === 0 ? EMPTY_CELL : c <= 2 ? "bg-amber-100 text-amber-900 dark:bg-amber-950 dark:text-amber-300" : "bg-amber-400 text-amber-950"),
  Low: (c) => (c === 0 ? EMPTY_CELL : "bg-sky-100 text-sky-800 dark:bg-sky-950 dark:text-sky-300"),
};
