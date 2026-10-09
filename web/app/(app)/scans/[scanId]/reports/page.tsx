"use client";

import { use, useEffect, useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Dialog, DialogContent, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { GenerateReportControl } from "@/components/reports/generate-report-control";
import { ReportNarrativeControl } from "@/components/scans/report-narrative-control";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { downloadReport, fetchReportPreview, type ReportPreview, type ReportResponse } from "@/lib/api";
import { canManageProjects } from "@/lib/roles";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useRetryReport, useScanReports } from "@/lib/queries/use-reports";

const IN_PROGRESS_STATUSES = new Set(["Queued", "Generating"]);
const PREVIEWABLE_FORMATS = new Set(["Pdf", "Markdown"]);

export default function ReportCenterPage({ params }: { params: Promise<{ scanId: string }> }) {
  const { scanId } = use(params);
  const reportsQuery = useScanReports(scanId);
  const currentUser = useCurrentUser();
  const [previewedReport, setPreviewedReport] = useState<ReportResponse | null>(null);

  const canManage = Boolean(currentUser.data?.ok && canManageProjects(currentUser.data.data?.role));
  const reports = reportsQuery.data?.ok ? (reportsQuery.data.data ?? []) : [];

  return (
    <div className="mx-auto max-w-3xl">
      <h1 className="mb-6 text-2xl font-semibold">Rapor Merkezi</h1>

      <GuideBanner>
        <p>
          Bu taramanın tüm rapor üretim geçmişini görür, yeni rapor talep eder ve tamamlananları
          önizler/indirirsiniz. Rapor üretimi arka planda kuyruğa alınır (Queued → Generating →
          Completed); başarısız olursa <strong>Retry</strong> ile yeniden deneyebilirsiniz.
        </p>
      </GuideBanner>

      {canManage && (
        <Card className="mb-4">
          <CardHeader>
            <CardTitle>Yeni Rapor</CardTitle>
          </CardHeader>
          <CardContent>
            <GenerateReportControl scanId={scanId} />
          </CardContent>
        </Card>
      )}

      {canManage && (
        <Card className="mb-4">
          <CardHeader>
            <CardTitle className="inline-flex items-center gap-1">
              AI Narrative
              <InfoHint text="Risk skoru ve bulgulara dayanarak, AI sağlayıcısı üzerinden (redaksiyon uygulanmış metadata ile — gerçek kaynak kod asla gönderilmez) okunabilir bir düz-metin özet üretir. Rapor dosyasından bağımsızdır; yalnızca bu ekranda görüntülenir." />
            </CardTitle>
          </CardHeader>
          <CardContent>
            <ReportNarrativeControl scanId={scanId} />
          </CardContent>
        </Card>
      )}

      {reportsQuery.isLoading && <Skeleton className="h-40 w-full" />}

      {reportsQuery.data && !reportsQuery.data.ok && (
        <Alert variant="destructive">
          <AlertDescription>{reportsQuery.data.message ?? "Raporlar yüklenemedi."}</AlertDescription>
        </Alert>
      )}

      {!reportsQuery.isLoading && reportsQuery.data?.ok && reports.length === 0 && (
        <Card>
          <CardContent className="py-10 text-center text-sm text-muted-foreground">
            Henüz rapor oluşturulmadı.
          </CardContent>
        </Card>
      )}

      {!reportsQuery.isLoading && reportsQuery.data?.ok && reports.length > 0 && (
        <Card>
          <CardContent className="px-0">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Format</TableHead>
                  <TableHead>Durum</TableHead>
                  <TableHead>Oluşturulma</TableHead>
                  <TableHead>Tamamlanma</TableHead>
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
                    onPreview={setPreviewedReport}
                  />
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      )}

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
  onPreview,
}: {
  report: ReportResponse;
  scanId: string;
  canManage: boolean;
  onPreview: (report: ReportResponse) => void;
}) {
  const [downloadError, setDownloadError] = useState<string | null>(null);
  const retryReport = useRetryReport(scanId);

  async function handleDownload() {
    setDownloadError(null);
    const result = await downloadReport(report);
    if (!result.ok) {
      setDownloadError(result.message ?? "Rapor indirilemedi.");
    }
  }

  return (
    <TableRow>
      <TableCell className="font-medium">{report.format}</TableCell>
      <TableCell>
        <Badge
          variant={
            report.status === "Failed" ? "destructive" : report.status === "Completed" ? "outline" : "secondary"
          }
        >
          {IN_PROGRESS_STATUSES.has(report.status) ? `${report.status}…` : report.status}
        </Badge>
        {report.status === "Failed" && report.failureReason && (
          <p className="mt-1 text-xs text-muted-foreground">{report.failureReason}</p>
        )}
        {downloadError && <p className="mt-1 text-xs text-destructive">{downloadError}</p>}
      </TableCell>
      <TableCell className="text-sm text-muted-foreground">
        {new Date(report.createdAtUtc).toLocaleString("tr-TR")}
      </TableCell>
      <TableCell className="text-sm text-muted-foreground">
        {report.generatedAtUtc ? new Date(report.generatedAtUtc).toLocaleString("tr-TR") : "—"}
      </TableCell>
      <TableCell className="flex flex-wrap justify-end gap-2 text-right">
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
          <Button
            size="sm"
            variant="outline"
            onClick={() => retryReport.mutate(report.id)}
            disabled={retryReport.isPending}
          >
            Retry
          </Button>
        )}
      </TableCell>
    </TableRow>
  );
}
