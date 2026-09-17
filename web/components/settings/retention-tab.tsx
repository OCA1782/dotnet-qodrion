import { Card, CardContent } from "@/components/ui/card";
import { GateThresholdSection } from "@/components/settings/gate-threshold-section";

/**
 * QODR-0069 — dinamik/yapılandırılabilir retention UI'ı kapsam dışı;
 * backend'deki retention job'ları (Report/PromptRun/PatchRun) sabit
 * 180 gün ile periyodik çalışıyor. Bu sekme yalnızca statik bir bilgi
 * metnidir.
 *
 * QODR-0082 — gate eşikleri editörü, yeni bir sekme açmaya değecek kadar
 * büyük bir özellik olmadığı için bu mevcut sekmeye eklendi.
 */
export function RetentionTab({ isAdmin }: { isAdmin: boolean }) {
  return (
    <div className="flex flex-col gap-6">
      <Card>
        <CardContent className="py-6 text-sm text-muted-foreground">
          <p>
            Raporlar, AI prompt kayıtları (PromptRun) ve remediation dry-run kayıtları (PatchRun) oluşturulmalarından
            180 gün sonra otomatik olarak silinir.
          </p>
          <p className="mt-2">Bu süre şu an için yapılandırılamaz.</p>
        </CardContent>
      </Card>

      <GateThresholdSection isAdmin={isAdmin} />
    </div>
  );
}
