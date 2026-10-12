import type { RiskScoreResponse } from "@/lib/api";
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
    hint: "Tek bir dosyada biriken en yüksek bulgu sayısına dayanan bir yaklaşıklıktır (bulgu sayısı × 20, en fazla 100) — aynı dosyada çok sayıda sorun, daha geniş bir 'patlama yarıçapı' anlamına gelir.",
  },
  {
    key: "testCoverageRiskFactor",
    label: "Test Coverage Risk",
    weight: 10,
    hint: "İkili bir sinyaldir: taramada herhangi bir QD-DOTNET-TEST-* bulgusu (eksik test projesi, coverage aracı yok, vb.) varsa 100, yoksa 0.",
  },
  {
    key: "confidenceFactor",
    label: "Confidence",
    weight: 10,
    hint: "Bulguların ortalama güven derecesidir (High=100, Medium=60, Low=20). Düşük değer, bulguların bir kısmının yanlış pozitif olma ihtimalinin daha yüksek olduğu anlamına gelir.",
  },
];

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

      <dl className="flex flex-col gap-3">
        {FACTORS.map((factor) => {
          const value = score[factor.key];
          const contribution = Math.round((value * factor.weight) / 100);
          return (
            <div key={factor.key} className="flex flex-col gap-1">
              <div className="flex items-center justify-between text-sm">
                <dt className="inline-flex items-center gap-1 font-medium">
                  {factor.label}
                  <InfoHint text={factor.hint} />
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
