import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { BuildTestSummary, RiskFactorGrid } from "@/components/scans/risk-factor-grid";
import type { BuildTestResultResponse } from "@/lib/api";
import { riskScore } from "../helpers/fixtures";

const GATES = [
  { gate: "BuildTest", result: "Block", reason: "Build başarısız (3 hata)." },
  { gate: "Security", result: "Pass", reason: "Critical güvenlik bulgusu yok." },
  { gate: "Policy", result: "NotEvaluated", reason: "—" },
  { gate: "ReleaseRisk", result: "Warn", reason: "Risk skoru 45 ≥ Warn eşiği 40." },
  { gate: "PostRemediation", result: "Pass", reason: "Düzeltilmiş bulgu yeniden çıkmadı." },
];

describe("QODR-0173: risk panel — gates, category scores, signal sources", () => {
  it("lists the five gates with their Turkish labels and results", () => {
    render(<RiskFactorGrid score={riskScore({ gates: GATES })} />);

    const region = screen.getByRole("region", { name: "Gate kararları" });
    const rows = within(region).getAllByRole("listitem");
    expect(rows.map((r) => r.textContent?.replace(/\s+/g, " ").trim())).toEqual([
      "Build/TestEngel",
      "GüvenlikGeçti",
      "PolitikaDeğerlendirilmedi",
      "Yayın RiskiUyarı",
      "Düzeltme SonrasıGeçti",
    ]);
  });

  it("renders no gate section for legacy scores that have no gate data", () => {
    render(<RiskFactorGrid score={riskScore({ gates: null })} />);
    expect(screen.queryByRole("region", { name: "Gate kararları" })).not.toBeInTheDocument();
  });

  it("shows category scores sorted by score, highest first", () => {
    render(<RiskFactorGrid score={riskScore({ categoryScores: { Test: 0, Security: 72, Maintainability: 24 } })} />);

    const rows = within(screen.getByRole("region", { name: "Kategori skorları" })).getAllByRole("listitem");
    expect(rows.map((r) => r.textContent)).toEqual(["Security72", "Maintainability24", "Test0"]);
  });

  it("marks Blast Radius and Test Coverage Risk as approximations only when they come from the legacy proxies", () => {
    const { rerender } = render(<RiskFactorGrid score={riskScore({ blastRadiusSource: "FileProxy", testCoverageRiskSource: "RuleProxy" })} />);
    expect(screen.getAllByText("yaklaşık")).toHaveLength(2);

    rerender(<RiskFactorGrid score={riskScore({ blastRadiusSource: "DependencyGraph", testCoverageRiskSource: "Coverage" })} />);
    expect(screen.queryByText("yaklaşık")).not.toBeInTheDocument();

    rerender(<RiskFactorGrid score={riskScore({ blastRadiusSource: "DependencyGraph", testCoverageRiskSource: "RuleProxy" })} />);
    expect(screen.getAllByText("yaklaşık")).toHaveLength(1);
  });
});

describe("QODR-0173: BuildTestSummary", () => {
  const base: BuildTestResultResponse = {
    outcome: "Passed",
    buildErrors: 0,
    buildWarnings: 1,
    testsTotal: 10,
    testsPassed: 9,
    testsFailed: 1,
    testsSkipped: 0,
    lineCoveragePercent: 81.5,
    reason: null,
    outputTail: null,
  };

  it("shows outcome, test counts and measured coverage", () => {
    render(<BuildTestSummary result={base} />);

    const group = screen.getByRole("group", { name: "Build/Test sonucu" });
    expect(within(group).getByText("Build/Test: Başarılı")).toBeInTheDocument();
    expect(within(group).getByText("Test: 9/10 geçti, 1 başarısız, 0 atlandı")).toBeInTheDocument();
    expect(within(group).getByText("Satır kapsamı: %81.5")).toBeInTheDocument();
  });

  it("explains why validation could not run, without inventing test counts", () => {
    render(
      <BuildTestSummary
        result={{ ...base, outcome: "NotRun", testsTotal: null, lineCoveragePercent: null, reason: "Build/Test bu Worker'da operatör tarafından etkinleştirilmemiş." }}
      />,
    );

    expect(screen.getByText("Build/Test: Çalıştırılamadı")).toBeInTheDocument();
    expect(screen.getByText(/operatör tarafından etkinleştirilmemiş/)).toBeInTheDocument();
    expect(screen.queryByText(/geçti,/)).not.toBeInTheDocument();
    expect(screen.queryByText(/Satır kapsamı/)).not.toBeInTheDocument();
  });

  it.each([
    ["BuildFailed", "Build başarısız"],
    ["TestsFailed", "Testler başarısız"],
    ["TimedOut", "Zaman aşımı"],
    ["Mystery", "Mystery"],
  ])("labels outcome %s as '%s'", (outcome, label) => {
    render(<BuildTestSummary result={{ ...base, outcome }} />);
    expect(screen.getByText(`Build/Test: ${label}`)).toBeInTheDocument();
  });
});
