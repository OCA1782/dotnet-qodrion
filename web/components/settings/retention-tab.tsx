import { Card, CardContent } from "@/components/ui/card";
import { GateThresholdSection } from "@/components/settings/gate-threshold-section";
import { GuideBanner } from "@/components/ui/guide-banner";

/**
 * QODR-0069 — dinamik/yapılandırılabilir retention UI'ı kapsam dışı;
 * backend'deki retention job'ları sabit bir süreyle periyodik çalışıyor
 * (Report/PatchRun: 180 gün, PromptRun: 90 gün — bkz. QODR-0083'te
 * düzeltilen metin uyuşmazlığı). Bu sekme yalnızca statik bir bilgi
 * metnidir.
 *
 * QODR-0082 — gate eşikleri editörü, yeni bir sekme açmaya değecek kadar
 * büyük bir özellik olmadığı için bu mevcut sekmeye eklendi.
 */
export function RetentionTab({ isAdmin }: { isAdmin: boolean }) {
  return (
    <div className="flex flex-col gap-6">
      <GuideBanner>
        <p>
          Qodrion, veriyi gerektiğinden uzun tutmamak için bazı tabloları otomatik olarak
          temizler. Aşağıda bu sürelere ve Gate (Pass/Warn/Block) eşiklerine dair bilgi bulunur.
        </p>
      </GuideBanner>

      <Card>
        <CardContent className="py-6 text-sm text-muted-foreground">
          <p>
            Raporlar ve remediation dry-run kayıtları (PatchRun) oluşturulmalarından 180 gün sonra; AI prompt
            kayıtları (PromptRun) ise 90 gün sonra otomatik olarak silinir.
          </p>
          <p className="mt-2">Bu süreler şu an için yapılandırılamaz.</p>
        </CardContent>
      </Card>

      <GateThresholdSection isAdmin={isAdmin} />
    </div>
  );
}
