import { Lightbulb } from "lucide-react";

import { cn } from "@/lib/utils";

export interface GuideBannerItem {
  term: string;
  description: string;
}

/**
 * Her ekranın başında gösterilen, sabit (her zaman görünür) kılavuz metni —
 * ekranın ne işe yaradığını ve nasıl kullanılacağını kısaca anlatır.
 *
 * Birden fazla kalemi (ör. "şu sekme şunu yapar") tek bir paragrafta "·"
 * ile yan yana dizmek yerine `items` kullanın — her kalem kendi satırında,
 * ayrı bir madde işaretiyle, tane tane okunabilir şekilde render edilir.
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
        <div className="flex-1 space-y-3 pt-1 text-sm leading-relaxed text-muted-foreground [&_strong]:font-semibold [&_strong]:text-foreground">
          {children}
          {items && items.length > 0 && (
            <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-2">
              {items.map((item) => (
                <div key={item.term} className="flex items-start gap-2">
                  <span className="mt-[7px] size-1.5 shrink-0 rounded-full bg-primary" />
                  <p>
                    <dt className="inline font-semibold text-foreground">{item.term}</dt>
                    <dd className="inline"> — {item.description}</dd>
                  </p>
                </div>
              ))}
            </dl>
          )}
        </div>
      </div>
    </div>
  );
}
