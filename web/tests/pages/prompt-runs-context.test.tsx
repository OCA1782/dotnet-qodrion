import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";

import PromptRunsPage from "@/app/(app)/prompt-runs/page";
import { setToken } from "@/lib/auth";
import { promptRun } from "../helpers/fixtures";
import { installApi, renderWithClient, waitForCalls } from "../helpers/harness";

function setup(runs: ReturnType<typeof promptRun>[], detailFindings = 0) {
  setToken("jwt");
  return installApi(
    [
      { method: "GET", path: /^\/api\/ai\/prompt-runs\/[^/]+\/detail/, body: () => ({
          run: runs[0],
          findingCount: detailFindings,
          findings: Array.from({ length: detailFindings }, (_, i) => ({
            id: `f${i}`, ruleId: "QD-SEC-001", title: "Sabit parola", severity: "Critical", category: "Security", filePath: "src/a.cs", lineStart: 7,
          })),
          reviewedByName: "Ayşe Yönetici",
        }) },
      { method: "GET", path: /^\/api\/ai\/prompt-runs/, body: runs },
      { method: "POST", path: /^\/api\/ai\/prompt-runs\//, body: promptRun() },
      { method: "DELETE", path: /^\/api\/ai\/prompt-runs\//, status: 204, body: null },
    ],
    { role: "Admin" },
  );
}

describe("AI Geçmişi — liste ve Detay penceresi", () => {
  it("satırda proje, anlaşılır şablon adı ve inceleme nedeni görünür; tek eylem 'Detay'dır", async () => {
    setup([
      promptRun({
        id: "r1", templateId: "GenerateReportNarrative", status: "NeedsReview",
        reviewReason: "Yanıt yasak bir ifade içeriyor.", projectId: "p1", projectName: "Muhasebe API", scanRunId: "s1",
      }),
    ]);
    renderWithClient(<PromptRunsPage />);

    expect(await screen.findByText("Muhasebe API")).toBeInTheDocument();
    expect(screen.getByText("Yanıt yasak bir ifade içeriyor.")).toBeInTheDocument();
    expect(screen.getByText(/Rapor özeti \(AI anlatımı\)/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Detay" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Sil" })).not.toBeInTheDocument();
  });

  it("Detay: süreç, kaynak bağlantıları, dayanak bulgular ve yapılacaklar görünür; incelemeyi tamamla not ile gider", async () => {
    const stub = setup(
      [promptRun({ id: "r1", status: "NeedsReview", reviewReason: "Yanıt boş.", projectId: "p1", projectName: "Muhasebe API", scanRunId: "s1" })],
      2,
    );
    renderWithClient(<PromptRunsPage />);

    await userEvent.click(await screen.findByRole("button", { name: "Detay" }));
    expect(await screen.findByText(/2\. Otomatik kontrol/)).toBeInTheDocument();
    expect(screen.getAllByText("Yanıt boş.").length).toBeGreaterThanOrEqual(1);
    expect(screen.getByRole("link", { name: "Rapor Merkezi" })).toHaveAttribute("href", "/scans/s1/reports");
    expect(screen.getByRole("link", { name: "Projeyi aç" })).toHaveAttribute("href", "/projects/p1");
    expect(await screen.findByText("Dayanak bulgular (2)")).toBeInTheDocument();
    expect(screen.getAllByText("QD-SEC-001")).toHaveLength(2);
    expect(screen.getByText("Yapmanız gerekenler")).toBeInTheDocument();

    await userEvent.type(screen.getByLabelText("İnceleme notu"), "kontrol ettim");
    await userEvent.click(screen.getByRole("button", { name: "İncelemeyi tamamla" }));
    await waitForCalls(stub, "POST", "/api/ai/prompt-runs/r1/resolve-review");
  });

  it("Ok kayıtta 'İncelemeye al' vardır; projesi silinmiş kayıt Detay'da açıklanır ve Admin silebilir (onay penceresiyle)", async () => {
    const stub = setup([promptRun({ id: "r2", status: "Ok", projectId: null })]);
    renderWithClient(<PromptRunsPage />);

    expect(await screen.findByText("Proje silinmiş")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Detay" }));
    expect(await screen.findByRole("button", { name: "İncelemeye al" })).toBeInTheDocument();
    expect(screen.getByText(/projesi veya taraması silinmiş/)).toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Kaydı sil" }));
    expect(stub.callsTo("DELETE", /./)).toHaveLength(0); // onay penceresi açılmadan silinmez
    await userEvent.click(await screen.findByRole("button", { name: "Evet, sil" }));
    await waitForCalls(stub, "DELETE", "/api/ai/prompt-runs/r2");
  });
});
