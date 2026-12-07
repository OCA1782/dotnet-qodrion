import { Badge } from "@/components/ui/badge";
import { SEVERITY_BADGE_CLASS } from "@/lib/severity-style";

export function SeverityBadge({ severity }: { severity: string }) {
  return <Badge className={SEVERITY_BADGE_CLASS[severity]}>{severity}</Badge>;
}

/** Proje kritikliği (Low/Normal/High/Critical) — önem rozetiyle aynı renk dili. */
export function CriticalityBadge({ criticality }: { criticality: string }) {
  return <Badge className={SEVERITY_BADGE_CLASS[criticality]}>{criticality}</Badge>;
}

const LIFECYCLE_BADGE_CLASSNAME: Record<string, string> = {
  Open: "",
  InReview: "",
  AcceptedRisk:
    "bg-amber-100 text-amber-800 border-amber-200 dark:bg-amber-950 dark:text-amber-300 dark:border-amber-900",
  Suppressed: "",
  Fixed:
    "bg-green-100 text-green-800 border-green-200 dark:bg-green-950 dark:text-green-300 dark:border-green-900",
  Reopened: "",
  FalsePositive: "",
};

const LIFECYCLE_BADGE_VARIANT: Record<string, "default" | "secondary" | "destructive" | "outline"> = {
  Open: "outline",
  InReview: "secondary",
  AcceptedRisk: "outline",
  Suppressed: "secondary",
  Fixed: "outline",
  Reopened: "destructive",
  FalsePositive: "outline",
};

export function LifecycleStatusBadge({ status }: { status: string }) {
  return (
    <Badge
      variant={LIFECYCLE_BADGE_VARIANT[status] ?? "outline"}
      className={LIFECYCLE_BADGE_CLASSNAME[status] ?? ""}
    >
      {status}
    </Badge>
  );
}
