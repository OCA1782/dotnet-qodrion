import { Archive, Database, FileText, GitCommitHorizontal, Sparkles } from "lucide-react";
import type { LucideIcon } from "lucide-react";

import { Card, CardContent } from "@/components/ui/card";
import { GateThresholdSection } from "@/components/settings/gate-threshold-section";
import { GuideBanner } from "@/components/ui/guide-banner";
import { SortableTableHead } from "@/components/ui/sortable-table-head";
import { Table, TableBody, TableCell, TableHeader, TableRow } from "@/components/ui/table";
import { TablePagination } from "@/components/ui/table-pagination";
import { useTableControls } from "@/lib/use-table-controls";

interface RetentionPolicy {
  dataType: string;
  icon: LucideIcon;
  days: number;
  job: string;
  description: string;
}

const RETENTION_POLICIES: RetentionPolicy[] = [
  {
    dataType: "Rapor (Markdown/DOCX/PDF)",
    icon: FileText,
    days: 180,
    job: "ReportRetentionJob",
    description: "Üretilen scan raporları ve ekleri.",
  },
  {
    dataType: "Remediation Dry-Run (PatchRun)",
    icon: GitCommitHorizontal,
    days: 180,
    job: "PatchRunRetentionJob",
    description: "Dry-run sonucu üretilen diff metinleri ve doğrulama kayıtları.",
  },
  {
    dataType: "AI Prompt Geçmişi (PromptRun)",
    icon: Sparkles,
    days: 90,
    job: "PromptRunRetentionJob",
    description: "AI çağrılarının denetim kaydı (gerçek prompt/response metni zaten hiç saklanmaz).",
  },
  {
    dataType: "Ham Analyzer Çıktısı",
    icon: Database,
    days: 30,
    job: "ArtifactRetentionJob",
    description: "Her scan'in analyzer'lardan gelen işlenmemiş ham çıktısı (teşhis amaçlı).",
  },
  {
    dataType: "Geçici Scan Artifact'ları",
    icon: Archive,
    days: 7,
    job: "ArtifactRetentionJob",
    description: "Tarama sırasında oluşan geçici dosya/önbellek kayıtları.",
  },
];

function sortValue(policy: RetentionPolicy, key: string): string | number {
  switch (key) {
    case "dataType":
      return policy.dataType;
    case "days":
      return policy.days;
    case "job":
      return policy.job;
    default:
      return "";
  }
}

/**
 * QODR-0069 — dinamik/yapılandırılabilir retention UI'ı kapsam dışı;
 * backend'deki retention job'ları sabit bir süreyle periyodik çalışır
 * (bkz. her job'ın kendi dosyasındaki `RetentionPeriod` sabiti). Bu
 * sekme bu sabit süreleri bir tablo olarak görüntüler — değiştirilemez,
 * yalnızca bilgi amaçlıdır.
 *
 * QODR-0082 — gate eşikleri editörü, yeni bir sekme açmaya değecek kadar
 * büyük bir özellik olmadığı için bu mevcut sekmeye eklendi.
 */
export function RetentionTab({ isAdmin }: { isAdmin: boolean }) {
  const table = useTableControls(RETENTION_POLICIES, {
    defaultSortKey: "days",
    defaultSortDirection: "desc",
    getSortValue: sortValue,
    pageSize: 10,
  });

  return (
    <div className="flex flex-col gap-6">
      <GuideBanner>
        <p>
          Qodrion, veriyi gerektiğinden uzun tutmamak için aşağıdaki tabloları otomatik olarak
          temizler. Süreler sabittir ve şu an için tenant başına yapılandırılamaz.
        </p>
      </GuideBanner>

      <Card>
        <CardContent className="px-0">
          <Table>
            <TableHeader>
              <TableRow>
                <SortableTableHead label="Veri Türü" sortKey="dataType" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                <SortableTableHead label="Saklama Süresi" sortKey="days" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                <SortableTableHead label="Job" sortKey="job" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
              </TableRow>
            </TableHeader>
            <TableBody>
              {table.rows.map((policy) => {
                const Icon = policy.icon;
                return (
                  <TableRow key={policy.dataType}>
                    <TableCell>
                      <div className="flex items-center gap-2.5">
                        <div className="flex size-8 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
                          <Icon className="size-4" />
                        </div>
                        <div>
                          <p className="font-medium">{policy.dataType}</p>
                          <p className="text-xs text-muted-foreground">{policy.description}</p>
                        </div>
                      </div>
                    </TableCell>
                    <TableCell>
                      <span className="inline-flex items-center rounded-full bg-primary/10 px-2.5 py-1 text-sm font-semibold text-primary">
                        {policy.days} gün
                      </span>
                    </TableCell>
                    <TableCell className="font-mono text-xs text-muted-foreground">{policy.job}</TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
          <TablePagination
            page={table.page}
            totalPages={table.totalPages}
            totalCount={table.totalCount}
            pageSize={table.pageSize}
            onPageChange={table.setPage}
            onPageSizeChange={table.setPageSize}
            itemLabel="politika"
          />
        </CardContent>
      </Card>

      <GateThresholdSection isAdmin={isAdmin} />
    </div>
  );
}
