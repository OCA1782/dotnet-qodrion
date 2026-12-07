import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";

import { ScanReportsPanel } from "@/components/reports/scan-reports-panel";
import { setToken } from "@/lib/auth";
import { report } from "../helpers/fixtures";
import { installApi, renderWithClient, waitForCalls } from "../helpers/harness";

const REPORTS = [
  report({ id: "r1", format: "Markdown", status: "Completed" }),
  report({ id: "r2", format: "Docx", status: "Failed", failureReason: "render hatası", generatedAtUtc: null }),
  report({ id: "r3", format: "Pdf", status: "Generating", generatedAtUtc: null }),
];

function setup() {
  setToken("jwt");
  return installApi([
    { method: "GET", path: /^\/api\/scans\/s1\/reports/, body: REPORTS },
    { method: "POST", path: "/api/reports", body: report({ id: "r9", status: "Queued" }) },
    { method: "DELETE", path: /^\/api\/reports\//, status: 204, body: null },
  ]);
}

describe("ScanReportsPanel — rapor talebi, liste, silme, seçili indirme", () => {
  it("rapor oluştur → talep gider, bilgi mesajı görünür; ardışık ikinci talep de verilebilir", async () => {
    const stub = setup();
    renderWithClient(<ScanReportsPanel scanId="s1" canManage />);

    await userEvent.click(await screen.findByRole("button", { name: "Rapor Oluştur" }));
    await waitForCalls(stub, "POST", "/api/reports");
    expect(await screen.findByRole("status")).toHaveTextContent(/rapor talebi alındı/);

    await userEvent.click(screen.getByRole("button", { name: "Rapor Oluştur" }));
    await waitForCalls(stub, "POST", "/api/reports", 2);
  });

  it("liste durumları Türkçe gösterir; üretimi süren raporda Sil yoktur", async () => {
    setup();
    renderWithClient(<ScanReportsPanel scanId="s1" canManage />);

    expect(await screen.findByText("Oluşturulan raporlar (3)")).toBeInTheDocument();
    expect(screen.getByText("Hazır")).toBeInTheDocument();
    expect(screen.getByText("Başarısız")).toBeInTheDocument();
    expect(screen.getByText("Üretiliyor…")).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: "Sil" })).toHaveLength(2); // hazır + başarısız
  });

  it("satırdan Sil → onay → DELETE gider; onay verilmezse gitmez", async () => {
    const stub = setup();
    renderWithClient(<ScanReportsPanel scanId="s1" canManage />);

    const rows = await screen.findAllByRole("row");
    const markdownRow = rows.find((r) => within(r).queryByText("Hazır"))!;
    await userEvent.click(within(markdownRow).getByRole("button", { name: "Sil" }));
    await userEvent.click(await screen.findByRole("button", { name: "Vazgeç" }));
    expect(stub.callsTo("DELETE", /^\/api\/reports\//)).toHaveLength(0);

    await userEvent.click(within(markdownRow).getByRole("button", { name: "Sil" }));
    await userEvent.click(await screen.findByRole("button", { name: "Evet, sil" }));
    await waitForCalls(stub, "DELETE", "/api/reports/r1");
  });

  it("seçilenleri toplu sil; yalnızca silinebilir (üretimi bitmiş) olanlar gider", async () => {
    const stub = setup();
    renderWithClient(<ScanReportsPanel scanId="s1" canManage />);

    await userEvent.click(await screen.findByRole("checkbox", { name: "Sayfadaki tüm raporları seç" }));
    expect(screen.getByText("3 seçili")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Seçilenleri sil" }));
    await userEvent.click(await screen.findByRole("button", { name: "Evet, sil" }));

    await waitFor(() => expect(stub.callsTo("DELETE", /^\/api\/reports\//)).toHaveLength(2));
    expect(stub.callsTo("DELETE", "/api/reports/r3")).toHaveLength(0);
  });

  it("seçilenleri indir yalnızca hazır raporları indirir; izleyici (canManage=false) Sil/Oluştur göremez", async () => {
    const stub = setup();
    renderWithClient(<ScanReportsPanel scanId="s1" canManage={false} />);

    await userEvent.click(await screen.findByRole("checkbox", { name: "Markdown raporunu seç" }));
    expect(screen.getByRole("button", { name: "Seçilenleri indir" })).toBeEnabled();
    expect(screen.queryByRole("button", { name: "Seçilenleri sil" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Rapor Oluştur" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Sil" })).not.toBeInTheDocument();
    expect(stub.callsTo("DELETE", /./)).toHaveLength(0);
  });
});
