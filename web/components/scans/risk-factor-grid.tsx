import type { RiskScoreResponse } from "@/lib/api";
import { InfoHint } from "@/components/ui/info-hint";

export function RiskFactorGrid({ score }: { score: RiskScoreResponse }) {
  return (
    <>
      <p className="text-xs text-muted-foreground">
        Genel risk skoru (0-100), aşağıdaki 5 faktörün ağırlıklı ortalamasıdır: Severity %40 +
        Business Criticality %20 + Blast Radius %20 + Test Coverage Risk %10 + Confidence %10.
      </p>
      <dl className="grid grid-cols-2 gap-3 text-sm sm:grid-cols-3">
        <Factor
          label="Severity"
          value={score.severityFactor}
          hint="Bulgular arasındaki en yüksek önem derecesine göre belirlenir (Critical=100, High=70, Medium=40, Low=10). Tek bir Critical bulgu bile bu faktörü maksimuma çıkarır — çok sayıda düşük önemli bulgu arasında sulandırılmaz."
        />
        <Factor
          label="Business Criticality"
          value={score.businessCriticalityFactor}
          hint="Projenin 'Kritiklik' ayarından gelir (Low=25, Normal=50, High=75, Critical=100). Projeler ekranından veya proje ayarlarından değiştirilebilir."
        />
        <Factor
          label="Blast Radius"
          value={score.blastRadiusFactor}
          hint="Tek bir dosyada biriken en yüksek bulgu sayısına dayanan bir yaklaşıklıktır (bulgu sayısı × 20, en fazla 100) — aynı dosyada çok sayıda sorun, daha geniş bir 'patlama yarıçapı' anlamına gelir."
        />
        <Factor
          label="Test Coverage Risk"
          value={score.testCoverageRiskFactor}
          hint="İkili bir sinyaldir: taramada herhangi bir QD-DOTNET-TEST-* bulgusu (eksik test projesi, coverage aracı yok, vb.) varsa 100, yoksa 0."
        />
        <Factor
          label="Confidence"
          value={score.confidenceFactor}
          hint="Bulguların ortalama güven derecesidir (High=100, Medium=60, Low=20). Düşük değer, bulguların bir kısmının yanlış pozitif olma ihtimalinin daha yüksek olduğu anlamına gelir."
        />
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
    </>
  );
}

function Factor({ label, value, hint }: { label: string; value: number; hint: string }) {
  return (
    <div>
      <dt className="inline-flex items-center gap-1 text-muted-foreground">
        {label}
        <InfoHint text={hint} />
      </dt>
      <dd className="font-medium">{value}</dd>
    </div>
  );
}
