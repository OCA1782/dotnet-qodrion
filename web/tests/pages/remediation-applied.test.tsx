import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import RemediationPlanPage from "@/app/(app)/remediation-plans/[id]/page";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS, plan } from "../helpers/fixtures";
import { asParams, installApi, renderWithClient, waitForCalls, type ApiRoute } from "../helpers/harness";

const PLAN_PATH = new RegExp(`^/api/remediation-plans/${IDS.plan}$`);

function setup(extra: ApiRoute[], role = "Admin") {
  setToken("jwt");
  return installApi(fullApiRoutes(extra), { role });
}

describe("Geliştirici uyguladı kaydı", () => {
  it("is not offered before approval", async () => {
    setup([{ method: "GET", path: PLAN_PATH, body: plan({ status: "PendingApproval" }) }]);
    renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);

    expect(await screen.findByText("Remediation Planı")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Uyguladım, kaydet" })).not.toBeInTheDocument();
  });

  it("requires a commit reference, then sends commit/branch/note to the API", async () => {
    const api = setup([
      { method: "GET", path: PLAN_PATH, body: plan({ status: "Approved" }) },
      { method: "POST", path: /\/mark-applied$/, body: plan({ status: "Approved" }) },
    ]);
    const { user } = renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);

    const commit = await screen.findByLabelText(/Commit hash veya PR bağlantısı/);
    await user.type(screen.getByLabelText(/Dal \(opsiyonel\)/), "fix/sql");
    await user.type(screen.getByLabelText(/Not \(opsiyonel\)/), "elle uygulandı");
    // Boş commit alanı tarayıcı doğrulamasıyla (required) engellenir; gönderim yapılmaz.
    await user.click(screen.getByRole("button", { name: "Uyguladım, kaydet" }));
    expect(api.callsTo("POST", "/mark-applied")).toHaveLength(0);

    await user.type(commit, "a1b2c3d");
    await user.click(screen.getByRole("button", { name: "Uyguladım, kaydet" }));

    await waitForCalls(api, "POST", `/api/remediation-plans/${IDS.plan}/mark-applied`);
    expect(api.callsTo("POST", "/mark-applied")[0].body).toMatchObject({
      commitRef: "a1b2c3d",
      branch: "fix/sql",
      note: "elle uygulandı",
    });
  });

  it("shows who/when/which commit once applied, and no longer offers the form", async () => {
    setup([
      {
        method: "GET",
        path: PLAN_PATH,
        body: plan({
          status: "Approved",
          appliedAtUtc: "2026-12-08T09:30:00Z",
          appliedCommitRef: "a1b2c3d",
          appliedBranch: "fix/sql",
          appliedNote: "Elle uygulandı",
        }),
      },
    ]);
    renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);

    expect(await screen.findByText("Geliştirici uyguladı")).toBeInTheDocument();
    expect(screen.getByText("a1b2c3d")).toBeInTheDocument();
    expect(screen.getByText("fix/sql")).toBeInTheDocument();
    expect(screen.getByText(/Elle uygulandı/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Uyguladım, kaydet" })).not.toBeInTheDocument();
  });

  it("shows the server's reason when the application record is rejected (409)", async () => {
    setup([
      { method: "GET", path: PLAN_PATH, body: plan({ status: "Approved" }) },
      { method: "POST", path: /\/mark-applied$/, status: 409, body: { message: "Bu plan için uygulama zaten bildirilmiş." } },
    ]);
    const { user } = renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);

    await user.type(await screen.findByLabelText(/Commit hash veya PR bağlantısı/), "abc");
    await user.click(screen.getByRole("button", { name: "Uyguladım, kaydet" }));

    expect(await screen.findByText("Bu plan için uygulama zaten bildirilmiş.")).toBeInTheDocument();
  });
});
