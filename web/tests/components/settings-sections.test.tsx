import { fireEvent, screen, waitFor } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { AiProviderSection } from "@/components/settings/ai-provider-section";
import { GateThresholdSection } from "@/components/settings/gate-threshold-section";
import { GitCredentialsSection } from "@/components/settings/git-credentials-section";
import { RetentionTab } from "@/components/settings/retention-tab";
import { UsersTab } from "@/components/settings/users-tab";
import { WindowsAgentTab } from "@/components/settings/windows-agent-tab";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS } from "../helpers/fixtures";
import { installApi, renderWithClient, waitForCalls, type ApiRoute } from "../helpers/harness";

function setup(extra: ApiRoute[] = [], role = "Admin") {
  setToken("jwt");
  return installApi(fullApiRoutes(extra), { role });
}

describe("UsersTab", () => {
  it("lists users, filters by search and by role, and sorts by column", async () => {
    setup();
    const { user } = renderWithClient(<UsersTab />);
    expect(await screen.findByText("Rev")).toBeInTheDocument();

    await user.type(screen.getByPlaceholderText(/Ad veya kullanıcı adına göre ara/), "rev");
    expect(screen.queryByText("Old")).not.toBeInTheDocument();
    await user.clear(screen.getByPlaceholderText(/Ad veya kullanıcı adına göre ara/));
    await user.type(screen.getByPlaceholderText(/Ad veya kullanıcı adına göre ara/), "zzz-yok");
    expect(await screen.findByText("Filtreyle eşleşen kullanıcı yok.")).toBeInTheDocument();
    await user.clear(screen.getByPlaceholderText(/Ad veya kullanıcı adına göre ara/));

    for (const label of ["Ad Soyad", "Kullanıcı Adı", "Oluşturulma", "Durum"]) {
      await user.click(screen.getByText(label));
    }
    await user.click(screen.getAllByText(/^Rol$/)[0]);
  });

  it("changes a user's role and toggles status", async () => {
    const api = setup();
    const { user } = renderWithClient(<UsersTab />);
    await screen.findByText("Rev");

    await user.click(screen.getAllByRole("button", { name: "Pasif Et" })[0]);
    await waitForCalls(api, "PATCH", "/status");
    await user.click(screen.getByRole("button", { name: "Aktif Et" }));
    await waitFor(() => expect(api.callsTo("PATCH", "/status").length).toBeGreaterThanOrEqual(2));

    const roleSelects = screen.getAllByRole("combobox");
    await user.click(roleSelects[1]);
    await user.click((await screen.findAllByRole("option")).find((o) => o.textContent === "Approver")!);
    await waitForCalls(api, "PATCH", "/role");
  });

  it("shows server errors for role and status updates", async () => {
    setup([
      { method: "PATCH", path: /\/api\/users\/[^/]+\/status/, status: 400, body: { message: "Durum hatası." } },
      { method: "PATCH", path: /\/api\/users\/[^/]+\/role/, status: 400, body: { message: "Rol hatası." } },
    ]);
    const { user } = renderWithClient(<UsersTab />);
    await screen.findByText("Rev");
    await user.click(screen.getAllByRole("button", { name: "Pasif Et" })[0]);
    expect((await screen.findAllByText("Durum hatası.")).length).toBeGreaterThan(0);

    await user.click(screen.getAllByRole("combobox")[1]);
    await user.click((await screen.findAllByRole("option")).find((o) => o.textContent === "Approver")!);
    expect((await screen.findAllByText("Rol hatası.")).length).toBeGreaterThan(0);
  });

  it("filters by role using the role dropdown", async () => {
    setup();
    const { user } = renderWithClient(<UsersTab />);
    await screen.findByText("Rev");
    await user.click(screen.getAllByRole("combobox")[0]);
    await user.click(await screen.findByRole("option", { name: "Reviewer" }));
    await waitFor(() => expect(screen.queryByText("Old")).not.toBeInTheDocument());
    expect(screen.getByText("Rev")).toBeInTheDocument();
  });

  it("creates a user through the dialog, and shows the server error", async () => {
    const api = setup();
    const { user } = renderWithClient(<UsersTab />);
    await screen.findByText("Rev");
    await user.click(screen.getByRole("button", { name: "+ Yeni Kullanıcı" }));
    await user.type(await screen.findByLabelText(/Ad Soyad/), "Yeni Kişi");
    await user.type(screen.getByLabelText(/Kullanıcı adı/), "yeni");
    await user.type(screen.getByLabelText(/Şifre/), "Str0ngP@ssw0rd!");
    await user.click(screen.getByRole("button", { name: "Oluştur" }));
    await waitForCalls(api, "POST", "/api/users");
    expect(api.callsTo("POST", "/api/users")[0].body).toMatchObject({ displayName: "Yeni Kişi", username: "yeni", role: "Viewer" });
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
  });

  it("keeps the dialog open and shows the error when creating a user fails", async () => {
    setup([{ method: "POST", path: "/api/users", status: 409, body: { message: "Kullanıcı adı alınmış." } }]);
    const { user } = renderWithClient(<UsersTab />);
    await screen.findByText("Rev");
    await user.click(screen.getByRole("button", { name: "+ Yeni Kullanıcı" }));
    await user.type(await screen.findByLabelText(/Ad Soyad/), "X");
    await user.type(screen.getByLabelText(/Kullanıcı adı/), "x");
    await user.type(screen.getByLabelText(/Şifre/), "Str0ngP@ssw0rd!");
    await user.click(screen.getByRole("button", { name: "Oluştur" }));
    expect(await screen.findByText("Kullanıcı adı alınmış.")).toBeInTheDocument();
    expect(screen.getByRole("dialog")).toBeInTheDocument();
  });

  it("shows an error when users cannot be loaded", async () => {
    setup([{ method: "GET", path: "/api/users", status: 403, body: { message: "Yetkisiz." } }]);
    renderWithClient(<UsersTab />);
    expect(await screen.findByText("Yetkisiz.")).toBeInTheDocument();
  });
});

