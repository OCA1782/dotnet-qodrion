import type { BuildTestResultResponse, RiskScoreResponse } from "@/lib/api";
import { InfoHint } from "@/components/ui/info-hint";
import { cn } from "@/lib/utils";

type FactorKey = "severityFactor" | "businessCriticalityFactor" | "blastRadiusFactor" | "testCoverageRiskFactor" | "confidenceFactor";

const FACTORS: { key: FactorKey; label: string; weight: number; hint: string }[] = [
  {
    key: "severityFactor",
    label: "Severity",
    weight: 40,
    hint: "Bulgular arasındaki en yüksek önem derecesine göre belirlenir (Critical=100, High=70, Medium=40, Low=10). Tek bir Critical bulgu bile bu faktörü maksimuma çıkarır — çok sayıda düşük önemli bulgu arasında sulandırılmaz.",
  },
  {
    key: "businessCriticalityFactor",
    label: "Business Criticality",
    weight: 20,
    hint: "Projenin 'Kritiklik' ayarından gelir (Low=25, Normal=50, High=75, Critical=100). Projeler ekranından veya proje ayarlarından değiştirilebilir.",
  },
  {
    key: "blastRadiusFactor",
    label: "Blast Radius",
    weight: 20,
    hint: "Bulgunun bulunduğu projeyi doğrudan/dolaylı kullanan diğer projelerin (modüllerin) oranıdır — proje bağımlılık grafından hesaplanır. Çok kullanılan bir kütüphanedeki sorun daha yüksek 'patlama yarıçapı' demektir.",
  },
  {
    key: "testCoverageRiskFactor",
    label: "Test Coverage Risk",
    weight: 10,
    hint: "Ölçülen satır kapsamının tümleyenidir (100 − kapsam%). Kapsam, Build/Test doğrulaması çalıştırıldığında coverlet raporundan alınır.",
  },
  {
    key: "confidenceFactor",
    label: "Confidence",
    weight: 10,
    hint: "Bulguların ortalama güven derecesidir (High=100, Medium=60, Low=20). Düşük değer, bulguların bir kısmının yanlış pozitif olma ihtimalinin daha yüksek olduğu anlamına gelir.",
  },
];

/** QODR-0173 — faktör gerçek veriden mi, eski yaklaşıklıktan mı geliyor? Eski taramalarda/Build-Test'siz taramalarda yaklaşıklık kullanılır. */
const PROXY_HINTS: Partial<Record<FactorKey, { source: "blastRadiusSource" | "testCoverageRiskSource"; proxy: string; hint: string }>> = {
  blastRadiusFactor: {
    source: "blastRadiusSource",
    proxy: "FileProxy",
    hint: "Yaklaşıklık: proje bağımlılık grafı bulunamadı (.csproj yok ya da eski tarama); tek dosyada biriken en yüksek bulgu sayısı × 20 (en fazla 100) kullanıldı.",
  },
  testCoverageRiskFactor: {
    source: "testCoverageRiskSource",
    proxy: "RuleProxy",
    hint: "Yaklaşıklık: kapsam ölçülmedi (Build/Test doğrulaması çalışmadı); QD-DOTNET-TEST-* bulgusu varsa 100, yoksa 0 kullanıldı.",
  },
};

const GATE_LABELS: Record<string, string> = {
  BuildTest: "Build/Test",
  Security: "Güvenlik",
  Policy: "Politika",
  ReleaseRisk: "Yayın Riski",
  PostRemediation: "Düzeltme Sonrası",
};

const GATE_RESULT_LABELS: Record<string, string> = { Pass: "Geçti", Warn: "Uyarı", Block: "Engel", NotEvaluated: "Değerlendirilmedi" };

function gateBadgeClass(result: string): string {
  if (result === "Block") return "bg-destructive/15 text-destructive";
  if (result === "Warn") return "bg-amber-500/15 text-amber-700 dark:text-amber-400";
  if (result === "Pass") return "bg-success/15 text-success";
  return "bg-muted text-muted-foreground";
}

export function BuildTestSummary({ result }: { result: BuildTestResultResponse }) {
  const labels: Record<string, string> = {
    Passed: "Başarılı",
    BuildFailed: "Build başarısız",
    TestsFailed: "Testler başarısız",
    TimedOut: "Zaman aşımı",
    NotRun: "Çalıştırılamadı",
  };
  return (
    <div className="flex flex-col gap-1 rounded-lg border p-3 text-sm" aria-label="Build/Test sonucu" role="group">
      <span className="font-medium">Build/Test: {labels[result.outcome] ?? result.outcome}</span>
      {result.reason && <span className="text-xs text-muted-foreground">{result.reason}</span>}
      {result.testsTotal !== null && (
        <span className="text-xs text-muted-foreground">
          Test: {result.testsPassed ?? 0}/{result.testsTotal} geçti, {result.testsFailed ?? 0} başarısız, {result.testsSkipped ?? 0} atlandı
        </span>
      )}
      {result.lineCoveragePercent !== null && (
        <span className="text-xs text-muted-foreground">Satır kapsamı: %{result.lineCoveragePercent}</span>
      )}
    </div>
  );
}

