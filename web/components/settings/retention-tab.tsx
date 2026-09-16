import { Card, CardContent } from "@/components/ui/card";

/**
 * QODR-0069 — dinamik/yapılandırılabilir retention UI'ı kapsam dışı;
 * backend'deki retention job'ları (Report/PromptRun/PatchRun) sabit
 * 180 gün ile periyodik çalışıyor. Bu sekme yalnızca statik bir bilgi
 * metnidir.
 */
export function RetentionTab() {
  return (
    <Card>
      <CardContent className="py-6 text-sm text-muted-foreground">
        <p>
          Raporlar, AI prompt kayıtları (PromptRun) ve remediation dry-run kayıtları (PatchRun) oluşturulmalarından
          180 gün sonra otomatik olarak silinir.
        </p>
        <p className="mt-2">Bu süre şu an için yapılandırılamaz.</p>
      </CardContent>
    </Card>
  );
}