describe("AiProviderSection", () => {
  it("shows the saved configuration without ever exposing the key", async () => {
    setup();
    renderWithClient(<AiProviderSection isAdmin />);
    expect((await screen.findAllByText(/Anthropic/)).length).toBeGreaterThan(0);
    expect(screen.queryByDisplayValue(/sk-/)).not.toBeInTheDocument();
  });

  it("validates, saves (clearing the key field) and removes the configuration", async () => {
    const api = setup();
    const { user } = renderWithClient(<AiProviderSection isAdmin />);
    await screen.findAllByText(/Anthropic/);

    await user.click(screen.getByRole("button", { name: "Kaydet" }));
    expect(await screen.findByText("API key ve model zorunludur.")).toBeInTheDocument();

    await user.type(screen.getByPlaceholderText(/ör\. claude-sonnet-5/), "claude-x");
    const key = document.querySelector<HTMLInputElement>('input[type="password"]')!;
    await user.type(key, "sk-test");
    await user.click(screen.getByRole("button", { name: "Kaydet" }));
    await waitForCalls(api, "PUT", "/api/settings/ai-provider");
    expect(api.callsTo("PUT", "/ai-provider")[0].body).toMatchObject({ provider: "Anthropic", apiKey: "sk-test", model: "claude-x" });
    await waitFor(() => expect(key.value).toBe(""));

    await user.click(screen.getByRole("button", { name: "Kaldır" }));
    await waitForCalls(api, "DELETE", "/api/settings/ai-provider");
  });

  it("selects another provider and shows save/remove failures", async () => {
    setup([
      { method: "PUT", path: "/api/settings/ai-provider", status: 400, body: { message: "Model geçersiz." } },
      { method: "DELETE", path: "/api/settings/ai-provider", status: 400, body: { message: "Kaldırılamadı (sunucu)." } },
    ]);
    const { user } = renderWithClient(<AiProviderSection isAdmin />);
    await screen.findAllByText(/Anthropic/);
    await user.click(screen.getAllByRole("combobox")[0]);
    await user.click(await screen.findByRole("option", { name: "OpenAI" }));
    await user.type(screen.getByPlaceholderText(/ör\. claude-sonnet-5/), "gpt-x");
    await user.type(document.querySelector<HTMLInputElement>('input[type="password"]')!, "k");
    await user.click(screen.getByRole("button", { name: "Kaydet" }));
    expect(await screen.findByText("Model geçersiz.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Kaldır" }));
    expect(await screen.findByText("Kaldırılamadı (sunucu).")).toBeInTheDocument();
  });

  it("hides the edit form from non-admins and shows load errors", async () => {
    setup();
    const view = renderWithClient(<AiProviderSection isAdmin={false} />);
    await screen.findAllByText(/Anthropic/);
    expect(screen.queryByRole("button", { name: "Kaydet" })).not.toBeInTheDocument();
    view.unmount();

    setup([{ method: "GET", path: "/api/settings/ai-provider", status: 500, body: { message: "AI ayarı yüklenemedi (sunucu)." } }]);
    renderWithClient(<AiProviderSection isAdmin />);
    expect(await screen.findByText("AI ayarı yüklenemedi (sunucu).")).toBeInTheDocument();
  });

  it("shows the no-key state when nothing is configured", async () => {
    setup([{ method: "GET", path: "/api/settings/ai-provider", body: { provider: null, model: null, hasApiKey: false, updatedAtUtc: null } }]);
    renderWithClient(<AiProviderSection isAdmin />);
    await screen.findByRole("button", { name: "Kaydet" });
    expect(screen.queryByRole("button", { name: "Kaldır" })).not.toBeInTheDocument();
  });
});

