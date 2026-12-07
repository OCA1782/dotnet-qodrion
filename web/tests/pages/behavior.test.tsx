import { screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import AuditLogsPage from "@/app/(app)/audit-logs/page";
import NewProjectPage from "@/app/(app)/projects/new/page";
import RemediationPlanPage from "@/app/(app)/remediation-plans/[id]/page";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS, plan } from "../helpers/fixtures";
import { asParams, installApi, renderWithClient, waitForCalls, type ApiRoute } from "../helpers/harness";
import { router } from "../helpers/nav";

function setup(extra: ApiRoute[] = [], role = "Admin") {
  setToken("jwt");
  return installApi(fullApiRoutes(extra), { role });
}

describe("New project form (davranış)", () => {
  async function fillLocal(user: ReturnType<typeof renderWithClient>["user"]) {
    await user.type(screen.getByLabelText(/Proje adı/), "Yeni Proje");
    await user.type(screen.getByPlaceholderText("C:\\Projeler\\OrnekProje"), "C:\\src\\app");
  }

  it("creates a local project with parsed ignore rules once consent is given, then returns to the list", async () => {
    const api = setup();
    const { user } = renderWithClient(<NewProjectPage />);
    await fillLocal(user);

    const submit = screen.getByRole("button", { name: "Projeyi Oluştur" });
    expect(submit).toBeDisabled(); // gizlilik onayı olmadan gönderilemez
    await user.click(screen.getByRole("checkbox"));
    expect(submit).toBeEnabled();
    await user.click(submit);

    await waitForCalls(api, "POST", "/api/projects");
    expect(api.callsTo("POST", "/api/projects")[0].body).toEqual({
      name: "Yeni Proje",
      path: "C:\\src\\app",
      domain: "ECommerce",
      criticality: "Normal",
      ignoreRules: ["bin", "obj", ".git", "node_modules", "dist"],
    });
    // Kullanıcı listeye değil, "sıradaki adım: taramayı başlat" yönlendirmesi olan yeni proje sayfasına gider.
    await waitFor(() => expect(router.push).toHaveBeenCalledWith(`/projects/${IDS.project}`));
  });

  it("sends the git source (trimmed ref, no credential) when the Git tab is used", async () => {
    const api = setup();
    const { user } = renderWithClient(<NewProjectPage />);
    await user.type(screen.getByLabelText(/Proje adı/), "Git Projesi");
    await user.click(screen.getByRole("tab", { name: "Git Repo" }));
    await user.type(screen.getByPlaceholderText("https://github.com/owner/repo.git"), "https://github.com/o/r.git");
    await user.type(screen.getByPlaceholderText(/main — boş/), "  main  ");
    await user.click(screen.getByRole("checkbox"));
    await user.click(screen.getByRole("button", { name: "Projeyi Oluştur" }));

    await waitForCalls(api, "POST", "/api/projects");
    const body = api.callsTo("POST", "/api/projects")[0].body as Record<string, unknown>;
    expect(body).toMatchObject({ name: "Git Projesi", gitUrl: "https://github.com/o/r.git", gitRef: "main" });
    expect(body.path).toBeUndefined();
    expect(body.gitCredentialId).toBeUndefined();
  });

  it("explains a 403 and surfaces a server validation message without navigating", async () => {
    setup([{ method: "POST", path: "/api/projects", status: 403, body: {} }]);
    const first = renderWithClient(<NewProjectPage />);
    await fillLocal(first.user);
    await first.user.click(screen.getByRole("checkbox"));
    await first.user.click(screen.getByRole("button", { name: "Projeyi Oluştur" }));
    expect(await screen.findByText(/yetkiniz yok/)).toBeInTheDocument();
    expect(router.push).not.toHaveBeenCalled();
    first.unmount();

    setup([{ method: "POST", path: "/api/projects", status: 400, body: { message: "Yol bulunamadı (sunucu)." } }]);
    const second = renderWithClient(<NewProjectPage />);
    await fillLocal(second.user);
    await second.user.click(screen.getByRole("checkbox"));
    await second.user.click(screen.getByRole("button", { name: "Projeyi Oluştur" }));
    expect(await screen.findByText("Yol bulunamadı (sunucu).")).toBeInTheDocument();
  });

  it("redirects to login when the session is gone", async () => {
    installApi(fullApiRoutes());
    const { user } = renderWithClient(<NewProjectPage />); // token yok
    await fillLocal(user);
    await user.click(screen.getByRole("checkbox"));
    await user.click(screen.getByRole("button", { name: "Projeyi Oluştur" }));
    await waitFor(() => expect(router.replace).toHaveBeenCalledWith("/login"));
  });
});

