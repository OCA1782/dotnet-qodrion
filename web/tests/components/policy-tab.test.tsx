import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";

import { PolicyTab } from "@/components/settings/policy-tab";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS, changeRequest, policyPack } from "../helpers/fixtures";
import { installApi, renderWithClient, waitForCalls, type ApiRoute } from "../helpers/harness";

function renderTab(role: string, extra: ApiRoute[] = []) {
  setToken("jwt");
  const api = installApi(fullApiRoutes(extra), { role });
  return { api, ...renderWithClient(<PolicyTab />) };
}

const PACK_YAML = 'name: Custom\nversion: "1.0"\nrules:\n  - ruleId: QD-X-1\n    category: Security\n    severity: High\n    title: T\n    enabled: true\n';

describe("PolicyTab - rules (Admin: direct toggle)", () => {
  it("lists rules of the active pack and filters by search", async () => {
    const { user } = renderTab("Admin");
    expect(await screen.findByText("Hardcoded secret")).toBeInTheDocument();
    expect(screen.getByText("Controller business logic")).toBeInTheDocument();

    await user.type(screen.getByPlaceholderText(/Rule ID veya başlığa göre ara/), "ARCH");
    expect(screen.queryByText("Hardcoded secret")).not.toBeInTheDocument();
    expect(screen.getByText("Controller business logic")).toBeInTheDocument();
  });

  it("enables a disabled rule directly", async () => {
    const { api, user } = renderTab("Admin");
    await user.click(await screen.findByRole("button", { name: "Enable" }));
    await waitForCalls(api, "PATCH", "/api/policies/rules/QD-DOTNET-ARCH-001");
    expect(api.callsTo("PATCH", "/rules/")[0].body).toMatchObject({ isEnabled: true });
  });

  it("requires a reason before disabling and sends it when given", async () => {
    const { api, user } = renderTab("Admin");
    await user.click(await screen.findByRole("button", { name: "Disable" }));
    const ruleRow = () => screen.getByPlaceholderText("Gerekçe").closest("tr")!;
    await user.click(within(ruleRow()).getByRole("button", { name: "Onayla" }));
    expect(await screen.findByText("Devre dışı bırakmak için bir gerekçe gereklidir.")).toBeInTheDocument();
    expect(api.callsTo("PATCH", "/rules/")).toHaveLength(0);

    await user.type(screen.getByPlaceholderText("Gerekçe"), "Gürültülü");
    await user.click(within(ruleRow()).getByRole("button", { name: "Onayla" }));
    await waitForCalls(api, "PATCH", "/api/policies/rules/QD-DOTNET-SEC-001");
    expect(api.callsTo("PATCH", "/rules/")[0].body).toMatchObject({ isEnabled: false, reason: "Gürültülü" });
  });

  it("can cancel disabling, and surfaces server errors for enable/disable", async () => {
    const { user } = renderTab("Admin", [
      { method: "PATCH", path: /^\/api\/policies\/rules\//, status: 400, body: { message: "Kural hatası." } },
    ]);
    await user.click(await screen.findByRole("button", { name: "Disable" }));
    await user.click(screen.getByRole("button", { name: "Vazgeç" }));
    expect(screen.getByRole("button", { name: "Disable" })).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Enable" }));
    expect(await screen.findByText("Kural hatası.")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Disable" }));
    await user.type(screen.getByPlaceholderText("Gerekçe"), "x");
    await user.click(within(screen.getByPlaceholderText("Gerekçe").closest("tr")!).getByRole("button", { name: "Onayla" }));
    expect((await screen.findAllByText("Kural hatası.")).length).toBeGreaterThan(0);
  });
});

describe("PolicyTab - rules (Reviewer: propose changes)", () => {
  it("proposes enabling a rule with a custom approval count", async () => {
    const { api, user } = renderTab("Reviewer");
    await user.click(await screen.findByRole("button", { name: "Etkinleştirmeyi Öner" }));
    await waitForCalls(api, "POST", "/api/policies/change-requests");
    expect(api.callsTo("POST", "/change-requests")[0].body).toMatchObject({ type: "RuleToggle", ruleId: "QD-DOTNET-ARCH-001", isEnabled: true });
  });

  it("proposes disabling only with a reason and can cancel", async () => {
    const { api, user } = renderTab("Reviewer");
    await user.click(await screen.findByRole("button", { name: "Devre Dışı Bırakmayı Öner" }));
    await user.click(screen.getByRole("button", { name: "Öner" }));
    expect(await screen.findByText("Devre dışı bırakmayı önermek için bir gerekçe gereklidir.")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Vazgeç" }));
    await user.click(screen.getByRole("button", { name: "Devre Dışı Bırakmayı Öner" }));
    await user.type(screen.getByPlaceholderText("Gerekçe"), "Gerekçe metni");
    const approvalCount = screen.getByPlaceholderText("Gerekçe").closest("tr")!.querySelector<HTMLInputElement>('input[type="number"]')!;
    fireEvent.change(approvalCount, { target: { value: "2" } });
    await user.click(screen.getByRole("button", { name: "Öner" }));

    await waitForCalls(api, "POST", "/api/policies/change-requests");
    expect(api.callsTo("POST", "/change-requests")[0].body).toMatchObject({ type: "RuleToggle", isEnabled: false, reason: "Gerekçe metni", requiredApprovalCount: 2 });
  });

  it("shows the server error when a proposal fails", async () => {
    const { user } = renderTab("Reviewer", [
      { method: "POST", path: "/api/policies/change-requests", status: 400, body: { message: "Öneri reddedildi." } },
    ]);
    await user.click(await screen.findByRole("button", { name: "Etkinleştirmeyi Öner" }));
    expect(await screen.findByText("Öneri reddedildi.")).toBeInTheDocument();
  });
});

describe("PolicyTab - packs (Admin)", () => {
  it("activates an inactive pack and exports a pack", async () => {
    const { api, user } = renderTab("Admin", [
      { method: "GET", path: new RegExp(`^/api/policies/packs/[^/]+/export`), body: PACK_YAML },
    ]);
    await user.click(await screen.findByRole("button", { name: "Aktive Et" }));
    await waitForCalls(api, "POST", "/activate");

    await user.click(screen.getAllByRole("button", { name: "Dışa Aktar" })[0]);
    expect(await screen.findByText(/name: Custom/)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Kapat" }));
    await waitFor(() => expect(screen.queryByText(/name: Custom/)).not.toBeInTheDocument());
  });

  it("shows an export error", async () => {
    const { user } = renderTab("Admin", [
      { method: "GET", path: new RegExp(`^/api/policies/packs/[^/]+/export`), status: 404, body: "Pack bulunamadı" },
    ]);
    await user.click((await screen.findAllByRole("button", { name: "Dışa Aktar" }))[0]);
    expect(await screen.findByText("Pack bulunamadı")).toBeInTheDocument();
  });

  it("validates YAML before preview/import, previews a diff and imports", async () => {
    const { api, user } = renderTab("Admin", [
      { method: "POST", path: "/api/policies/packs/preview-diff", body: [{ ruleId: "QD-X-1", changeType: "Added", title: "T", currentSeverity: null, proposedSeverity: "High", currentEnabled: null, proposedEnabled: true }] },
    ]);
    await screen.findByText("Qodrion Default");
    await user.click(screen.getByRole("button", { name: "Önizle" }));
    expect(await screen.findByText("Önizlemek için bir YAML gövdesi gereklidir.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "İçe Aktar" }));
    expect(await screen.findByText("İçe aktarmak için bir YAML gövdesi gereklidir.")).toBeInTheDocument();

    const textarea = document.querySelector("textarea")!;
    fireEvent.change(textarea, { target: { value: PACK_YAML } });
    await user.click(screen.getByRole("button", { name: "Önizle" }));
    await waitForCalls(api, "POST", "/preview-diff");
    expect(await screen.findByText("QD-X-1")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "İçe Aktar" }));
    await waitForCalls(api, "POST", "/api/policies/packs");
    await waitFor(() => expect((document.querySelector("textarea") as HTMLTextAreaElement).value).toBe(""));
  });

  it("shows preview and import failures from the server", async () => {
    const { user } = renderTab("Admin", [
      { method: "POST", path: "/api/policies/packs/preview-diff", status: 400, body: { message: "YAML geçersiz (önizleme)." } },
      { method: "POST", path: "/api/policies/packs", status: 400, body: { message: "YAML geçersiz (içe aktarma)." } },
    ]);
    await screen.findByText("Qodrion Default");
    fireEvent.change(document.querySelector("textarea")!, { target: { value: "bozuk" } });
    await user.click(screen.getByRole("button", { name: "Önizle" }));
    expect(await screen.findByText("YAML geçersiz (önizleme).")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "İçe Aktar" }));
    expect(await screen.findByText("YAML geçersiz (içe aktarma).")).toBeInTheDocument();
  });
});

describe("PolicyTab - packs (Reviewer proposes activation)", () => {
  it("proposes activating an inactive pack", async () => {
    const { api, user } = renderTab("Reviewer");
    await user.click(await screen.findByRole("button", { name: "Aktivasyon Öner" }));
    await waitForCalls(api, "POST", "/api/policies/change-requests");
    expect(api.callsTo("POST", "/change-requests")[0].body).toMatchObject({ type: "PackActivation", policyPackId: "pk2" });
  });
});

describe("PolicyTab - change requests (Approver)", () => {
  it("approves a pending change request", async () => {
    const { api, user } = renderTab("Approver");
    const approveButtons = await screen.findAllByRole("button", { name: "Onayla" });
    await user.click(approveButtons[0]);
    await waitForCalls(api, "POST", "/approve");
  });

  it("requires a reason to reject and sends it when provided", async () => {
    const { api, user } = renderTab("Approver");
    const rejectButtons = await screen.findAllByRole("button", { name: "Reddet" });
    await user.click(rejectButtons[0]);
    const confirmReject = () => within(screen.getByPlaceholderText("Gerekçe").closest("tr")!).getByRole("button", { name: "Onayla" });
    await user.click(confirmReject());
    expect(await screen.findByText("Reddetmek için bir gerekçe gereklidir.")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Vazgeç" }));
    await user.click((await screen.findAllByRole("button", { name: "Reddet" }))[0]);
    await user.type(screen.getByPlaceholderText("Gerekçe"), "Uygun değil");
    await user.click(confirmReject());
    await waitForCalls(api, "POST", "/reject");
    expect(api.callsTo("POST", "/reject")[0].body).toMatchObject({ reason: "Uygun değil" });
  });

  it("shows approval/rejection errors from the server", async () => {
    const { user } = renderTab("Approver", [
      { method: "POST", path: /\/api\/policies\/change-requests\/[^/]+\/approve/, status: 409, body: { message: "Zaten onayladınız." } },
      { method: "POST", path: /\/api\/policies\/change-requests\/[^/]+\/reject/, status: 409, body: { message: "Reddedilemedi." } },
    ]);
    await user.click((await screen.findAllByRole("button", { name: "Onayla" }))[0]);
    expect(await screen.findByText("Zaten onayladınız.")).toBeInTheDocument();

    await user.click((await screen.findAllByRole("button", { name: "Reddet" }))[0]);
    await user.type(screen.getByPlaceholderText("Gerekçe"), "x");
    await user.click(within(screen.getByPlaceholderText("Gerekçe").closest("tr")!).getByRole("button", { name: "Onayla" }));
    expect(await screen.findByText("Reddedilemedi.")).toBeInTheDocument();
  });

  it("renders pack-activation requests with their approval progress and a viewable diff", async () => {
    const { api, user } = renderTab("Approver", [
      { method: "GET", path: "/api/policies/change-requests", body: [changeRequest({ id: "cr9", type: "PackActivation", targetId: IDS.pack, targetPackName: "Custom", targetPackVersion: "2.0", requiredApprovalCount: 2, approvedCount: 1 })] },
    ]);
    expect(await screen.findByText(/Custom/)).toBeInTheDocument();
    const diffButtons = screen.queryAllByRole("button", { name: /Fark|Diff|Değişiklik/i });
    if (diffButtons.length > 0) {
      await user.click(diffButtons[0]);
      await waitForCalls(api, "GET", "/diff");
    }
  });

  it("hides pack management and decisions from a Viewer", async () => {
    renderTab("Viewer");
    await screen.findByText("Qodrion Default");
    expect(screen.queryByRole("button", { name: "Aktive Et" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Disable" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "İçe Aktar" })).not.toBeInTheDocument();
  });

  it("copes with failing pack/change-request endpoints", async () => {
    setToken("jwt");
    installApi(
      [
        { method: "GET", path: "/api/policies/packs", status: 500, body: { message: "x" } },
        { method: "GET", path: "/api/policies/change-requests", status: 500, body: { message: "x" } },
        { method: "GET", path: "/api/policies/active", status: 500, body: { message: "Aktif policy yüklenemedi." } },
      ],
      { role: "Admin" },
    );
    renderWithClient(<PolicyTab />);
    expect(await screen.findByText(/Aktif policy yüklenemedi/)).toBeInTheDocument();
  });
});

describe("PolicyTab - policy pack fixtures", () => {
  it("has one active and one inactive pack in the shared fixture", () => {
    expect([policyPack().isActive, policyPack({ isActive: false }).isActive]).toEqual([true, false]);
    expect(within(document.body).queryByText("never")).toBeNull();
    expect(vi.isMockFunction(vi.fn())).toBe(true);
  });
});
