import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";

import ProjectListPage from "@/app/(app)/page";
import { setToken } from "@/lib/auth";
import { project, scan } from "../helpers/fixtures";
import { installApi, renderWithClient, waitForCalls } from "../helpers/harness";

function setup(scansByProject: Record<string, unknown[]>, role = "Admin", projects = [project({ id: "p1", name: "Yeni Proje" })]) {
  setToken("jwt");
  return installApi(
    [
      { method: "GET", path: "/api/projects", body: projects },
      ...Object.entries(scansByProject).map(([id, scans]) => ({
        method: "GET",
        path: new RegExp(`^/api/projects/${id}/scans`),
        body: scans,
      })),
    ],
    { role },
  );
}

describe("QODR-0183: proje listesi — sıradaki adım yönlendirmesi", () => {
  it("hiç taranmamış proje için kart, uyarı bandı ve satır durumu 'tarama bekliyor' der", async () => {
    setup({ p1: [] });
    renderWithClient(<ProjectListPage />);

    await waitFor(() => expect(screen.getByText("Tarama Bekliyor")).toBeInTheDocument());
    expect(await screen.findByText(/Sıradaki adım: "Yeni Proje" projesini taratın/)).toBeInTheDocument();
    expect(screen.getByText("Sıradaki adım: ilk taramayı başlatın")).toBeInTheDocument();
    expect(screen.getByText("Henüz taranmadı — tarama bekliyor")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Taramayı Başlat →" })).toHaveAttribute("href", "/projects/p1/scan/new");
  });

  it("her satırda 'Detay' bağlantısı vardır (Admin)", async () => {
    setup({ p1: [] });
    renderWithClient(<ProjectListPage />);

    expect(await screen.findByRole("link", { name: "Detay" })).toHaveAttribute("href", "/projects/p1");
  });

  it("yetkisiz rol (Viewer) 'Detay'ı görür ama tarama/düzenleme düğmeleri yoktur", async () => {
    setup({ p1: [] }, "Viewer");
    renderWithClient(<ProjectListPage />);

    expect(await screen.findByRole("link", { name: "Detay" })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Tarama Başlat" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Düzenle" })).not.toBeInTheDocument();
  });

  it("tüm projeler taranmışsa uyarı bandı çıkmaz", async () => {
    setup({ p1: [scan()] });
    renderWithClient(<ProjectListPage />);

    expect(await screen.findByText("Taranmamış proje yok")).toBeInTheDocument();
    expect(screen.queryByText(/Sıradaki adım: "Yeni Proje"/)).not.toBeInTheDocument();
  });
});

describe("proje listesi — silme", () => {
  it("Admin 'Sil' → onay penceresi → DELETE isteği gider", async () => {
    const stub = setup({ p1: [] });
    renderWithClient(<ProjectListPage />);

    await userEvent.click(await screen.findByRole("button", { name: "Sil" }));
    expect(await screen.findByText("Projeyi sil")).toBeInTheDocument();
    expect(stub.callsTo("DELETE", "/api/projects/p1")).toHaveLength(0); // onay verilmeden silinmez

    await userEvent.click(screen.getByRole("button", { name: "Evet, kalıcı olarak sil" }));
    await waitForCalls(stub, "DELETE", "/api/projects/p1");
  });

  it("'Vazgeç' silmez", async () => {
    const stub = setup({ p1: [] });
    renderWithClient(<ProjectListPage />);

    await userEvent.click(await screen.findByRole("button", { name: "Sil" }));
    await userEvent.click(await screen.findByRole("button", { name: "Vazgeç" }));
    expect(stub.callsTo("DELETE", "/api/projects/p1")).toHaveLength(0);
  });

  it("Admin olmayan (Reviewer) 'Sil'i görmez", async () => {
    setup({ p1: [] }, "Reviewer");
    renderWithClient(<ProjectListPage />);

    expect(await screen.findByRole("link", { name: "Detay" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Sil" })).not.toBeInTheDocument();
  });
});
