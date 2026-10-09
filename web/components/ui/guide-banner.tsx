import { Lightbulb } from "lucide-react";
import type { LucideIcon } from "lucide-react";

import { cn } from "@/lib/utils";

export interface GuideBannerItem {
  term: string;
  description: string;
  icon?: LucideIcon;
}

const TINTS = [
  {
    border: "border-primary/25",
    bg: "bg-primary/[0.05]",
    iconBg: "bg-primary/15",
    iconText: "text-primary",
    titleText: "text-primary",
  },
  {
    border: "border-success/25",
    bg: "bg-success/[0.05]",
    iconBg: "bg-success/15",
    iconText: "text-success",
    titleText: "text-success",
  },
  {
    border: "border-amber-500/25",
    bg: "bg-amber-500/[0.05]",
    iconBg: "bg-amber-500/15",
    iconText: "text-amber-600 dark:text-amber-400",
    titleText: "text-amber-700 dark:text-amber-400",
  },
  {
    border: "border-sky-500/25",
    bg: "bg-sky-500/[0.05]",
    iconBg: "bg-sky-500/15",
    iconText: "text-sky-600 dark:text-sky-400",
    titleText: "text-sky-700 dark:text-sky-400",
  },
];

/**
 * Her ekranın başında gösterilen, sabit (her zaman görünür) kılavuz metni —
 * ekranın ne işe yaradığını ve nasıl kullanılacağını kısaca anlatır.
 *
 * Birden fazla kalemi tek bir kutuda alt alta sıralamak yerine `items`
 * verildiğinde her kalem kendi renkli/çerçeveli kartında ayrı ayrı
 * gösterilir (bkz. referans tasarımdaki "Hareketler / Takip / Ziyaretçiler"
 * çapraz-bağlantı kart deseni) — tek bir düz metin bloğu yerine tane tane,
 * canlı bir ızgara.
 */
export function GuideBanner({
  children,
  items,
  className,
}: {
  children?: React.ReactNode;
  items?: GuideBannerItem[];
  className?: string;
}) {
  if (items && items.length > 0) {
    return (
      <div className={cn("mb-8 grid gap-3", items.length > 1 ? "sm:grid-cols-2 lg:grid-cols-3" : "", className)}>
        {children && (
          <div className="sm:col-span-full">
            <p className="text-sm leading-relaxed text-muted-foreground [&_strong]:font-semibold [&_strong]:text-foreground">
              {children}
            </p>
          </div>
        )}
        {items.map((item, index) => {
          const tint = TINTS[index % TINTS.length];
          const Icon = item.icon ?? Lightbulb;
          return (
            <div
              key={item.term}
              className={cn("rounded-xl border p-4 shadow-sm transition-shadow hover:shadow-md", tint.border, tint.bg)}
            >
              <div className="mb-1.5 flex items-center gap-2">
                <div className={cn("flex size-7 shrink-0 items-center justify-center rounded-lg", tint.iconBg, tint.iconText)}>
                  <Icon className="size-3.5" />
                </div>
                <span className={cn("text-sm font-semibold", tint.titleText)}>{item.term}</span>
              </div>
              <p className="text-sm leading-relaxed text-muted-foreground">{item.description}</p>
            </div>
          );
        })}
      </div>
    );
  }

  return (
    <div
      className={cn(
        "relative mb-8 overflow-hidden rounded-xl border border-primary/15 bg-gradient-to-br from-primary/[0.06] via-card to-card px-5 py-4 shadow-sm",
        className,
      )}
    >
      <div
        aria-hidden
        className="pointer-events-none absolute -top-10 -right-10 size-32 rounded-full bg-primary/10 blur-2xl"
      />
      <div className="relative flex gap-3.5">
        <div className="flex size-9 shrink-0 items-center justify-center rounded-lg bg-primary/15 text-primary">
          <Lightbulb className="size-4.5" />
        </div>
        <div className="flex-1 space-y-2 pt-1 text-sm leading-relaxed text-muted-foreground [&_strong]:font-semibold [&_strong]:text-foreground">
          {children}
        </div>
      </div>
    </div>
  );
}
