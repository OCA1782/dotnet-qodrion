import type { LucideIcon } from "lucide-react";

import { Card } from "@/components/ui/card";
import { cn } from "@/lib/utils";

type Tone = "default" | "primary" | "success" | "warning" | "destructive" | "info";

const SOFT_TONE_CLASSES: Record<Tone, string> = {
  default: "bg-gradient-to-br from-muted to-muted/60 text-muted-foreground",
  primary: "bg-gradient-to-br from-primary/20 to-primary/5 text-primary",
  success: "bg-gradient-to-br from-success/25 to-success/5 text-success",
  warning: "bg-gradient-to-br from-amber-500/25 to-amber-500/5 text-amber-600 dark:text-amber-400",
  destructive: "bg-gradient-to-br from-destructive/20 to-destructive/5 text-destructive",
  info: "bg-gradient-to-br from-sky-500/25 to-sky-500/5 text-sky-600 dark:text-sky-400",
};

const VIVID_TONE_CLASSES: Record<Tone, string> = {
  default: "bg-gradient-to-br from-slate-500 to-slate-600",
  primary: "bg-gradient-to-br from-primary to-indigo-700",
  success: "bg-gradient-to-br from-success to-emerald-700",
  warning: "bg-gradient-to-br from-amber-500 to-orange-600",
  destructive: "bg-gradient-to-br from-destructive to-rose-700",
  info: "bg-gradient-to-br from-sky-500 to-blue-700",
};

/**
 * Dashboard tarzı küçük istatistik kartı — Projeler ve Scan Sonucu gibi
 * yüksek trafikli ekranlarda hızlı bir özet görünümü sağlar.
 *
 * `variant="vivid"`: doygun, tek renkli bir blok (beyaz metin + dekoratif
 * bulanık daire) — öne çıkarılması gereken, "canlı" bir vurgu için.
 * `variant="soft"` (varsayılan): beyaz kart + yumuşak gradyanlı ikon rozeti.
 */
export function StatTile({
  label,
  value,
  icon: Icon,
  tone = "default",
  variant = "soft",
  className,
  hint,
}: {
  label: string;
  value: React.ReactNode;
  icon: LucideIcon;
  tone?: Tone;
  variant?: "soft" | "vivid";
  className?: string;
  /** Etiketin altında küçük açıklama (ör. "sıradaki adım: ilk taramayı başlatın"). */
  hint?: string;
}) {
  if (variant === "vivid") {
    return (
      <div
        className={cn(
          "relative overflow-hidden rounded-xl px-5 py-4 text-white shadow-md transition-all duration-200 hover:-translate-y-0.5 hover:shadow-lg",
          VIVID_TONE_CLASSES[tone],
          className,
        )}
      >
        <div
          aria-hidden
          className="pointer-events-none absolute -top-6 -right-6 size-24 rounded-full bg-white/15 blur-sm"
        />
        <div
          aria-hidden
          className="pointer-events-none absolute -bottom-8 -right-2 size-20 rounded-full bg-white/10"
        />
        <div className="relative flex items-center justify-between">
          <Icon className="size-5 text-white/80" />
        </div>
        <p className="relative mt-3 text-3xl font-bold tracking-tight">{value}</p>
        <p className="relative text-xs font-medium text-white/80">{label}</p>
        {hint && <p className="relative mt-1 text-[11px] leading-tight text-white/90">{hint}</p>}
      </div>
    );
  }

  return (
    <Card className={cn("flex-row items-center gap-4 px-5 py-4 transition-all duration-200 hover:-translate-y-0.5 hover:shadow-md", className)}>
      <div className={cn("flex size-11 shrink-0 items-center justify-center rounded-xl shadow-sm", SOFT_TONE_CLASSES[tone])}>
        <Icon className="size-5" />
      </div>
      <div className="min-w-0">
        <p className="text-2xl font-semibold tracking-tight">{value}</p>
        <p className="truncate text-xs text-muted-foreground">{label}</p>
        {hint && <p className="text-[11px] leading-tight text-muted-foreground">{hint}</p>}
      </div>
    </Card>
  );
}
