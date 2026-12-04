import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";

import { FindingDetailDialog } from "@/components/findings/finding-detail-dialog";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS, finding } from "../helpers/fixtures";
import { installApi, renderWithClient, waitForCalls } from "../helpers/harness";

function renderDialog(role: string, status = "Open", extra: Parameters<typeof fullApiRoutes>[0] = []) {
  setToken("jwt");
  const api = installApi(
    fullApiRoutes([{ method: "GET", path: `/api/findings/${IDS.finding}`, body: finding({ lifecycleStatus: status }) }, ...extra]),
    { role },
  );
  const onOpenChange = vi.fn();
  const view = renderWithClient(<FindingDetailDialog findingId={IDS.finding} scanId={IDS.scan} onOpenChange={onOpenChange} />);
  return { api, onOpenChange, ...view };
}

describe("FindingDetailDialog", () => {
  it("renders nothing when closed and an error when the finding cannot be loaded", async () => {
    setToken("jwt");
    installApi([{ method: "GET", path: `/api/findings/${IDS.finding}`, status: 404, body: { message: "Bulgu bulunamadı!" } }]);
    renderWithClient(<FindingDetailDialog findingId={IDS.finding} scanId={IDS.scan} onOpenChange={vi.fn()} />);
    expect(await screen.findByText("Bulgu bulunamadı!")).toBeInTheDocument();
  });

  it("shows finding details, evidence and the remediation hint", async () => {
    renderDialog("Viewer");
    expect(await screen.findByText("Hardcoded secret detected")).toBeInTheDocument();
    expect(screen.getByText("QD-DOTNET-SEC-001")).toBeInTheDocument();
    expect(screen.getByText(/Satır 12–12/)).toBeInTheDocument();
    expect(screen.getByText(/Move the secret to an environment variable/)).toBeInTheDocument();
    // Viewer: durum değiştirme butonu yok
    expect(screen.queryByRole("button", { name: "İncelemeye Al" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Yanlış Pozitif" })).not.toBeInTheDocument();
  });

  it("shows 'no line information' when the finding has no line", async () => {
    setToken("jwt");
    installApi(fullApiRoutes([{ method: "GET", path: `/api/findings/${IDS.finding}`, body: finding({ lineStart: null, lineEnd: null, evidenceHash: null, remediationHint: null }) }]), { role: "Viewer" });
    renderWithClient(<FindingDetailDialog findingId={IDS.finding} scanId={IDS.scan} onOpenChange={vi.fn()} />);
    expect(await screen.findByText(/Satır bilgisi yok/)).toBeInTheDocument();
  });

  it("lets a Reviewer move an Open finding to InReview and mark it false positive", async () => {
    const { api, user } = renderDialog("Reviewer", "Open");
    await user.click(await screen.findByRole("button", { name: "İncelemeye Al" }));
    await waitForCalls(api, "PATCH", `/api/findings/${IDS.finding}/status`);
    expect(api.callsTo("PATCH", "/status")[0].body).toMatchObject({ status: "InReview" });

    await user.click(screen.getByRole("button", { name: "Yanlış Pozitif" }));
    await waitFor(() => expect(api.callsTo("PATCH", "/status")).toHaveLength(2));
    expect(api.callsTo("PATCH", "/status")[1].body).toMatchObject({ status: "FalsePositive" });
    // Reviewer risk kabul/suppress edemez
    expect(screen.queryByRole("button", { name: "Riski Kabul Et" })).not.toBeInTheDocument();
  });

  it("shows the server message when a simple transition fails", async () => {
    const { user } = renderDialog("Reviewer", "Open", [
      { method: "PATCH", path: `/api/findings/${IDS.finding}/status`, status: 400, body: { message: "Geçersiz geçiş." } },
    ]);
    await user.click(await screen.findByRole("button", { name: "İncelemeye Al" }));
    expect(await screen.findByText("Geçersiz geçiş.")).toBeInTheDocument();
  });

  it("only an Approver can accept risk or suppress, and Admin cannot (v6.1 section 4)", async () => {
    const admin = renderDialog("Admin", "InReview");
    await admin.user.click(await screen.findByRole("button", { name: "Yanlış Pozitif" }));
    expect(screen.queryByRole("button", { name: "Riski Kabul Et" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Suppress" })).not.toBeInTheDocument();
    admin.unmount();

    renderDialog("Approver", "InReview");
    expect(await screen.findByRole("button", { name: "Riski Kabul Et" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Suppress" })).toBeInTheDocument();
  });

  it("requires a reason and an expiry date before confirming a risk acceptance", async () => {
    const { api, user } = renderDialog("Approver", "InReview");
    await user.click(await screen.findByRole("button", { name: "Riski Kabul Et" }));
    await user.click(screen.getByRole("button", { name: "Onayla" }));
    expect(await screen.findByText("Reason ve son kullanma tarihi zorunludur.")).toBeInTheDocument();
    expect(api.callsTo("PATCH", "/status")).toHaveLength(0);

    await user.click(screen.getByRole("button", { name: "Vazgeç" }));
    expect(screen.getByRole("button", { name: "Riski Kabul Et" })).toBeInTheDocument();
  });

  it("submits a suppression with reason and ISO expiry date, then resets the form", async () => {
    const { api, user } = renderDialog("Approver", "InReview");
    await user.click(await screen.findByRole("button", { name: "Suppress" }));

    const dialog = screen.getByRole("dialog");
    const inputs = within(dialog).getAllByRole("textbox");
    await user.type(inputs[inputs.length - 1], "Geçici iş kararı");
    const dateInput = dialog.querySelector<HTMLInputElement>('input[type="date"]')!;
    fireEvent.change(dateInput, { target: { value: "2030-01-15" } });
    await user.click(screen.getByRole("button", { name: "Onayla" }));

    await waitForCalls(api, "PATCH", "/status");
    const body = api.callsTo("PATCH", "/status")[0].body as { status: string; reason: string; expiresAt: string };
    expect(body.status).toBe("Suppressed");
    expect(body.reason).toBe("Geçici iş kararı");
    expect(new Date(body.expiresAt).toISOString()).toBe(body.expiresAt);
    await waitFor(() => expect(screen.getByRole("button", { name: "Suppress" })).toBeInTheDocument());
  });

  it("QODR-0171: shows the evidence location and the redacted snippet from the FindingEvidence model", async () => {
    setToken("jwt");
    installApi(
      fullApiRoutes([
        {
          method: "GET",
          path: `/api/findings/${IDS.finding}`,
          body: finding({
            evidence: [
              { id: "e1", evidenceType: "syntax", location: "src/Settings.cs:12", snippetHash: "abc", redactedSnippet: 'var key = "***";' },
            ],
          }),
        },
      ]),
      { role: "Viewer" },
    );
    renderWithClient(<FindingDetailDialog findingId={IDS.finding} scanId={IDS.scan} onOpenChange={vi.fn()} />);
    expect(await screen.findByText("src/Settings.cs:12")).toBeInTheDocument();
    expect(screen.getByText('var key = "***";')).toBeInTheDocument();
  });

  it("QODR-0171: shows no evidence section when the finding has no evidence rows", async () => {
    renderDialog("Viewer", "Open");
    await screen.findByText("Hardcoded secret detected");
    expect(screen.queryByRole("region", { name: "Kanıt" })).not.toBeInTheDocument();
  });

  it("QODR-0174: hints the 90-day maximum and shows the server's 'cannot exceed' message for an accepted risk", async () => {
    const { user } = renderDialog("Approver", "InReview", [
      {
        method: "PATCH",
        path: `/api/findings/${IDS.finding}/status`,
        status: 400,
        body: { message: "Accepted risk cannot exceed 90 days." },
      },
    ]);
    await user.click(await screen.findByRole("button", { name: "Riski Kabul Et" }));
    const dialog = screen.getByRole("dialog");
    expect(within(dialog).getByText(/en fazla 90 gün/)).toBeInTheDocument();
    const dateInput = dialog.querySelector<HTMLInputElement>('input[type="date"]')!;
    expect(dateInput.max).toMatch(/^\d{4}-\d{2}-\d{2}$/);
    await user.type(within(dialog).getAllByRole("textbox").at(-1)!, "sebep");
    fireEvent.change(dateInput, { target: { value: "2030-01-15" } });
    await user.click(screen.getByRole("button", { name: "Onayla" }));
    expect(await screen.findByText("Accepted risk cannot exceed 90 days.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Onayla" })).toBeInTheDocument();
  });

  it("keeps the form open and shows the server error when the approval is rejected", async () => {
    const { user } = renderDialog("Approver", "InReview", [
      { method: "PATCH", path: `/api/findings/${IDS.finding}/status`, status: 403, body: { message: "Yetkiniz yok." } },
    ]);
    await user.click(await screen.findByRole("button", { name: "Riski Kabul Et" }));
    const dialog = screen.getByRole("dialog");
    await user.type(within(dialog).getAllByRole("textbox").at(-1)!, "sebep");
    fireEvent.change(dialog.querySelector<HTMLInputElement>('input[type="date"]')!, { target: { value: "2030-01-15" } });
    await user.click(screen.getByRole("button", { name: "Onayla" }));
    expect(await screen.findByText("Yetkiniz yok.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Onayla" })).toBeInTheDocument();
  });

  it("closes through onOpenChange and resets pending action state", async () => {
    const { user, onOpenChange } = renderDialog("Approver", "InReview");
    await user.click(await screen.findByRole("button", { name: "Suppress" }));
    await user.keyboard("{Escape}");
    await waitFor(() => expect(onOpenChange).toHaveBeenCalledWith(false));
  });

  it("explains a finding with AI and shows the text; shows an error when generation fails", async () => {
    const ok = renderDialog("Reviewer");
    const explainButton = await screen.findByRole("button", { name: /Açıkla|AI ile Açıkla|Bulguyu Açıkla/i });
    await ok.user.click(explainButton);
    expect(await screen.findByText("Bu bulgu şu anlama gelir.")).toBeInTheDocument();
    ok.unmount();

    const failing = renderDialog("Reviewer", "Open", [
      { method: "POST", path: "/api/ai/explain-finding", status: 500, body: { message: "AI kapalı." } },
      { method: "POST", path: "/api/ai/suggest-remediation", status: 500, body: { message: "Öneri üretilemedi (AI)." } },
    ]);
    await failing.user.click(await screen.findByRole("button", { name: /Açıkla|AI ile Açıkla|Bulguyu Açıkla/i }));
    expect(await screen.findByText("AI kapalı.")).toBeInTheDocument();
    await failing.user.click(screen.getByRole("button", { name: /Öneri|Remediation/i }));
    expect(await screen.findByText("Öneri üretilemedi (AI).")).toBeInTheDocument();
  });

  it("QODR-0170: marks an AI answer from the Stub provider as a placeholder, not a real analysis", async () => {
    const { user } = renderDialog("Reviewer", "Open", [
      { method: "POST", path: "/api/ai/explain-finding", body: { promptRunId: IDS.promptRun, text: "Bu bulgu şu anlama gelir.", status: "Ok", model: "stub-v1", isStub: true } },
    ]);
    await user.click(await screen.findByRole("button", { name: /Açıkla/ }));

    expect(await screen.findByText("Bu bulgu şu anlama gelir.")).toBeInTheDocument();
    expect(screen.getByRole("note")).toHaveTextContent("gerçek bir yapay zekâ tarafından üretilmedi");
  });

  it("QODR-0170: shows the model name (and no warning) for a real provider answer", async () => {
    const { user } = renderDialog("Reviewer", "Open", [
      { method: "POST", path: "/api/ai/explain-finding", body: { promptRunId: IDS.promptRun, text: "Gerçek analiz.", status: "Ok", model: "claude-test", isStub: false } },
    ]);
    await user.click(await screen.findByRole("button", { name: /Açıkla/ }));

    expect(await screen.findByText("Gerçek analiz.")).toBeInTheDocument();
    expect(screen.getByText("Model: claude-test")).toBeInTheDocument();
    expect(screen.queryByRole("note")).not.toBeInTheDocument();
  });

  it("lets only an Admin assign the finding and reports assignment failures", async () => {
    const reviewer = renderDialog("Reviewer");
    await screen.findByText("Hardcoded secret detected");
    expect(screen.queryByText("Atanan")).not.toBeInTheDocument();
    reviewer.unmount();

    const admin = renderDialog("Admin", "Open", [
      { method: "PATCH", path: `/api/findings/${IDS.finding}/assignee`, status: 400, body: { message: "Atama hatası." } },
    ]);
    await screen.findByText("Atanan");
    const combos = screen.getAllByRole("combobox");
    await admin.user.click(combos[combos.length - 1]);
    const options = await screen.findAllByRole("option");
    await admin.user.click(options[1]);
    await waitForCalls(admin.api, "PATCH", "/assignee");
    expect(await screen.findByText("Atama hatası.")).toBeInTheDocument();
  });
});
