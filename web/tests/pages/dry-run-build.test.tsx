import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import RemediationPlanPage from "@/app/(app)/remediation-plans/[id]/page";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS, patchRun } from "../helpers/fixtures";
import { asParams, installApi, renderWithClient } from "../helpers/harness";

function setup(run: ReturnType<typeof patchRun>) {
  setToken("jwt");
  installApi(
    fullApiRoutes([
      { method: "GET", path: /\/validation-result$/, body: run },
      { method: "GET", path: new RegExp(`^/api/patch-runs/[^/]+$`), body: run }, // sayfa ayrıntıyı id ile çeker
    ]),
    { role: "Approver" },
  );
  return renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);
}

describe("Dry-run build doğrulaması ve yerel dal önerisi (QODR-0175)", () => {
  it("shows the build result and the local-branch suggestion for a successful dry-run", async () => {
    setup(patchRun({ buildOutcome: "Passed", branchSuggestion: "git checkout -b qodrion/fix-abcd1234\ngit apply qodrion-abcd1234.patch" }));

    expect(await screen.findByRole("status", { name: "Build doğrulaması" })).toHaveTextContent("build ve testler başarılı");
    const suggestion = screen.getByRole("region", { name: "Yerel dal önerisi" });
    expect(suggestion).toHaveTextContent("git checkout -b qodrion/fix-abcd1234");
    expect(suggestion).toHaveTextContent("git apply qodrion-abcd1234.patch");
  });

  it("explains that a NotRun build means only syntax was verified", async () => {
    setup(patchRun({ buildOutcome: "NotRun", branchSuggestion: null }));

    expect(await screen.findByRole("status", { name: "Build doğrulaması" })).toHaveTextContent("yalnızca söz dizimi denetlendi");
    expect(screen.queryByRole("region", { name: "Yerel dal önerisi" })).not.toBeInTheDocument();
  });

  it("shows a build failure with the diagnostics and NO branch suggestion", async () => {
    setup(patchRun({ status: "DryRunFailed", buildOutcome: "BuildFailed", validationDiagnostics: "error CS0103: 'Environment' does not exist", diffText: null, branchSuggestion: null }));

    expect(await screen.findByRole("status", { name: "Build doğrulaması" })).toHaveTextContent("derleme başarısız");
    expect(screen.getByText(/CS0103/)).toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Yerel dal önerisi" })).not.toBeInTheDocument();
  });

  it("renders nothing about the build for older runs without a build outcome", async () => {
    setup(patchRun({ buildOutcome: null, branchSuggestion: null }));

    await screen.findByText("DryRunSucceeded");
    expect(screen.queryByRole("status", { name: "Build doğrulaması" })).not.toBeInTheDocument();
  });
});