describe("GateThresholdSection", () => {
  it("shows current thresholds and saves edited integers", async () => {
    const api = setup();
    const { user } = renderWithClient(<GateThresholdSection isAdmin />);
    const warn = await screen.findByLabelText(/Warn eşiği/);
    expect(warn).toHaveValue(40);
    await user.clear(warn);
    await user.type(warn, "30");
    await user.clear(screen.getByLabelText(/Block eşiği/));
    await user.type(screen.getByLabelText(/Block eşiği/), "80");
    await user.click(screen.getByRole("button", { name: "Kaydet" }));
    await waitForCalls(api, "PATCH", "/api/risk/gate-thresholds");
    expect(api.callsTo("PATCH", "/gate-thresholds")[0].body).toMatchObject({ warnThreshold: 30, blockThreshold: 80 });
  });

  it("rejects non-integer thresholds and shows server errors", async () => {
    setup([{ method: "PATCH", path: "/api/risk/gate-thresholds", status: 400, body: { message: "Eşik geçersiz." } }]);
    const { user } = renderWithClient(<GateThresholdSection isAdmin />);
    const warn = await screen.findByLabelText(/Warn eşiği/);
    fireEvent.change(warn, { target: { value: "40.5" } });
    await user.click(screen.getByRole("button", { name: "Kaydet" }));
    expect(await screen.findByText("Eşikler tam sayı olmalıdır.")).toBeInTheDocument();

    fireEvent.change(warn, { target: { value: "41" } });
    await user.click(screen.getByRole("button", { name: "Kaydet" }));
    expect(await screen.findByText("Eşik geçersiz.")).toBeInTheDocument();
  });

  it("is read-only for non-admins and shows a load error", async () => {
    setup();
    const view = renderWithClient(<GateThresholdSection isAdmin={false} />);
    expect(await screen.findByLabelText(/Warn eşiği/)).toBeDisabled();
    expect(screen.queryByRole("button", { name: "Kaydet" })).not.toBeInTheDocument();
    view.unmount();

    setup([{ method: "GET", path: "/api/risk/gate-thresholds", status: 500, body: { message: "Eşikler yüklenemedi (sunucu)." } }]);
    renderWithClient(<GateThresholdSection isAdmin />);
    expect(await screen.findByText("Eşikler yüklenemedi (sunucu).")).toBeInTheDocument();
  });
});

