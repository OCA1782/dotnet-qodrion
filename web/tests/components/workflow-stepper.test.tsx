import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";

import ProjectDetailPage from "@/app/(app)/projects/[id]/page";
import ScanDetailPage from "@/app/(app)/scans/[scanId]/page";
import FindingsPage from "@/app/(app)/scans/[scanId]/findings/page";
import ReportCenterPage from "@/app/(app)/scans/[scanId]/reports/page";
import { WorkflowGate } from "@/components/workflow-gate";
import { WORKFLOW_STEPS, WorkflowStepper, workflowStepHref } from "@/components/workflow-stepper";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS, scan } from "../helpers/fixtures";
import { asParams, installApi, renderWithClient } from "../helpers/harness";

const KEY = `qodrion_workflow_v2:${IDS.scan}`;
function seedDone(steps: number[]) {
  window.localStorage.clear();
  window.localStorage.setItem(KEY, JSON.stringify(steps));
}

describe("QODR-0186: iş akışı şeridi — buradasınız / sıradaki", () => {
  it("6 adımı kılavuzla aynı sırada gösterir; her adımda numara görünür", () => {
    render(<WorkflowStepper here={3} next={4} projectId="p1" scanId="s1" />);

    expect(WORKFLOW_STEPS.map((s) => s.title)).toEqual([
      "Proje ekle",
      "Tarama başlat",
      "Risk skorunu oku",
      "Bulguları incele",
      "Düzeltme planı",
      "Rapor oluştur",
    ]);
    const items = screen.getAllByRole("listitem");
    expect(items).toHaveLength(6);
    items.forEach((item, i) => expect(within(item).getByText(String(i + 1))).toBeInTheDocument());
    expect(screen.getByText("opsiyonel")).toBeInTheDocument();
  });

  it("'buradasınız' (açık sayfa) ve 'sıradaki' ayrı gösterilir; 1 adım = 1 sayfa", () => {
    render(<WorkflowStepper here={3} next={4} projectId="p1" scanId="s1" action={{ label: "Git →", href: "/x" }} />);

    expect(screen.getAllByRole("listitem")[2]).toHaveAttribute("aria-current", "page");
    expect(screen.getByText("buradasınız")).toBeInTheDocument();
    expect(screen.getAllByText("Sıradaki").length).toBeGreaterThan(0);
    expect(screen.getByText(/Adım 3 — Risk skorunu oku/)).toBeInTheDocument();
    expect(screen.getByText(/Adım 4 — Bulguları incele/)).toBeInTheDocument();

    const hrefOf = (name: RegExp) => screen.getByRole("link", { name }).getAttribute("href");
    expect(hrefOf(/Proje ekle/)).toBe("/projects/p1");
    expect(hrefOf(/Tarama başlat/)).toBe("/projects/p1/scan/new");
    expect(hrefOf(/Bulguları incele/)).toBe("/scans/s1/findings");
    expect(hrefOf(/Düzeltme planı/)).toBe("/scans/s1/findings");
    expect(hrefOf(/Rapor oluştur/)).toBe("/scans/s1/reports");
    expect(screen.queryByRole("link", { name: /Risk skorunu oku/ })).not.toBeInTheDocument(); // açık sayfa
    expect(screen.getByRole("link", { name: "Git →" })).toHaveAttribute("href", "/x");
  });

  it("alt ekran (hereSub): adım yapıldı kalır, halka yok, altında '↳ alt ekran' etiketi", () => {
    render(<WorkflowStepper here={1} hereSub="Proje detayı" next={2} projectId="p1" />);
    const first = screen.getAllByRole("listitem")[0];
    expect(within(first).getByText("Proje detayı")).toBeInTheDocument();
    expect(screen.queryByText("buradasınız")).not.toBeInTheDocument();
    expect(screen.getByText(/Adım 2 — Tarama başlat/)).toBeInTheDocument();
  });

  it("completed verilince yalnızca gerçekten yapılan adımlar tikli olur; atlanan adım yapılmış görünmez", () => {
    render(<WorkflowStepper here={6} next={null} completed={new Set([1, 2, 3, 6])} projectId="p1" scanId="s1" />);
    const items = screen.getAllByRole("listitem");
    expect(within(items[0]).getByLabelText("tamamlandı")).toBeInTheDocument();
    expect(within(items[2]).getByLabelText("tamamlandı")).toBeInTheDocument();
    expect(within(items[3]).queryByLabelText("tamamlandı")).not.toBeInTheDocument(); // 4 atlandı
    expect(within(items[4]).queryByLabelText("tamamlandı")).not.toBeInTheDocument(); // 5 opsiyonel, yapılmadı
    expect(within(items[5]).getByLabelText("tamamlandı")).toBeInTheDocument();
    // yapılmış adımlar yine tıklanabilir (tekrarlanabilir)
    expect(screen.getByRole("link", { name: /Risk skorunu oku/ })).toBeInTheDocument();
  });

  it("sayfayı açmak adımı tamamlamaz; 'Bulguları inceledim' onayı tik verir, tekrar tıklanınca geri alınır", async () => {
    setToken("jwt");
    seedDone([3]);
    installApi([{ method: "GET", path: new RegExp(`^/api/scans/${IDS.scan}$`), body: scan() }, ...fullApiRoutes()]);
    renderWithClient(<FindingsPage params={asParams({ scanId: IDS.scan })} />);
    await screen.findByText(/Adım 4 — Bulguları incele/);

    const step4 = () => screen.getAllByRole("listitem")[3];
    expect(within(step4()).queryByLabelText("tamamlandı")).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Bulguları inceledim" }));
    expect(within(step4()).getByLabelText("tamamlandı")).toBeInTheDocument();
    expect(JSON.parse(window.localStorage.getItem(KEY) ?? "[]")).toContain(4);
    expect(screen.getByText(/Adım 6 — Rapor oluştur/)).toBeInTheDocument(); // artık sıradaki
    expect(screen.getByRole("link", { name: "Rapor oluştur →" })).toHaveAttribute("href", `/scans/${IDS.scan}/reports`);

    await userEvent.click(screen.getByRole("button", { name: /Bulguları inceledim/ }));
    expect(within(step4()).queryByLabelText("tamamlandı")).not.toBeInTheDocument();
  });

  it("adım sırası: tamamlanmayan adımın ilerisindeki adımlar kilitli (tıklanamaz)", () => {
    render(<WorkflowStepper here={3} next={3} completed={new Set([1, 2])} projectId="p1" scanId="s1" />);
    expect(screen.getByRole("link", { name: /Proje ekle/ })).toBeInTheDocument(); // yapılmış adım tekrar açılabilir
    expect(screen.queryByRole("link", { name: /Bulguları incele/ })).not.toBeInTheDocument(); // 3 yapılmadan 4 kilitli
    expect(screen.queryByRole("link", { name: /Rapor oluştur/ })).not.toBeInTheDocument();
    expect(screen.getAllByTitle(/Önce Adım 3 — Risk skorunu oku tamamlanmalı/).length).toBeGreaterThan(0);
  });

  it("kapı: Adım 3 onaylanmadan bulgular içeriği açılmaz; onaylanınca açılır", () => {
    const { unmount } = render(
      <WorkflowGate scanId="s9" step={4} requires={[3]}>
        <p>içerik</p>
      </WorkflowGate>,
    );
    expect(screen.getByText("Adım 4 henüz açılamaz")).toBeInTheDocument();
    expect(screen.queryByText("içerik")).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Adım 3'e git/ })).toHaveAttribute("href", "/scans/s9");
    unmount();

    window.localStorage.setItem("qodrion_workflow_v2:s9", "[3]");
    render(
      <WorkflowGate scanId="s9" step={4} requires={[3]}>
        <p>içerik</p>
      </WorkflowGate>,
    );
    expect(screen.getByText("içerik")).toBeInTheDocument();
  });

  it("rapor merkezinde eski bir rapor Adım 6'yı tamamlamaz; 4 atlanmışsa tiksiz kalır", async () => {
    setToken("jwt");
    window.localStorage.clear();
    installApi([{ method: "GET", path: new RegExp(`^/api/scans/${IDS.scan}$`), body: scan() }, ...fullApiRoutes()]);
    renderWithClient(<ReportCenterPage params={asParams({ scanId: IDS.scan })} />);
    await screen.findByText(/Adım 6 — Rapor oluştur/);
    const items = screen.getAllByRole("listitem");
    expect(within(items[3]).queryByLabelText("tamamlandı")).not.toBeInTheDocument();
    expect(within(items[5]).queryByLabelText("tamamlandı")).not.toBeInTheDocument();
  });

  it("renkler: tamamlanan yeşil+tik, sıradaki mavi, başlanmayan sarı, iptal kırmızı, reddedilen gri", () => {
    render(
      <WorkflowStepper
        here={4}
        next={4}
        completed={new Set([1, 3])}
        failed={new Set([2])}
        rejected={new Set([5])}
        projectId="p1"
        scanId="s1"
      />,
    );
    const circle = (i: number) => within(screen.getAllByRole("listitem")[i]).getByText(String(i + 1));
    expect(circle(0).className).toContain("bg-success");
    expect(within(screen.getAllByRole("listitem")[0]).getByLabelText("tamamlandı")).toBeInTheDocument();
    expect(circle(1).className).toContain("bg-red-500");
    expect(within(screen.getAllByRole("listitem")[1]).getByLabelText("iptal edildi / başarısız")).toBeInTheDocument();
    expect(circle(3).className).toContain("bg-primary"); // sıradaki
    expect(circle(4).className).toContain("bg-gray-300");
    expect(within(screen.getAllByRole("listitem")[4]).getByLabelText("reddedildi")).toBeInTheDocument();
    expect(circle(5).className).toContain("bg-amber-100"); // başlanmadı
  });

  it("akış tamamsa (next=null) bunu söyler", () => {
    render(<WorkflowStepper here={6} next={null} projectId="p1" scanId="s1" />);
    expect(screen.getByText("Akışın tüm adımları tamam")).toBeInTheDocument();
    expect(screen.queryByText("Sıradaki")).not.toBeInTheDocument();
  });

  it("bağlam yoksa (tarama yok) taramaya bağlı adımlar tıklanamaz", () => {
    render(<WorkflowStepper here={1} next={2} projectId="p1" />);

    expect(screen.getByRole("link", { name: /Tarama başlat/ })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /Risk skorunu oku/ })).not.toBeInTheDocument();
    expect(workflowStepHref(6, "p1")).toBeNull();
  });

  it("proje sayfası: taranmış ama skor okunmamışsa sıradaki Adım 3; 4 ve 6 kilitli", async () => {
    setToken("jwt");
    seedDone([]);
    installApi(fullApiRoutes());
    renderWithClient(<ProjectDetailPage params={asParams({ id: IDS.project })} />);

    expect(await screen.findByText(/Adım 1 — Proje ekle sonrası alt sayfa/)).toBeInTheDocument();
    expect(screen.getByText(/Adım 3 — Risk skorunu oku/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Risk skorunu oku →" }).getAttribute("href")).toMatch(/^\/scans\/[^/]+$/);
    expect(screen.queryByRole("link", { name: /Bulguları incele/ })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /Rapor oluştur/ })).not.toBeInTheDocument();
  });

  it("proje sayfası: hiç taranmamış projede sıradaki Adım 2", async () => {
    setToken("jwt");
    installApi([{ method: "GET", path: new RegExp(`^/api/projects/${IDS.project}/scans`), body: [] }, ...fullApiRoutes()]);
    renderWithClient(<ProjectDetailPage params={asParams({ id: IDS.project })} />);

    expect(await screen.findByText(/Adım 2 — Tarama başlat/)).toBeInTheDocument();
  });

  it("tarama sonucu sayfası: 'Risk skorunu okudum' onayı Adım 4'ü açar", async () => {
    setToken("jwt");
    seedDone([]);
    installApi([{ method: "GET", path: new RegExp(`^/api/scans/${IDS.scan}$`), body: scan() }, ...fullApiRoutes()]);
    renderWithClient(<ScanDetailPage params={asParams({ scanId: IDS.scan })} />);

    expect(await screen.findByText(/Bu adımı tamamlayın/)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /Bulguları incele/ })).not.toBeInTheDocument();
    expect(await screen.findByRole("link", { name: /Proje ekle/ })).toHaveAttribute("href", `/projects/${IDS.project}`);

    await userEvent.click(screen.getByRole("button", { name: "Risk skorunu okudum" }));
    expect(screen.getByRole("link", { name: "Bulguları incele →" })).toHaveAttribute("href", `/scans/${IDS.scan}/findings`);
  });

  it("rapor merkezi: Adım 3-4 onaylı ve rapor üretilmişse akış tamam", async () => {
    setToken("jwt");
    seedDone([3, 4, 6]);
    installApi([{ method: "GET", path: new RegExp(`^/api/scans/${IDS.scan}$`), body: scan() }, ...fullApiRoutes()]);
    renderWithClient(<ReportCenterPage params={asParams({ scanId: IDS.scan })} />);

    expect(await screen.findByText("Akışın tüm adımları tamam")).toBeInTheDocument();
  });
});
