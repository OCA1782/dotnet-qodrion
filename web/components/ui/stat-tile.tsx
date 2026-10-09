import type { LucideIcon } from "lucide-react";

import { Card } from "@/components/ui/card";
import { cn } from "@/lib/utils";

/**
 * Dashboard tarzı küçük istatistik kartı — Projeler ve Scan Sonucu gibi
 * yüksek trafikli ekranlarda hızlı bir özet görünümü sağlar.
 */
export function StatTile({
  label,
  value,
  icon: Icon,
  tone = "default",
  className,
}: {
  label: string;
  value: React.ReactNode;
  icon: LucideIcon;
  tone?: "default" | "primary" | "success" | "warning" | "destructive";
  className?: string;
}) {
  const toneClasses: Record<string, string> = {
    default: "bg-gradient-to-br from-muted to-muted/60 text-muted-foreground",
    primary: "bg-gradient-to-br from-primary/20 to-primary/5 text-primary",
    success: "bg-gradient-to-br from-success/25 to-success/5 text-success",
    warning: "bg-gradient-to-br from-amber-500/25 to-amber-500/5 text-amber-600 dark:text-amber-400",
    destructive: "bg-gradient-to-br from-destructive/20 to-destructive/5 text-destructive",
  };

  return (
    <Card
      className={cn(
        "flex-row items-center gap-4 px-5 py-4 transition-all duration-200 hover:-translate-y-0.5 hover:shadow-md",
        className,
      )}
    >
      <div className={cn("flex size-11 shrink-0 items-center justify-center rounded-xl shadow-sm", toneClasses[tone])}>
        <Icon className="size-5" />
      </div>
      <div className="min-w-0">
        <p className="text-2xl font-semibold tracking-tight">{value}</p>
        <p className="truncate text-xs text-muted-foreground">{label}</p>
      </div>
    </Card>
  );
}
