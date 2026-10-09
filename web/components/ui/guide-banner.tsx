import { Info } from "lucide-react";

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
 * tane tane okunabilir şekilde render edilir.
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
        "mb-6 flex gap-3 rounded-lg border bg-muted/40 px-4 py-3 text-sm text-muted-foreground",
        className,
      )}
    >
      <Info className="mt-0.5 size-4 shrink-0" />
      <div className="flex-1 space-y-2 [&_strong]:font-semibold [&_strong]:text-foreground">
        {children}
        {items && items.length > 0 && (
          <dl className="flex flex-col gap-1.5">
            {items.map((item) => (
              <div key={item.term} className="flex flex-col gap-0.5 sm:flex-row sm:gap-1.5">
                <dt className="shrink-0 font-semibold text-foreground">{item.term}</dt>
                <dd>{item.description}</dd>
              </div>
            ))}
          </dl>
        )}
      </div>
    </div>
  );
}
