import { Badge } from "@/components/ui/badge";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { cn } from "@/lib/utils";
import type { PolicyRuleDiffEntry } from "@/lib/api";

const CHANGE_TYPE_LABELS: Record<PolicyRuleDiffEntry["changeType"], string> = {
  Added: "Eklendi",
  Removed: "Kaldırıldı",
  Changed: "Değişti",
  Unchanged: "Değişmedi",
};

const ROW_CLASSNAME: Record<PolicyRuleDiffEntry["changeType"], string> = {
  Added: "bg-emerald-50 dark:bg-emerald-950/40",
  Removed: "bg-red-50 dark:bg-red-950/40",
  Changed: "bg-amber-50 dark:bg-amber-950/40",
  Unchanged: "",
};

/**
 * QODR-0086 — hem `GET /api/policies/packs/{id}/diff` (var olan bir
 * pack'in aktif pack'e karşı diff'i) hem `POST /api/policies/packs/
 * preview-diff` (henüz persist edilmemiş bir YAML önizlemesi) tarafından
 * üretilen aynı şekle sahip diff listesini gösteren paylaşılan tablo.
 */
export function PolicyRuleDiffTable({ entries }: { entries: PolicyRuleDiffEntry[] }) {
  if (entries.length === 0) {
    return <p className="text-xs text-muted-foreground">Karşılaştırılacak kural yok.</p>;
  }

  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead>Rule ID</TableHead>
          <TableHead>Başlık</TableHead>
          <TableHead>Durum</TableHead>
          <TableHead>Mevcut Severity</TableHead>
          <TableHead>Önerilen Severity</TableHead>
          <TableHead>Mevcut Enabled</TableHead>
          <TableHead>Önerilen Enabled</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {entries.map((entry) => (
          <TableRow key={entry.ruleId} className={cn(ROW_CLASSNAME[entry.changeType])}>
            <TableCell className="font-mono text-xs">{entry.ruleId}</TableCell>
            <TableCell className="max-w-64 truncate">{entry.title}</TableCell>
            <TableCell>
              <Badge variant={entry.changeType === "Unchanged" ? "outline" : "secondary"}>
                {CHANGE_TYPE_LABELS[entry.changeType]}
              </Badge>
            </TableCell>
            <TableCell>{entry.currentSeverity ?? "—"}</TableCell>
            <TableCell>{entry.proposedSeverity ?? "—"}</TableCell>
            <TableCell>{entry.currentEnabled === null ? "—" : entry.currentEnabled ? "Evet" : "Hayır"}</TableCell>
            <TableCell>{entry.proposedEnabled === null ? "—" : entry.proposedEnabled ? "Evet" : "Hayır"}</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
