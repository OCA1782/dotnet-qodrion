"use client";

import { useEffect, useState } from "react";

import { GenerateReportControl } from "@/components/reports/generate-report-control";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { useConfirm } from "@/components/ui/confirm-dialog";
import { Dialog, DialogContent, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Skeleton } from "@/components/ui/skeleton";
import { SortableTableHead } from "@/components/ui/sortable-table-head";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { TablePagination } from "@/components/ui/table-pagination";
import { downloadReport, fetchReportPreview, type ReportPreview, type ReportResponse } from "@/lib/api";
import { useDeleteReport, useRetryReport, useScanReports } from "@/lib/queries/use-reports";
import { useTableControls } from "@/lib/use-table-controls";

const IN_PROGRESS_STATUSES = new Set(["Queued", "Generating"]);
const PREVIEWABLE_FORMATS = new Set(["Pdf", "Markdown"]);
const STATUS_LABELS: Record<string, string> = {
  Queued: "Kuyrukta",
  Generating: "Üretiliyor",
  Completed: "Hazır",
  Failed: "Başarısız",
};

function reportSortValue(report: ReportResponse, key: string): string | number {
  switch (key) {
    case "format":
      return report.format;
    case "status":
      return report.status;
    case "createdAtUtc":
      return new Date(report.createdAtUtc).getTime();
    case "generatedAtUtc":
      return report.generatedAtUtc ? new Date(report.generatedAtUtc).getTime() : 0;
    default:
      return "";
  }
}

/**
 * Bir taramanın raporları: yeni rapor talebi (birden fazla talep art arda verilebilir), üretim durumunu canlı gösteren liste,
 * satırdan önizleme/indirme/silme ve seçilenleri toplu indirme/silme. Hem tarama sonucu hem Rapor Merkezi ekranında kullanılır.
 */
