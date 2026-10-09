"use client";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Card, CardContent } from "@/components/ui/card";
import { GuideBanner } from "@/components/ui/guide-banner";
import { Skeleton } from "@/components/ui/skeleton";
import { useWindowsAgentStatus } from "@/lib/queries/use-windows-agent-status";

function formatLastSeen(lastHeartbeatAtUtc: string | null): string {
  if (!lastHeartbeatAtUtc) {
    return "hiç görülmedi";
  }

  const seconds = Math.max(0, Math.floor((Date.now() - new Date(lastHeartbeatAtUtc).getTime()) / 1000));
  if (seconds < 60) return `${seconds} saniye önce`;
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes} dakika önce`;
  const hours = Math.floor(minutes / 60);
  return `${hours} saat önce`;
}

export function WindowsAgentTab() {
  const statusQuery = useWindowsAgentStatus();

  if (statusQuery.isLoading) {
    return <Skeleton className="h-24 w-full" />;
  }

  if (!statusQuery.data?.ok || !statusQuery.data.data) {
    return (
      <Alert variant="destructive">
        <AlertDescription>{statusQuery.data?.message ?? "Windows Agent durumu yüklenemedi."}</AlertDescription>
      </Alert>
    );
  }

  const status = statusQuery.data.data;

  return (
    <div className="flex flex-col gap-4">
      <GuideBanner>
        <p>
          Windows Agent, müşteri ortamında (konteyner değil) yerel olarak çalışan opsiyonel bir
          bileşendir; eski .NET Framework (4.6.2-4.8.1) projeleri için bir build-doğrulama
          (smoke-test) sinyali sağlar. Kod içeriği hiçbir zaman bu bağlantı üzerinden taşınmaz.
          Bağlı değilse, bu özellik sessizce devre dışı kalır — taramanın geri kalanını etkilemez.
        </p>
      </GuideBanner>
      <Card>
      <CardContent className="flex items-center gap-3 py-6">
        <Badge
          variant={status.connected ? "outline" : "secondary"}
          className={
            status.connected
              ? "bg-green-100 text-green-800 border-green-200 dark:bg-green-950 dark:text-green-300 dark:border-green-900"
              : ""
          }
        >
          {status.connected ? "Connected" : "Not connected"}
        </Badge>
        <span className="text-sm text-muted-foreground">
          Son görülme: {formatLastSeen(status.lastHeartbeatAtUtc)}
        </span>
      </CardContent>
      </Card>
    </div>
  );
}