function barColorClass(value: number): string {
  if (value >= 70) return "bg-destructive";
  if (value >= 40) return "bg-amber-500";
  return "bg-success";
}

export function RiskFactorGrid({ score }: { score: RiskScoreResponse }) {
  return (
    <div className="flex flex-col gap-5">
      <div className="flex items-center gap-4 rounded-lg border bg-muted/20 p-4">
        <div className="text-4xl font-bold tabular-nums">{score.overallScore}</div>
        <div className="flex flex-col gap-0.5">
          <span className="inline-flex items-center gap-1 text-sm font-medium">
            Genel Risk Skoru (0-100)
            <InfoHint text="Aşağıdaki 5 faktörün ağırlıklı toplamıdır: her faktörün değeri (0-100) kendi ağırlığıyla çarpılır ve toplanır. Örn. Severity %40 ağırlıkla en çok etkiyi yaratan faktördür — tek bir Critical bulgu bu faktörü tek başına maksimuma çıkarabilir." />
          </span>
          <span className="text-xs text-muted-foreground">
            5 faktörün ağırlıklı toplamı — her birinin payını aşağıda görebilirsiniz.
          </span>
        </div>
      </div>

      {score.gates && score.gates.length > 0 && (
        <section aria-label="Gate kararları" className="flex flex-col gap-2">
          <h3 className="text-sm font-medium">Gate kararları</h3>
          <ul className="flex flex-col gap-1.5">
            {score.gates.map((gate) => (
              <li key={gate.gate} className="flex items-center justify-between gap-3 text-sm">
                <span className="inline-flex items-center gap-1">
                  {GATE_LABELS[gate.gate] ?? gate.gate}
                  <InfoHint text={gate.reason} />
                </span>
                <span className={cn("rounded px-2 py-0.5 text-xs font-medium", gateBadgeClass(gate.result))}>
                  {GATE_RESULT_LABELS[gate.result] ?? gate.result}
                </span>
              </li>
            ))}
          </ul>
        </section>
      )}

      <dl className="flex flex-col gap-3">
        {FACTORS.map((factor) => {
          const value = score[factor.key];
          const proxy = PROXY_HINTS[factor.key];
          const isProxy = proxy !== undefined && score[proxy.source] === proxy.proxy;
          const contribution = Math.round((value * factor.weight) / 100);
          return (
            <div key={factor.key} className="flex flex-col gap-1">
              <div className="flex items-center justify-between text-sm">
                <dt className="inline-flex items-center gap-1 font-medium">
                  {factor.label}
                  {isProxy && <span className="rounded bg-muted px-1.5 py-0.5 text-[10px] font-normal text-muted-foreground">yaklaşık</span>}
                  <InfoHint text={isProxy ? proxy.hint : factor.hint} />
                </dt>
                <dd className="text-xs text-muted-foreground">
                  Değer <span className="font-medium text-foreground">{value}</span> × Ağırlık{" "}
                  <span className="font-medium text-foreground">%{factor.weight}</span> = Katkı{" "}
                  <span className="font-medium text-foreground">{contribution} puan</span>
                </dd>
              </div>
              <div className="h-2 w-full overflow-hidden rounded-full bg-muted">
                <div
                  className={cn("h-full rounded-full transition-all", barColorClass(value))}
                  style={{ width: `${Math.min(100, Math.max(0, value))}%` }}
                />
              </div>
            </div>
          );
        })}
      </dl>

      {score.categoryScores && (
        <section aria-label="Kategori skorları" className="flex flex-col gap-2 border-t pt-4">
          <h3 className="inline-flex items-center gap-1 text-sm font-medium">
            Kategori skorları
            <InfoHint text="Aynı 5 faktörlü model, yalnızca o kategorinin bulgularına uygulanır. Bulgusu olmayan kategori 0'dır." />
          </h3>
          <ul className="grid grid-cols-2 gap-x-6 gap-y-1 text-sm">
            {Object.entries(score.categoryScores)
              .sort((a, b) => b[1] - a[1])
              .map(([category, value]) => (
                <li key={category} className="flex items-center justify-between">
                  <span>{category}</span>
                  <span className="font-medium tabular-nums">{value}</span>
                </li>
              ))}
          </ul>
        </section>
      )}

      <div className="border-t pt-4 text-sm">
        <span className="inline-flex items-center gap-1 text-muted-foreground">
          Legacy Obsolescence Index:
          <InfoHint text="Projenin .NET sürümü/desen envanterine (EOL framework, WebForms, WCF, packages.config vb.) dayanan 0-100 arası ayrı bir modernizasyon-aciliyeti skoru. Genel risk skorundan bağımsızdır ve Legacy bulgusu hiç olmasa bile 0'ın üzerinde çıkabilir (nötr bir taban faktörü içerir)." />
        </span>{" "}
        <span className="font-medium">
          {score.legacyObsolescenceIndex} ({score.legacyObsolescenceCategory})
        </span>
      </div>
    </div>
  );
}
