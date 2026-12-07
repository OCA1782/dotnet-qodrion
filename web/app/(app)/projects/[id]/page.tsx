"use client";

import Link from "next/link";
import { use } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { BackLink } from "@/components/ui/back-link";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { GuideBanner } from "@/components/ui/guide-banner";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { LatestScanCard } from "@/components/projects/latest-scan-card";
import { NextStepsCard } from "@/components/projects/next-steps-card";
import { ProjectInfoCard } from "@/components/projects/project-info-card";
import { ScanStatusBadge } from "@/components/scans/scan-status-badge";
import { InfoHint } from "@/components/ui/info-hint";
import { WorkflowStepper } from "@/components/workflow-stepper";
import type { ScanRunResponse } from "@/lib/api";
import { canManageProjects } from "@/lib/roles";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useProjectScans } from "@/lib/queries/use-project-scans";
import { useProject } from "@/lib/queries/use-projects";

const TERMINAL_SCAN_STATUSES = new Set(["Completed", "PartialCompleted", "Failed", "Cancelled"]);

/** Taramalara göre iş akışı şeridinin adımını ve sıradaki eylemini belirler. */
function ProjectWorkflow({
  projectId,
  scans,
  canStartScan,
}: {
  projectId: string;
  scans: ScanRunResponse[];
  canStartScan: boolean;
}) {
  const latest = scans[0];

  if (!latest) {
    return (
      <WorkflowStepper
        here={1}
        hereSub="Proje detayı"
        next={2}
        projectId={projectId}
        message="Proje hazır; henüz taranmadı. Aşağıdaki karttan ilk taramayı başlatın."
      />
    );
  }

  if (!TERMINAL_SCAN_STATUSES.has(latest.status)) {
    return (
      <WorkflowStepper
        here={1}
        hereSub="Proje detayı"
        next={2}
        nextLabel="Devam ediyor"
        projectId={projectId}
        scanId={latest.id}
        message="Tarama çalışıyor; bu sayfa kendiliğinden güncellenir."
      />
    );
  }

  if (latest.status === "Failed" || latest.status === "Cancelled") {
    return (
      <WorkflowStepper
        here={1}
        hereSub="Proje detayı"
        next={2}
        projectId={projectId}
        scanId={latest.id}
        message={`Son tarama ${latest.status === "Failed" ? "başarısız oldu" : "iptal edildi"}; yeniden deneyin.`}
        action={canStartScan ? { label: "Yeniden Dene →", href: `/projects/${projectId}/scan/new` } : undefined}
      />
    );
  }

  return (
    <WorkflowStepper
      here={1}
        hereSub="Proje detayı"
      next={4}
      projectId={projectId}
      scanId={latest.id}
      message="Son tarama sonucu aşağıda (ayrıntısı Adım 3'te). Şimdi sonucu oluşturan bulguları inceleyin; hiç bulgu yoksa doğrudan rapor oluşturabilirsiniz."
      action={{ label: "Bulguları incele →", href: `/scans/${latest.id}/findings` }}
    />
  );
}

