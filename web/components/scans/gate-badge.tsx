import { Badge } from "@/components/ui/badge";
import { cn } from "@/lib/utils";

const GATE_BADGE_CLASSNAME: Record<string, string> = {
  Pass: "border-success/30 bg-success/15 text-success shadow-sm shadow-success/10",
  Warn: "border-amber-500/30 bg-amber-500/15 text-amber-700 shadow-sm shadow-amber-500/10 dark:text-amber-400",
  Block: "shadow-sm shadow-destructive/20",
};

export function GateBadge({ gateResult, overallScore }: { gateResult: string; overallScore: number }) {
  return (
    <Badge
      variant={gateResult === "Block" ? "destructive" : "outline"}
      className={cn("px-2.5 py-1 text-xs font-semibold", GATE_BADGE_CLASSNAME[gateResult])}
    >
      {gateResult} ({overallScore})
    </Badge>
  );
}
