import type { RiskScoreResponse } from "@/lib/api";

export function RiskFactorGrid({ score }: { score: RiskScoreResponse }) {
  return (
    <>
      <dl className="grid grid-cols-2 gap-3 text-sm sm:grid-cols-3">
        <Factor label="Severity" value={score.severityFactor} />
        <Factor label="Business Criticality" value={score.businessCriticalityFactor} />
        <Factor label="Blast Radius" value={score.blastRadiusFactor} />
        <Factor label="Test Coverage Risk" value={score.testCoverageRiskFactor} />
        <Factor label="Confidence" value={score.confidenceFactor} />
      </dl>

      <div className="border-t pt-4 text-sm">
        <span className="text-muted-foreground">Legacy Obsolescence Index: </span>
        <span className="font-medium">
          {score.legacyObsolescenceIndex} ({score.legacyObsolescenceCategory})
        </span>
      </div>
    </>
  );
}

function Factor({ label, value }: { label: string; value: number }) {
  return (
    <div>
      <dt className="text-muted-foreground">{label}</dt>
      <dd className="font-medium">{value}</dd>
    </div>
  );
}
