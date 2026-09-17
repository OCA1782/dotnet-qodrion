"use client";

import { use, useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { GenerateReportControl } from "@/components/reports/generate-report-control";
import { ReportNarrativeControl } from "@/components/scans/report-narrative-control";
import { downloadReport, type ReportResponse } from "@/lib/api";
import { canManageProjects } from "@/lib/roles";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useRetryReport, useScanReports } from "@/lib/queries/use-reports";

const IN_PROGRESS_STATUSES = new Set(["Queued", "Generating"]);

export default function ReportCenterPage({ params }: { params: Promise<{ scanId: string }> }) {
  const { scanId } = use(params);
  const reportsQuery = useScanReports(scanId);
  const currentUser = useCurrentUser();

  const canManage = Boolean(currentUser.data?.ok && canManageProjects(currentUser.data.data?.role));
  const reports = reportsQuery.data?.ok ? (reportsQuery.data.data ?? []) : [];

  return (
    <div className="mx-auto max-w-3xl">
      <h1 className="mb-6 text-2xl font-semibold">Rapor Merkezi</h1>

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
            <CardTitle>AI Narrative</CardTitle>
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
                  <ReportRow key={report.id} report={report} scanId={scanId} canManage={canManage} />
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      )}
    </div>
  );
}

function ReportRow({
  report,
  scanId,
  canManage,
}: {
  report: ReportResponse;
  scanId: string;
  canManage: boolean;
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
      <TableCell className="text-right">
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
