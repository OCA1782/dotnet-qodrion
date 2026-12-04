import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import NewScanPage from "@/app/(app)/projects/[id]/scan/new/page";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS } from "../helpers/fixtures";
import { asParams, installApi, renderWithClient, waitForCalls } from "../helpers/harness";

function setup() {
  setToken("jwt");
  return installApi(fullApiRoutes(), { role: "Admin" });
}

describe("New scan: tarama türü (QODR-0167)", () => {
  it("defaults to Full and sends scanMode=Full for a local path", async () => {
    const api = setup();
    const { user } = renderWithClient(<NewScanPage params={asParams({ id: IDS.project })} />);
    await user.type(screen.getByPlaceholderText(/OrnekProje/), "C:/src/app");
    await user.click(screen.getByRole("button", { name: /Scan'i Başlat|Başlat/ }));

    await waitForCalls(api, "POST", `/api/projects/${IDS.project}/scans`);
    expect(api.callsTo("POST", "/scans")[0].body).toMatchObject({ path: "C:/src/app", scanMode: "Full" });
  });

  it("lets the user pick Differential and sends it; roadmap modes are listed but disabled", async () => {
    const api = setup();
    const { user } = renderWithClient(<NewScanPage params={asParams({ id: IDS.project })} />);
    await user.type(screen.getByPlaceholderText(/OrnekProje/), "C:/src/app");

    await user.click(screen.getByRole("combobox", { name: "Tarama türü" }));
    const differential = await screen.findByRole("option", { name: /Differential Lite/ });
    expect(differential).not.toHaveAttribute("aria-disabled", "true");
    expect(screen.getByRole("option", { name: /İki commit arası fark \(Faz 2/ })).toHaveAttribute("aria-disabled", "true");
    expect(screen.getByRole("option", { name: /Uzak PR analizi \(Faz 3/ })).toHaveAttribute("aria-disabled", "true");
    await user.click(differential);
    expect(screen.getByText(/yalnızca değişen kod alanını kapsar/)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Scan'i Başlat|Başlat/ }));
    await waitForCalls(api, "POST", "/scans");
    expect(api.callsTo("POST", "/scans")[0].body).toMatchObject({ scanMode: "Differential" });
  });

  it("disables Differential for a remote Git source (v6.1: working copy ↔ HEAD is local only)", async () => {
    setup();
    const { user } = renderWithClient(<NewScanPage params={asParams({ id: IDS.project })} />);
    await user.click(screen.getByRole("tab", { name: /Git/ }));
    await user.click(screen.getByRole("combobox", { name: "Tarama türü" }));
    const differential = await screen.findByRole("option", { name: /Differential Lite/ });
    expect(differential).toHaveAttribute("aria-disabled", "true");
    expect(differential.textContent).toMatch(/yalnızca yerel Git klasörü/);
  });

  it("QODR-0173: Build/Test is opt-in — unchecked by default, and sent as buildTestEnabled=true once checked", async () => {
    const api = setup();
    const { user } = renderWithClient(<NewScanPage params={asParams({ id: IDS.project })} />);
    const checkbox = screen.getByLabelText("Build/Test doğrulaması");
    expect(checkbox).toBeEnabled();
    expect(checkbox).not.toBeChecked();
    await user.type(screen.getByPlaceholderText(/OrnekProje/), "C:/src/app");

    await user.click(checkbox);
    await user.click(screen.getByRole("button", { name: /Scan'i Başlat|Başlat/ }));

    await waitForCalls(api, "POST", "/scans");
    expect(api.callsTo("POST", "/scans")[0].body).toMatchObject({ buildTestEnabled: true });
  });

  it("QODR-0173: sends buildTestEnabled=false when the option is left alone", async () => {
    const api = setup();
    const { user } = renderWithClient(<NewScanPage params={asParams({ id: IDS.project })} />);
    await user.type(screen.getByPlaceholderText(/OrnekProje/), "C:/src/app");
    await user.click(screen.getByRole("button", { name: /Scan'i Başlat|Başlat/ }));

    await waitForCalls(api, "POST", "/scans");
    expect(api.callsTo("POST", "/scans")[0].body).toMatchObject({ buildTestEnabled: false });
  });

  it("surfaces the server's validation message for a rejected mode", async () => {
    const api = installApi(
      fullApiRoutes([{ method: "POST", path: /\/scans$/, status: 400, body: { message: "Differential tarama için proje yolu bir Git çalışma kopyasının içinde olmalıdır (.git bulunamadı)." } }]),
      { role: "Admin" },
    );
    setToken("jwt");
    const { user } = renderWithClient(<NewScanPage params={asParams({ id: IDS.project })} />);
    await user.type(screen.getByPlaceholderText(/OrnekProje/), "C:/src/app");
    await user.click(screen.getByRole("combobox", { name: "Tarama türü" }));
    await user.click(await screen.findByRole("option", { name: /Differential Lite/ }));
    await user.click(screen.getByRole("button", { name: /Scan'i Başlat|Başlat/ }));

    expect(await screen.findByText(/\.git bulunamadı/)).toBeInTheDocument();
    expect(api.callsTo("POST", "/scans")).toHaveLength(1);
  });
});
