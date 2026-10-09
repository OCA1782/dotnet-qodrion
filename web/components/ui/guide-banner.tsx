import { Info } from "lucide-react";

import { cn } from "@/lib/utils";

/**
 * Her ekranın başında gösterilen, sabit (her zaman görünür) kılavuz metni —
 * ekranın ne işe yaradığını ve nasıl kullanılacağını kısaca anlatır.
 */
export function GuideBanner({
  children,
  className,
}: {
  children: React.ReactNode;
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
      <div className="space-y-1 [&_strong]:text-foreground">{children}</div>
    </div>
  );
}