export function ScanReportsPanel({ scanId, canManage }: { scanId: string; canManage: boolean }) {
  const reportsQuery = useScanReports(scanId);
  const deleteReport = useDeleteReport(scanId);
  const { confirm, confirmDialog } = useConfirm();
  const [previewedReport, setPreviewedReport] = useState<ReportResponse | null>(null);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [bulkMessage, setBulkMessage] = useState<string | null>(null);

  const allReports = reportsQuery.data?.ok ? (reportsQuery.data.data ?? []) : [];
  const table = useTableControls(allReports, {
    defaultSortKey: "createdAtUtc",
    defaultSortDirection: "desc",
    getSortValue: reportSortValue,
    pageSize: 10,
  });
  const reports = table.rows;
  const existingIds = new Set(allReports.map((r) => r.id));
  const selectedReports = allReports.filter((r) => selected.has(r.id) && existingIds.has(r.id));
  const downloadable = selectedReports.filter((r) => r.status === "Completed");
  const deletable = selectedReports.filter((r) => !IN_PROGRESS_STATUSES.has(r.status));
  const inProgressCount = allReports.filter((r) => IN_PROGRESS_STATUSES.has(r.status)).length;
  const pageIds = reports.map((r) => r.id);
  const allPageSelected = pageIds.length > 0 && pageIds.every((id) => selected.has(id));

  function toggle(id: string) {
    setSelected((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  function togglePage() {
    setSelected((prev) => {
      const next = new Set(prev);
      for (const id of pageIds) {
        if (allPageSelected) next.delete(id);
        else next.add(id);
      }
      return next;
    });
  }

  async function handleBulkDownload() {
    setBulkMessage(null);
    for (const report of downloadable) {
      const result = await downloadReport(report);
      if (!result.ok) {
        setBulkMessage(result.message ?? "Bir rapor indirilemedi.");
        return;
      }
    }
  }

  async function handleBulkDelete() {
    const ok = await confirm({
      title: `${deletable.length} rapor silinsin mi?`,
      description: "Seçili raporlar ve dosyaları kalıcı olarak silinir. Bu işlem geri alınamaz.",
      confirmLabel: "Evet, sil",
    });
    if (!ok) return;
    setBulkMessage(null);
    let failed = 0;
    for (const report of deletable) {
      const result = await deleteReport.mutateAsync(report.id);
      if (!result.ok) failed += 1;
    }
    setSelected(new Set());
    if (failed > 0) setBulkMessage(`${failed} rapor silinemedi.`);
  }

  return (
    <div className="flex flex-col gap-4">
      {canManage && <GenerateReportControl scanId={scanId} />}

      {reportsQuery.isLoading && <Skeleton className="h-32 w-full" />}

      {reportsQuery.data && !reportsQuery.data.ok && (
        <Alert variant="destructive">
          <AlertDescription>{reportsQuery.data.message ?? "Raporlar yüklenemedi."}</AlertDescription>
        </Alert>
      )}

      {!reportsQuery.isLoading && reportsQuery.data?.ok && (
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h3 className="text-sm font-semibold">
            Oluşturulan raporlar ({allReports.length})
            {inProgressCount > 0 && (
              <span className="ml-2 text-xs font-normal text-muted-foreground">{inProgressCount} tanesi hazırlanıyor…</span>
            )}
          </h3>
          {selectedReports.length > 0 && (
            <div className="flex items-center gap-2">
              <span className="text-xs text-muted-foreground">{selectedReports.length} seçili</span>
              <Button size="sm" variant="outline" onClick={handleBulkDownload} disabled={downloadable.length === 0}>
                Seçilenleri indir
              </Button>
              {canManage && (
                <Button
                  size="sm"
                  variant="outline"
                  className="text-destructive"
                  onClick={handleBulkDelete}
                  disabled={deletable.length === 0 || deleteReport.isPending}
                >
                  Seçilenleri sil
                </Button>
              )}
            </div>
          )}
        </div>
      )}

      {bulkMessage && (
        <Alert variant="destructive">
          <AlertDescription>{bulkMessage}</AlertDescription>
        </Alert>
      )}

      {!reportsQuery.isLoading && reportsQuery.data?.ok && table.totalCount === 0 && (
        <p className="rounded-md border border-dashed py-8 text-center text-sm text-muted-foreground">
          Henüz rapor oluşturulmadı. Yukarıdan bir format seçip <strong>Rapor Oluştur</strong>&apos;a basın; rapor burada listelenir.
        </p>
      )}

      {!reportsQuery.isLoading && reportsQuery.data?.ok && table.totalCount > 0 && (
        <div className="rounded-lg border">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead className="w-8">
                  <input type="checkbox" aria-label="Sayfadaki tüm raporları seç" checked={allPageSelected} onChange={togglePage} />
                </TableHead>
                <SortableTableHead label="Format" sortKey="format" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                <SortableTableHead label="Durum" sortKey="status" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                <SortableTableHead label="Oluşturulma" sortKey="createdAtUtc" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                <SortableTableHead label="Tamamlanma" sortKey="generatedAtUtc" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                <TableHead className="text-right">Aksiyon</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {reports.map((report) => (
                <ReportRow
                  key={report.id}
                  report={report}
                  scanId={scanId}
                  canManage={canManage}
                  checked={selected.has(report.id)}
                  onToggle={() => toggle(report.id)}
                  onPreview={setPreviewedReport}
                />
              ))}
            </TableBody>
          </Table>
          <TablePagination
            page={table.page}
            totalPages={table.totalPages}
            totalCount={table.totalCount}
            pageSize={table.pageSize}
            onPageChange={table.setPage}
            onPageSizeChange={table.setPageSize}
            itemLabel="rapor"
          />
        </div>
      )}

      {confirmDialog}
      <ReportPreviewDialog report={previewedReport} onClose={() => setPreviewedReport(null)} />
    </div>
  );
}

function ReportPreviewDialog({ report, onClose }: { report: ReportResponse | null; onClose: () => void }) {
  const [preview, setPreview] = useState<ReportPreview | null>(null);

  useEffect(() => {
    if (!report) return;
    let cancelled = false;
    void fetchReportPreview(report).then((result) => {
      if (!cancelled) setPreview(result);
    });
    return () => {
      cancelled = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [report?.id]);

  function handleOpenChange(open: boolean) {
    if (!open) {
      if (preview?.ok && preview.kind === "pdf") {
        URL.revokeObjectURL(preview.blobUrl);
      }
      setPreview(null);
      onClose();
    }
  }

  return (
    <Dialog open={report !== null} onOpenChange={handleOpenChange}>
      <DialogContent className="max-h-[85vh] max-w-3xl overflow-y-auto">
        <DialogHeader>
          <DialogTitle>Rapor Önizleme — {report?.format}</DialogTitle>
        </DialogHeader>

        {!preview && <Skeleton className="h-96 w-full" />}

        {preview && !preview.ok && (
          <Alert variant="destructive">
            <AlertDescription>{preview.message}</AlertDescription>
          </Alert>
        )}

        {preview?.ok && preview.kind === "pdf" && (
          <iframe src={preview.blobUrl} className="h-[70vh] w-full rounded-md border" title="Rapor önizleme" />
        )}

        {preview?.ok && preview.kind === "markdown" && (
          <pre className="max-h-[70vh] overflow-auto rounded-md border bg-muted/30 p-4 text-xs whitespace-pre-wrap">
            {preview.text}
          </pre>
        )}
      </DialogContent>
    </Dialog>
  );
}

function ReportRow({
  report,
  scanId,
  canManage,
  checked,
  onToggle,
  onPreview,
}: {
  report: ReportResponse;
  scanId: string;
  canManage: boolean;
  checked: boolean;
  onToggle: () => void;
  onPreview: (report: ReportResponse) => void;
}) {
  const [rowError, setRowError] = useState<string | null>(null);
  const retryReport = useRetryReport(scanId);
  const deleteReport = useDeleteReport(scanId);
  const { confirm, confirmDialog } = useConfirm();
  const inProgress = IN_PROGRESS_STATUSES.has(report.status);

  async function handleDownload() {
    setRowError(null);
    const result = await downloadReport(report);
    if (!result.ok) setRowError(result.message ?? "Rapor indirilemedi.");
  }

  async function handleDelete() {
    setRowError(null);
    const ok = await confirm({
      title: "Rapor silinsin mi?",
      description: `${report.format} raporu ve dosyası kalıcı olarak silinir. Bu işlem geri alınamaz.`,
      confirmLabel: "Evet, sil",
    });
    if (!ok) return;
    const result = await deleteReport.mutateAsync(report.id);
    if (!result.ok) setRowError(result.message ?? "Rapor silinemedi.");
  }

  return (
    <TableRow data-state={checked ? "selected" : undefined}>
      <TableCell>
        {confirmDialog}
        <input type="checkbox" aria-label={`${report.format} raporunu seç`} checked={checked} onChange={onToggle} />
      </TableCell>
      <TableCell className="font-medium">{report.format}</TableCell>
      <TableCell>
        <Badge variant={report.status === "Failed" ? "destructive" : report.status === "Completed" ? "outline" : "secondary"}>
          {STATUS_LABELS[report.status] ?? report.status}
          {inProgress ? "…" : ""}
        </Badge>
        {report.status === "Failed" && report.failureReason && (
          <p className="mt-1 text-xs text-muted-foreground">{report.failureReason}</p>
        )}
        {rowError && <p className="mt-1 text-xs text-destructive">{rowError}</p>}
      </TableCell>
      <TableCell className="text-sm text-muted-foreground">{new Date(report.createdAtUtc).toLocaleString("tr-TR")}</TableCell>
      <TableCell className="text-sm text-muted-foreground">
        {report.generatedAtUtc ? new Date(report.generatedAtUtc).toLocaleString("tr-TR") : "—"}
      </TableCell>
      <TableCell>
        <div className="flex flex-wrap justify-end gap-2">
          {report.status === "Completed" && PREVIEWABLE_FORMATS.has(report.format) && (
            <Button size="sm" variant="outline" onClick={() => onPreview(report)}>
              Önizle
            </Button>
          )}
          {report.status === "Completed" && (
            <Button size="sm" variant="outline" onClick={handleDownload}>
              İndir
            </Button>
          )}
          {report.status === "Failed" && canManage && (
            <Button size="sm" variant="outline" onClick={() => retryReport.mutate(report.id)} disabled={retryReport.isPending}>
              Retry
            </Button>
          )}
          {canManage && !inProgress && (
            <Button size="sm" variant="outline" className="text-destructive" onClick={handleDelete} disabled={deleteReport.isPending}>
              Sil
            </Button>
          )}
        </div>
      </TableCell>
    </TableRow>
  );
}
