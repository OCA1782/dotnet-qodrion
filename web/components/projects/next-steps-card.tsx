import Link from "next/link";
import { CheckCircle2, Circle, Loader2 } from "lucide-react";

import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";

type Step = { done: boolean; busy?: boolean; title: string; description: string };

/**
 * Henüz taranmamış bir projenin sayfasında "şimdi ne yapmalıyım?" sorusunu yanıtlar:
 * proje eklendi → teknoloji analizi (otomatik) → TARAMA BAŞLAT → sonuçları incele.
 */
export function NextStepsCard({
  projectId,
  techStackReady,
  canStartScan,
}: {
  projectId: string;
  techStackReady: boolean;
  canStartScan: boolean;
}) {
  const steps: Step[] = [
    {
      done: true,
      title: "Proje eklendi",
      description: "Klasör/depo kaydedildi. Kaynak kodunuz bu makineden dışarı çıkmaz.",
    },
    {
      done: techStackReady,
      busy: !techStackReady,
      title: techStackReady ? "Teknoloji analizi tamamlandı" : "Teknoloji analizi yapılıyor…",
      description: techStackReady
        ? "Proje .csproj/web.config gibi dosyalardan otomatik tanındı (Tech Stack: Hazır). Bu adım tek başına bulgu üretmez; proje artık taranmaya hazır."
        : "Arka planda otomatik çalışır, birkaç saniye sürer; bu sayfa kendiliğinden güncellenir.",
    },
    {
      done: false,
      title: "Tarama başlatın",
      description:
        "Tarama; güvenlik, bağımlılık, mimari ve kod kalitesi kurallarını çalıştırır ve bir risk skoru ile bulgular üretir. Süre projenin büyüklüğüne göre saniyelerden birkaç dakikaya uzar.",
    },
    {
      done: false,
      title: "Sonuçları inceleyin",
      description:
        "Tarama bitince bulguları (dosya/satır, önem derecesi), Gate sonucunu (Pass/Warn/Block), AI açıklamalarını ve raporu bu proje altından görürsünüz.",
    },
  ];

  return (
    <Card className="mb-6 border-primary/30 bg-primary/[0.03]">
      <CardHeader>
        <CardTitle>Sıradaki adım: taramayı başlatın</CardTitle>
        <CardDescription>Projeniz kaydedildi, ancak henüz hiç taranmadı — bulgular taramadan sonra görünür.</CardDescription>
      </CardHeader>
      <CardContent className="flex flex-col gap-4">
        <ol className="flex flex-col gap-3">
          {steps.map((step) => (
            <li key={step.title} className="flex gap-3">
              {step.done ? (
                <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-success" aria-label="Tamamlandı" />
              ) : step.busy ? (
                <Loader2 className="mt-0.5 size-5 shrink-0 animate-spin text-amber-500" aria-label="İşleniyor" />
              ) : (
                <Circle className="mt-0.5 size-5 shrink-0 text-muted-foreground" aria-label="Bekliyor" />
              )}
              <div>
                <p className="text-sm font-medium">{step.title}</p>
                <p className="text-sm text-muted-foreground">{step.description}</p>
              </div>
            </li>
          ))}
        </ol>

        {canStartScan ? (
          <Button asChild size="lg" className="self-start shadow-md shadow-primary/20">
            <Link href={`/projects/${projectId}/scan/new`}>Taramayı Başlat →</Link>
          </Button>
        ) : (
          <p className="text-sm text-muted-foreground">
            Tarama başlatma yetkiniz yok (Admin veya Reviewer rolü gerekir). Yetkili bir kullanıcıdan taramayı başlatmasını isteyin.
          </p>
        )}
      </CardContent>
    </Card>
  );
}