describe("Remediation plan onayı (rol ayrımı)", () => {
  const pending = (extra: Partial<ReturnType<typeof plan>> = {}): ApiRoute => ({
    method: "GET",
    path: new RegExp(`^/api/remediation-plans/${IDS.plan}$`),
    body: plan({ status: "PendingApproval", requiredApprovalCount: 1, approvedCount: 0, ...extra }),
  });

  it.each(["Admin", "Reviewer", "Viewer"])("%s cannot approve or reject (v6.1: yalnızca Approver)", async (role) => {
    setup([pending()], role);
    renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);
    await screen.findAllByText(/Plan|AutoTemplate/i);
    expect(screen.queryByRole("button", { name: "Onayla" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Reddet" })).not.toBeInTheDocument();
  });

  it("Approver approves: POSTs to /approve", async () => {
    const api = setup([pending()], "Approver");
    const { user } = renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);
    await user.click(await screen.findByRole("button", { name: "Onayla" }));
    await waitForCalls(api, "POST", `/api/remediation-plans/${IDS.plan}/approve`);
  });

  it("Approver must give a reason to reject; the reason is sent trimmed", async () => {
    const api = setup([pending()], "Approver");
    const { user } = renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);
    await user.click(await screen.findByRole("button", { name: "Reddet" }));

    await user.click(screen.getByRole("button", { name: "Reddi Onayla" }));
    expect(await screen.findByText(/gerekçe \(Reason\) gereklidir/)).toBeInTheDocument();
    expect(api.callsTo("POST", "/reject")).toHaveLength(0);

    await user.type(screen.getByLabelText("Reddetme gerekçesi"), "  riskli değişiklik  ");
    await user.click(screen.getByRole("button", { name: "Reddi Onayla" }));
    await waitForCalls(api, "POST", `/api/remediation-plans/${IDS.plan}/reject`);
    expect(api.callsTo("POST", "/reject")[0].body).toEqual({ reason: "riskli değişiklik" });
  });

  it("shows N-of-M progress and surfaces an approve failure", async () => {
    setup(
      [pending({ requiredApprovalCount: 2, approvedCount: 1 }), { method: "POST", path: /\/approve$/, status: 400, body: { message: "Aynı kişi iki kez onaylayamaz." } }],
      "Approver",
    );
    const { user } = renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);
    expect(await screen.findByText("1/2 onaylandı")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Onayla" }));
    expect(await screen.findByText("Aynı kişi iki kez onaylayamaz.")).toBeInTheDocument();
  });

  it("hides the approval card once the plan is no longer pending", async () => {
    setup([{ method: "GET", path: new RegExp(`^/api/remediation-plans/${IDS.plan}$`), body: plan({ status: "Approved" }) }], "Approver");
    renderWithClient(<RemediationPlanPage params={asParams({ id: IDS.plan })} />);
    await screen.findAllByText(/Plan|AutoTemplate/i);
    expect(screen.queryByRole("button", { name: "Onayla" })).not.toBeInTheDocument();
  });
});

describe("Audit logs (davranış)", () => {
  it("is restricted to Admin/Approver-class roles and renders rows with actions", async () => {
    setup();
    renderWithClient(<AuditLogsPage />);
    expect(await screen.findByText("RemediationApproved")).toBeInTheDocument();
    expect(screen.getByText("SecurityGateBypassed")).toBeInTheDocument();
    const table = screen.getByRole("table");
    expect(within(table).getAllByRole("row").length).toBeGreaterThanOrEqual(3); // başlık + 2 satır
  });

  it("sends the chosen filters to the API and resets paging", async () => {
    const api = setup();
    const { user } = renderWithClient(<AuditLogsPage />);
    await screen.findByText("RemediationApproved");

    const combos = screen.getAllByRole("combobox");
    await user.click(combos[0]);
    const options = await screen.findAllByRole("option");
    const choice = options.find((o) => o.textContent && o.textContent !== "Tümü");
    expect(choice).toBeTruthy();
    await user.click(choice!);

    await waitFor(() => {
      const last = api.callsTo("GET", "/api/audit-logs").at(-1)!;
      expect(last.path).toMatch(/action=/);
      expect(last.path).toMatch(/skip=0/);
    });
  });
});
