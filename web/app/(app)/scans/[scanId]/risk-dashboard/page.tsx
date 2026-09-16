"use client";

import { use } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { GateBadge } from "@/components/scans/gate-badge";
import { RiskFactorGrid } from "@/components/scans/risk-factor-grid";
import { cn } from "@/lib/utils";
import { useScanRiskScore } from "@/lib/queries/use-project-scans";
import { useScanFindingsHeatmap } from "@/lib/queries/use-findings";
import type { FindingsHeatmapCell } from "@/lib/api";

const CATEGORIES = [
  "Architecture",
  "Security",
  "ConfigDependency",
  "Maintainability",
  "Test",
  "DockerCi",
  "Legacy",
];
const SEVERITIES = ["Critical", "High", "Medium", "Low"] as const;

const SEVERITY_CELL_CLASSNAME: Record<(typeof SEVERITIES)[number], (count: number) => string> = {
  Critical: (count) =>
    count === 0
      ? "bg-muted/30 text-muted-foreground"
      : count <= 2
        ? "bg-red-100 text-red-800 dark:bg-red-950 dark:text-red-300"
        : "bg-red-300 text-red-900 dark:bg-red-900 dark:text-red-100",
  High: (count) =>
    count === 0
      ? "bg-muted/30 text-muted-foreground"
      : count <= 2
        ? "bg-orange-100 text-orange-800 dark:bg-orange-950 dark:text-orange-300"
        : "bg-orange-300 text-orange-900 dark:bg-orange-900 dark:text-orange-100",
  Medium: (count) =>
    count === 0
      ? "bg-muted/30 text-muted-foreground"
      : count <= 2
        ? "bg-amber-100 text-amber-800 dark:bg-amber-950 dark:text-amber-300"
        : "bg-amber-300 text-amber-900 dark:bg-amber-900 dark:text-amber-100",
  Low: (count) =>
    count === 0
      ? "bg-muted/30 text-muted-foreground"
      : "bg-slate-100 text-slate-800 dark:bg-slate-800 dark:text-slate-300",
};

function buildHeatmap(cells: FindingsHeatmapCell[]) {
  const grid = new Map<string, Record<string, number>>();
  for (const category of CATEGORIES) {
    grid.set(category, { Critical: 0, High: 0, Medium: 0, Low: 0 });
  }
  for (const cell of cells) {
    const row = grid.get(cell.category);
    if (row && cell.severity in row) {
      row[cell.severity] += cell.count;
    }
  }
  return grid;
}

export default function RiskDashboardPage({ params }: { params: Promise<{ scanId: string }> }) {
  const { scanId } = use(params);
  const riskScoreQuery = useScanRiskScore(scanId, true);
  const heatmapQuery = useScanFindingsHeatmap(scanId);

  const cells = heatmapQuery.data?.ok ? (heatmapQuery.data.data ?? []) : [];
  const heatmap = buildHeatmap(cells);

  return (
    <div className="mx-auto max-w-4xl">
      <h1 className="mb-6 text-2xl font-semibold">Risk Dashboard</h1>

      {riskScoreQuery.isLoading && <Skeleton className="h-40 w-full" />}

      {riskScoreQuery.data && !riskScoreQuery.data.ok && (
        <Alert variant="destructive">
          <AlertDescription>{riskScoreQuery.data.message ?? "Risk skoru yüklenemedi."}</AlertDescription>
        </Alert>
      )}

      {riskScoreQuery.data?.ok && riskScoreQuery.data.data && (
        <Card className="mb-4">
          <CardHeader>
            <div className="flex items-center justify-between">
              <CardTitle>Risk Skoru</CardTitle>
              <GateBadge
                gateResult={riskScoreQuery.data.data.gateResult}
                overallScore={riskScoreQuery.data.data.overallScore}
              />
            </div>
          </CardHeader>
          <CardContent>
            <RiskFactorGrid score={riskScoreQuery.data.data} />
          </CardContent>
        </Card>
      )}

      <Card>
        <CardHeader>
          <CardTitle>Kategori × Severity Heatmap</CardTitle>
        </CardHeader>
        <CardContent>
          {heatmapQuery.isLoading && <Skeleton className="h-64 w-full" />}

          {!heatmapQuery.isLoading && (
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead>
                  <tr>
                    <th className="p-2 text-left font-medium text-muted-foreground">Category</th>
                    {SEVERITIES.map((severity) => (
                      <th key={severity} className="p-2 text-center font-medium text-muted-foreground">
                        {severity}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {CATEGORIES.map((category) => {
                    const row = heatmap.get(category)!;
                    return (
                      <tr key={category}>
                        <td className="p-2 font-medium">{category}</td>
                        {SEVERITIES.map((severity) => (
                          <td key={severity} className="p-1 text-center">
                            <div
                              className={cn(
                                "rounded-md py-2 font-medium",
                                SEVERITY_CELL_CLASSNAME[severity](row[severity]),
                              )}
                            >
                              {row[severity]}
                            </div>
                          </td>
                        ))}
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}
        </CardContent>
      </Card>
    </div>
  );
}
