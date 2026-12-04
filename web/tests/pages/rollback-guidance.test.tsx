import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import RemediationPlanPage from "@/app/(app)/remediation-plans/[id]/page";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS, patchRun } from "../helpers/fixtures";
import { asParams, installApi, renderWithClient, waitForCalls, type ApiRoute } from "../helpers/harness";

function setup(extra: ApiRoute[] = []) {
  setToken("jwt");
  // Sayfa, son dry-run'ı /validation-result'tan (id'li PatchRun) bulur.
  const latest: ApiRoute = { method: "GET", path: /\/validation-result$/, body: patchRun() };
  return installApi(fullApiRoutes([latest, ...extra]), { role: "Approver" });
}

describe("Rollback rehberi (QODR-0172)", () => {
  it("is NOT shown statically: the guidance is fetched on click so the API can audit RollbackGuidanceShown", async () => {
    const api = setup([
      {
        method: "POST",
        path: new RegExp(`^/api/patch-runs/${IDS.patchRun}/rollback-guidance$`),
        body: { patchRunId: IDS.patchRun, autoRevert: false, steps: ["Adım bir: git apply -R <diff-dosyası>", "Adım iki: git branch -D <branch-adı>"] },
      },
    ]);
    const { user } = renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);

    const button = await screen.findByRole("button", { name: "Geri alma rehberini göster" });
    expect(screen.queryByText(/git apply -R/)).not.toBeInTheDocument();
    expect(api.callsTo("POST", "/rollback-guidance")).toHaveLength(0);

    await user.click(button);

    await waitForCalls(api, "POST", `/api/patch-runs/${IDS.patchRun}/rollback-guidance`);
    expect(await screen.findByText(/otomatik geri alma yoktur/)).toBeInTheDocument();
    expect(screen.getByText(/Adım bir: git apply -R/)).toBeInTheDocument();
    expect(screen.getByText(/Adım iki: git branch -D/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Geri alma rehberini göster" })).not.toBeInTheDocument();
  });

  it("shows the server's reason when the guidance is not available (409)", async () => {
    setup([
      {
        method: "POST",
        path: /\/rollback-guidance$/,
        status: 409,
        body: { message: "Geri alma rehberi yalnızca başarılı bir dry-run (diff üretilmiş) için gösterilir." },
      },
    ]);
    const { user } = renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);

    await user.click(await screen.findByRole("button", { name: "Geri alma rehberini göster" }));

    expect(await screen.findByText(/yalnızca başarılı bir dry-run/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Geri alma rehberini göster" })).toBeInTheDocument(); // yeniden denenebilir
  });
});