describe("GitCredentialsSection", () => {
  it("lists credentials, flags legacy ones without a host and deletes with confirmation", async () => {
    const api = setup();
    const { user } = renderWithClient(<GitCredentialsSection isAdmin />);
    expect(await screen.findByText("GitHub PAT")).toBeInTheDocument();
    expect(screen.getByText("Legacy")).toBeInTheDocument();

    await user.click(screen.getAllByRole("button", { name: "Sil" })[0]);
    await waitForCalls(api, "DELETE", `/api/settings/git-credentials/${IDS.credential}`);
  });

  it("validates required fields, creates a credential and clears the form", async () => {
    const api = setup();
    const { user } = renderWithClient(<GitCredentialsSection isAdmin />);
    await screen.findByText("GitHub PAT");
    await user.click(screen.getByRole("button", { name: "Ekle" }));
    expect(await screen.findByText("İsim, host ve token zorunludur.")).toBeInTheDocument();

    await user.type(screen.getByPlaceholderText("ör. GitHub - acme-org"), "Yeni PAT");
    await user.type(screen.getByPlaceholderText("github.com"), "GitHub.com");
    await user.type(screen.getByPlaceholderText("ghp_... / pat_..."), "ghp_xxx");
    await user.click(screen.getByRole("button", { name: "Ekle" }));
    await waitForCalls(api, "POST", "/api/settings/git-credentials");
    expect(api.callsTo("POST", "/git-credentials")[0].body).toMatchObject({ name: "Yeni PAT", host: "GitHub.com", token: "ghp_xxx", provider: "GitHub" });
  });

  it("shows create and delete failures", async () => {
    setup([
      { method: "POST", path: "/api/settings/git-credentials", status: 400, body: { message: "Host geçersiz." } },
      { method: "DELETE", path: /\/api\/settings\/git-credentials\//, status: 400, body: { message: "Silinemedi (sunucu)." } },
    ]);
    const { user } = renderWithClient(<GitCredentialsSection isAdmin />);
    await screen.findByText("GitHub PAT");
    await user.type(screen.getByPlaceholderText("ör. GitHub - acme-org"), "A");
    await user.type(screen.getByPlaceholderText("github.com"), "x");
    await user.type(screen.getByPlaceholderText("ghp_... / pat_..."), "t");
    await user.click(screen.getByRole("button", { name: "Ekle" }));
    expect(await screen.findByText("Host geçersiz.")).toBeInTheDocument();
    await user.click(screen.getAllByRole("button", { name: "Sil" })[0]);
    expect(await screen.findByText("Silinemedi (sunucu).")).toBeInTheDocument();
  });

  it("hides write controls from non-admins and shows load errors", async () => {
    setup();
    const view = renderWithClient(<GitCredentialsSection isAdmin={false} />);
    await screen.findByText("GitHub PAT");
    expect(screen.queryByRole("button", { name: "Ekle" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Sil" })).not.toBeInTheDocument();
    view.unmount();

    setup([{ method: "GET", path: "/api/settings/git-credentials", status: 500, body: { message: "Kimlikler yüklenemedi (sunucu)." } }]);
    renderWithClient(<GitCredentialsSection isAdmin />);
    expect(await screen.findByText("Kimlikler yüklenemedi (sunucu).")).toBeInTheDocument();
  });
});

describe("RetentionTab and WindowsAgentTab", () => {
  it("renders the retention policy table", () => {
    setup();
    renderWithClient(<RetentionTab isAdmin />);
    expect(screen.getAllByText(/180/).length).toBeGreaterThan(0);
  });

  it("shows a connected agent and an offline agent", async () => {
    setup();
    const view = renderWithClient(<WindowsAgentTab />);
    expect((await screen.findAllByText(/Bağlı|Connected/i)).length).toBeGreaterThan(0);
    view.unmount();

    setup([{ method: "GET", path: "/api/windows-agent/status", body: { connected: false, lastHeartbeatAtUtc: null } }]);
    renderWithClient(<WindowsAgentTab />);
    expect((await screen.findAllByText(/Bağlı değil|Offline|Bağlantı yok|Hiç|bağlı değil/i)).length).toBeGreaterThan(0);
  });
});