export default function ProjectDetailPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params);
  const projectQuery = useProject(id);
  const scansQuery = useProjectScans(id);
  const currentUser = useCurrentUser();

  const canStartScan = currentUser.data?.ok && canManageProjects(currentUser.data.data?.role);

  if (projectQuery.isLoading) {
    return (
      <div className="mx-auto max-w-4xl">
        <Skeleton className="h-8 w-64" />
      </div>
    );
  }

  if (!projectQuery.data?.ok || !projectQuery.data.data) {
    return (
      <div className="mx-auto max-w-4xl">
        <BackLink href="/" label="Projeler'e Dön" />
        <Alert variant="destructive">
          <AlertDescription>{projectQuery.data?.message ?? "Proje bulunamadı."}</AlertDescription>
        </Alert>
      </div>
    );
  }

  const project = projectQuery.data.data;
  const scans = scansQuery.data?.ok ? (scansQuery.data.data ?? []) : [];

  return (
    <div className="mx-auto max-w-4xl">
      <BackLink href="/" label="Projeler'e Dön" />
      <div className="mb-6 flex items-center justify-between gap-4">
        <div>
          <p className="text-xs font-semibold tracking-wider text-muted-foreground uppercase">Proje detayı</p>
          <h1 className="text-2xl font-semibold">{project.name}</h1>
          <p className="text-sm text-muted-foreground">
            {project.domain} · {project.criticality}
          </p>
        </div>
        {canStartScan && (
          <Button asChild>
            <Link href={`/projects/${id}/scan/new`}>Yeni Scan Başlat</Link>
          </Button>
        )}
      </div>

      {!scansQuery.isLoading && scansQuery.data?.ok && (
        <ProjectWorkflow projectId={id} scans={scans} canStartScan={!!canStartScan} />
      )}

      {/* Sıra: 1) proje bilgileri 2) son tarama sonucu (taranmamışsa sıradaki adım) 3) scan geçmişi */}
      <ProjectInfoCard project={project} />

      {!scansQuery.isLoading && scansQuery.data?.ok && scans.length === 0 && (
        <NextStepsCard projectId={id} techStackReady={!!project.techStackJson} canStartScan={!!canStartScan} />
      )}

      {scans.length > 0 && <LatestScanCard key={scans[0].id} scan={scans[0]} previousScan={scans[1]} />}

      <GuideBanner>
        <p>
          <strong>Yeni Scan Başlat</strong>, bu proje için kaynak kodu analiz edip bulgu/risk skoru
          üreten bir tarama başlatır. Aşağıdaki liste bu projenin geçmiş taramalarını gösterir;
          herhangi bir satıra tıklayarak o taramanın sonucuna (risk skoru, bulgular, rapor) gidebilirsiniz.
        </p>
      </GuideBanner>

      <Card>
        <CardHeader>
          <CardTitle>Scan Geçmişi</CardTitle>
        </CardHeader>
        <CardContent className="px-0">
          {scansQuery.isLoading && (
            <div className="flex flex-col gap-2 px-6">
              <Skeleton className="h-8 w-full" />
              <Skeleton className="h-8 w-full" />
            </div>
          )}

          {!scansQuery.isLoading && scans.length === 0 && (
            <p className="px-6 text-sm text-muted-foreground">Henüz taranmadı — yukarıdaki &quot;Taramayı Başlat&quot; ile ilk taramayı çalıştırın.</p>
          )}

          {!scansQuery.isLoading && scans.length > 0 && (
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Başlatıldı</TableHead>
                  <TableHead>Tarama türü</TableHead>
                  <TableHead>Süre</TableHead>
                  <TableHead>
                    <span className="inline-flex items-center gap-1">
                      Durum
                      <InfoHint text="Pass (yeşil): politika ihlali yok. Warn (sarı): dikkat edilmesi gereken bulgular var ama blok değil. Block (kırmızı): Critical+Security gibi ciddi bulgular var. Parantez içindeki sayı 0-100 arası risk skorudur." />
                    </span>
                  </TableHead>
                  <TableHead className="text-right">İşlem</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {scans.map((scan) => (
                  <TableRow key={scan.id}>
                    <TableCell>
                      <Link href={`/scans/${scan.id}`} className="hover:underline">
                        {new Date(scan.createdAtUtc).toLocaleString("tr-TR")}
                      </Link>
                    </TableCell>
                    <TableCell>{scan.scanMode}</TableCell>
                    <TableCell>
                      {scan.startedAtUtc && scan.finishedAtUtc
                        ? `${Math.max(0, Math.round((new Date(scan.finishedAtUtc).getTime() - new Date(scan.startedAtUtc).getTime()) / 1000))} sn`
                        : "—"}
                    </TableCell>
                    <TableCell>
                      <ScanStatusBadge scanId={scan.id} status={scan.status} />
                    </TableCell>
                    <TableCell className="text-right">
                      <Button asChild size="sm" variant="outline">
                        <Link href={`/scans/${scan.id}`}>Detay</Link>
                      </Button>
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          )}
        </CardContent>
      </Card>
    </div>
  );
}
