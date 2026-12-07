"use client";

import { use } from "react";

import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { ScanReportsPanel } from "@/components/reports/scan-reports-panel";
import { ReportNarrativeControl } from "@/components/scans/report-narrative-control";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { canManageProjects } from "@/lib/roles";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useScan } from "@/lib/queries/use-scan";
import { WorkflowPageHeader } from "@/components/workflow-page-header";

export default function ReportCenterPage({ params }: { params: Promise<{ scanId: string }> }) {
  const { scanId } = use(params);
  const scanQuery = useScan(scanId);
  const projectId = scanQuery.data?.ok ? scanQuery.data.data?.projectId : undefined;
  const currentUser = useCurrentUser();

  const canManage = Boolean(currentUser.data?.ok && canManageProjects(currentUser.data.data?.role));

  return (
    <div className="mx-auto max-w-4xl">
      <WorkflowPageHeader
        backHref={`/scans/${scanId}`}
        backLabel="Scan Sonucuna Dön"
        title="Rapor Merkezi"
        here={6}
        projectId={projectId}
        scanId={scanId}
      />

      <GuideBanner>
        <p>
          Bu taramanın raporlarını yönetirsiniz: istediğiniz kadar yeni rapor talep eder, hazır olanları
          önizler/indirir, istemediklerinizi silersiniz. Rapor üretimi arka planda kuyruğa alınır (Queued → Generating →
          Completed); başarısız olursa <strong>Retry</strong> ile yeniden deneyebilirsiniz.
        </p>
      </GuideBanner>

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

      <Card>
        <CardHeader>
          <CardTitle>Raporlar</CardTitle>
        </CardHeader>
        <CardContent>
          <ScanReportsPanel scanId={scanId} canManage={canManage} />
        </CardContent>
      </Card>
    </div>
  );
}
