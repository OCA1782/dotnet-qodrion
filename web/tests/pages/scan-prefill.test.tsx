import { screen } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";

import NewScanPage from "@/app/(app)/projects/[id]/scan/new/page";
import { setToken } from "@/lib/auth";
import { getRememberedProjectPath, rememberProjectPath } from "@/lib/project-source";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS } from "../helpers/fixtures";
import { asParams, installApi, renderWithClient, waitForCalls } from "../helpers/harness";

function setup() {
  setToken("jwt");
  return installApi(fullApiRoutes(), { role: "Admin" });
}

describe("QODR-0184: Yeni Scan formu projenin yolunu önceden doldurur", () => {
  beforeEach(() => {
    window.localStorage.clear();
  });

  it("bu tarayıcıda hatırlanan yol input'a gelir ve değiştirilebilir", async () => {
    rememberProjectPath(IDS.project, "D:\\Projeler\\Uygulama");
    setup();
    const { user } = renderWithClient(<NewScanPage params={asParams({ id: IDS.project })} />);

    const input = screen.getByLabelText("Local klasör yolu");
    expect(input).toHaveValue("D:\\Projeler\\Uygulama");
    expect(screen.getByText(/son kullanılan klasörü getirildi/)).toBeInTheDocument();

    await user.clear(input);
    await user.type(input, "D:\\Baska");
    expect(input).toHaveValue("D:\\Baska");
    expect(screen.getByText(/Yol değiştirildi/)).toBeInTheDocument();
  });

  it("kayıtlı yol yoksa boş gelir ve nedenini söyler", () => {
    setup();
    renderWithClient(<NewScanPage params={asParams({ id: IDS.project })} />);

    expect(screen.getByLabelText("Local klasör yolu")).toHaveValue("");
    expect(screen.getByText(/kayıtlı yol yok/)).toBeInTheDocument();
  });

  it("başarılı taramadan sonra kullanılan yol bu proje için hatırlanır", async () => {
    const api = setup();
    const { user } = renderWithClient(<NewScanPage params={asParams({ id: IDS.project })} />);
    await user.type(screen.getByLabelText("Local klasör yolu"), "D:\\Yeni\\Yol");
    await user.click(screen.getByRole("button", { name: /Scan'i Başlat|Başlat/ }));

    await waitForCalls(api, "POST", `/api/projects/${IDS.project}/scans`);
    await new Promise((r) => setTimeout(r, 50));
    expect(getRememberedProjectPath(IDS.project)).toBe("D:\\Yeni\\Yol");
  });

  it("projeler arasında yol karışmaz", () => {
    rememberProjectPath("p-a", "D:\\A");
    expect(getRememberedProjectPath("p-b")).toBe("");
  });
});
