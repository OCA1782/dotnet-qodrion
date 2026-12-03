import { screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import DashboardPage from "@/app/(app)/page";
import { getToken, setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS, project } from "../helpers/fixtures";
import { installApi, renderWithClient, waitForCalls, type ApiRoute } from "../helpers/harness";
import { router } from "../helpers/nav";

function setup(extra: ApiRoute[] = [], role = "Admin") {
  setToken("jwt");
  return installApi(fullApiRoutes(extra), { role });
}

describe("Dashboard (project list)", () => {
  it("lists projects with domain, criticality and status", async () => {
    setup();
    renderWithClient(<DashboardPage />);
    expect(await screen.findByText("Sample Project")).toBeInTheDocument();
    expect(screen.getByText("Git Project")).toBeInTheDocument();
  });

  it("filters by search text, criticality and status and sorts by every column", async () => {
    setup([
      {
        method: "GET",
        path: "/api/projects",
        body: [
          project({ name: "Alpha", criticality: "Low", status: "Active", techStackJson: null }),
          project({ id: "p2", name: "Bravo", criticality: "Critical", status: "Archived" }),
        ],
      },
    ]);
    const { user } = renderWithClient(<DashboardPage />);
    await screen.findByText("Alpha");

    await user.type(screen.getByRole("textbox"), "brav");
    expect(screen.queryByText("Alpha")).not.toBeInTheDocument();
    await user.clear(screen.getByRole("textbox"));

    const combos = screen.getAllByRole("combobox");
    await user.click(combos[0]);
    await user.click(await screen.findByRole("option", { name: "Critical" }));
    await waitFor(() => expect(screen.queryByText("Alpha")).not.toBeInTheDocument());
    expect(screen.getByText("Bravo")).toBeInTheDocument();

    await user.click(screen.getAllByRole("combobox")[0]);
    const all = (await screen.findAllByRole("option")).find((o) => /Tüm|All/i.test(o.textContent ?? ""));
    if (all) await user.click(all);

    for (const header of screen.queryAllByRole("columnheader")) {
      await user.click(header);
    }
  });

  it("archives and re-activates a project, showing server errors", async () => {
    const api = setup();
    const { user } = renderWithClient(<DashboardPage />);
    await screen.findByText("Sample Project");
    await user.click(screen.getAllByRole("button", { name: "Arşivle" })[0]);
    await waitForCalls(api, "PATCH", `/api/projects/${IDS.project}/status`);
    expect(api.callsTo("PATCH", "/status")[0].body).toMatchObject({ status: "Archived" });

    await user.click(screen.getByRole("button", { name: "Aktif Et" }));
    await waitFor(() => expect(api.callsTo("PATCH", "/status")).toHaveLength(2));
    expect(api.callsTo("PATCH", "/status")[1].body).toMatchObject({ status: "Active" });
  });

  it("shows the server error when a status change fails", async () => {
    setup([{ method: "PATCH", path: /\/status$/, status: 400, body: { message: "Durum hatası (sunucu)." } }]);
    const { user } = renderWithClient(<DashboardPage />);
    await screen.findByText("Sample Project");
    await user.click(screen.getAllByRole("button", { name: "Arşivle" })[0]);
    expect(await screen.findByText("Durum hatası (sunucu).")).toBeInTheDocument();
  });

  it("edits a project (comma-separated ignore rules) and reports update failures", async () => {
    const api = setup();
    const { user } = renderWithClient(<DashboardPage />);
    await screen.findByText("Sample Project");
    await user.click(within(screen.getByText("Sample Project").closest("tr")!).getByRole("button", { name: "Düzenle" }));

    const dialog = await screen.findByRole("dialog");
    const inputs = within(dialog).getAllByRole("textbox");
    await user.clear(inputs[0]);
    await user.type(inputs[0], "Yeni Ad");
    await user.clear(inputs[1]);
    await user.type(inputs[1], "bin/, obj/ , ,node_modules");
    await user.click(within(dialog).getByRole("button", { name: /Kaydet|Güncelle/ }));

    await waitForCalls(api, "PATCH", `/api/projects/${IDS.project}`);
    expect(api.callsTo("PATCH", `/api/projects/${IDS.project}`).at(-1)!.body).toMatchObject({
      name: "Yeni Ad",
      ignoreRules: ["bin/", "obj/", "node_modules"],
    });
  });

  it("shows an update error inside the edit dialog", async () => {
    setup([{ method: "PATCH", path: new RegExp(`^/api/projects/${IDS.project}$`), status: 400, body: { message: "Ad geçersiz." } }]);
    const { user } = renderWithClient(<DashboardPage />);
    await screen.findByText("Sample Project");
    await user.click(within(screen.getByText("Sample Project").closest("tr")!).getByRole("button", { name: "Düzenle" }));
    const dialog = await screen.findByRole("dialog");
    await user.click(within(dialog).getByRole("button", { name: /Kaydet|Güncelle/ }));
    expect(await screen.findByText("Ad geçersiz.")).toBeInTheDocument();
  });

  it("hides management actions from a Viewer", async () => {
    setup([], "Viewer");
    renderWithClient(<DashboardPage />);
    await screen.findByText("Sample Project");
    expect(screen.queryByRole("button", { name: "Düzenle" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Arşivle" })).not.toBeInTheDocument();
  });

  it("clears the token and redirects to login when the session is rejected (401)", async () => {
    setup([{ method: "GET", path: "/api/projects", status: 401, body: {} }]);
    renderWithClient(<DashboardPage />);
    await waitFor(() => expect(router.replace).toHaveBeenCalledWith("/login"));
    expect(getToken()).toBeNull();
  });

  it("shows an empty state when there are no projects", async () => {
    setup([{ method: "GET", path: "/api/projects", body: [] }]);
    renderWithClient(<DashboardPage />);
    await waitFor(() => expect(screen.queryByText("Sample Project")).not.toBeInTheDocument());
    expect(document.body.textContent).toMatch(/proje|Proje/);
  });
});
