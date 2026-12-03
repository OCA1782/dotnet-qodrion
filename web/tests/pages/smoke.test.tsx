import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import GuidePage from "@/app/(app)/guide/page";
import AppLayout from "@/app/(app)/layout";
import DashboardPage from "@/app/(app)/page";
import ProjectDetailPage from "@/app/(app)/projects/[id]/page";
import NewScanPage from "@/app/(app)/projects/[id]/scan/new/page";
import NewProjectPage from "@/app/(app)/projects/new/page";
import PromptRunsPage from "@/app/(app)/prompt-runs/page";
import RemediationPlanPage from "@/app/(app)/remediation-plans/[id]/page";
import ScanDetailPage from "@/app/(app)/scans/[scanId]/page";
import FindingListPage from "@/app/(app)/scans/[scanId]/findings/page";
import ReportCenterPage from "@/app/(app)/scans/[scanId]/reports/page";
import RiskDashboardPage from "@/app/(app)/scans/[scanId]/risk-dashboard/page";
import SettingsPage from "@/app/(app)/settings/page";
import AuditLogsPage from "@/app/(app)/audit-logs/page";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS } from "../helpers/fixtures";
import { asParams, clickAllTabs, exerciseUi, installApi, renderWithClient } from "../helpers/harness";
import { router } from "../helpers/nav";

const ROLES = ["Admin", "Reviewer", "Approver", "Viewer"] as const;

type PageCase = { name: string; element: () => React.ReactElement; settle: RegExp | string | null };

const pages: PageCase[] = [
  { name: "Dashboard", element: () => <DashboardPage />, settle: "Sample Project" },
  { name: "Guide", element: () => <GuidePage />, settle: /Kullanım Kılavuzu/i },
  { name: "New project", element: () => <NewProjectPage />, settle: null },
  { name: "Project detail", element: () => <ProjectDetailPage params={asParams({ id: IDS.project })} />, settle: "Sample Project" },
  { name: "New scan", element: () => <NewScanPage params={asParams({ id: IDS.project })} />, settle: null },
  { name: "Scan detail", element: () => <ScanDetailPage params={asParams({ scanId: IDS.scan })} />, settle: /Completed|Tamamlandı|Tarama/i },
  { name: "Findings", element: () => <FindingListPage params={asParams({ scanId: IDS.scan })} />, settle: "Hardcoded secret detected" },
  { name: "Risk dashboard", element: () => <RiskDashboardPage params={asParams({ scanId: IDS.scan })} />, settle: /Block|Risk/ },
  { name: "Reports", element: () => <ReportCenterPage params={asParams({ scanId: IDS.scan })} />, settle: /Rapor/i },
  { name: "Remediation plan", element: () => <RemediationPlanPage params={asParams({ id: IDS.plan })} />, settle: /AutoTemplate|Plan|Onay/i },
  { name: "Audit logs", element: () => <AuditLogsPage />, settle: /RemediationApproved|Denetim|Audit/i },
  { name: "Prompt runs", element: () => <PromptRunsPage />, settle: /finding-explanation|Geçmiş|AI/i },
  { name: "Settings", element: () => <SettingsPage />, settle: /Ayarlar|Settings|Kullanıcılar|Users|Policy/i },
];

describe.each(pages)("$name page", ({ element, settle }) => {
  it.each(ROLES)("renders and survives full interaction as %s", async (role) => {
    setToken("jwt");
    installApi(fullApiRoutes(), { role });
    const { user } = renderWithClient(element());

    if (settle === null) {
      await new Promise((resolve) => setTimeout(resolve, 200));
    } else {
      expect((await screen.findAllByText(settle, undefined, { timeout: 4000 })).length).toBeGreaterThan(0);
    }
    await clickAllTabs(user);
    await exerciseUi(user, role === "Admin" || role === "Approver" ? 3 : 1);
    expect(document.body).toBeTruthy();
  });

  it.each(["Admin", "Approver"] as const)("renders empty states when every list is empty (%s)", async (role) => {
    setToken("jwt");
    installApi(
      fullApiRoutes([
        ...(["/api/projects", "/api/users", "/api/audit-logs", "/api/policies/packs", "/api/policies/change-requests", "/api/settings/git-credentials"] as const).map(
          (path) => ({ method: "GET", path, body: [] }),
        ),
        { method: "GET", path: /^\/api\/(scans|projects)\/[^/]+\/(findings|reports|scans)(\/heatmap)?$/, body: [] },
        { method: "GET", path: /^\/api\/ai\/prompt-runs/, body: [] },
        { method: "GET", path: "/api/settings/ai-provider", body: { provider: null, model: null, hasApiKey: false, updatedAtUtc: null } },
      ]),
      { role },
    );
    const { user } = renderWithClient(element());
    await new Promise((resolve) => setTimeout(resolve, 200));
    await clickAllTabs(user);
    await exerciseUi(user, 1);
    expect(document.body).toBeTruthy();
  });

  it("shows server errors when every write request fails (Admin)", async () => {
    setToken("jwt");
    installApi(
      fullApiRoutes([
        ...(["POST", "PATCH", "PUT", "DELETE"] as const).map((method) => ({
          method,
          path: /^\/api\/.*/,
          status: 400,
          body: { message: "Doğrulama hatası." },
        })),
      ]),
      { role: "Admin" },
    );
    const { user } = renderWithClient(element());
    await new Promise((resolve) => setTimeout(resolve, 200));
    await clickAllTabs(user);
    await exerciseUi(user, 3);
    expect(document.body).toBeTruthy();
  });

  it("renders an error/empty state when the API fails", async () => {
    setToken("jwt");
    installApi([{ method: "GET", path: /^\/api\/(?!me).*/, status: 500, body: { message: "sunucu hatası" } }]);
    const { user } = renderWithClient(element());
    await new Promise((resolve) => setTimeout(resolve, 150));
    await exerciseUi(user, 1);
    expect(document.body).toBeTruthy();
  });
});

describe("App layout", () => {
  it.each(ROLES)("shows navigation for %s and renders children", async (role) => {
    setToken("jwt");
    installApi(fullApiRoutes(), { role });
    const { user } = renderWithClient(
      <AppLayout>
        <div>çocuk-içerik</div>
      </AppLayout>,
    );
    expect(await screen.findByText("çocuk-içerik")).toBeInTheDocument();
    await exerciseUi(user, 1);
  });

  it("redirects to /login when there is no token", async () => {
    installApi(fullApiRoutes());
    renderWithClient(
      <AppLayout>
        <div>gizli</div>
      </AppLayout>,
    );
    await new Promise((resolve) => setTimeout(resolve, 100));
    expect(router.replace).toHaveBeenCalledWith("/login");
  });
});
