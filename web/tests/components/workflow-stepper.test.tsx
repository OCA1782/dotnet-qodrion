import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import ProjectDetailPage from "@/app/(app)/projects/[id]/page";
import ScanDetailPage from "@/app/(app)/scans/[scanId]/page";
import FindingsPage from "@/app/(app)/scans/[scanId]/findings/page";
import ReportCenterPage from "@/app/(app)/scans/[scanId]/reports/page";
import { WORKFLOW_STEPS, WorkflowStepper, workflowStepHref } from "@/components/workflow-stepper";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { IDS, scan } from "../helpers/fixtures";
import { asParams, installApi, renderWithClient } from "../helpers/harness";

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
    expect(screen.getByText("Sıradaki")).toBeInTheDocument();
    expect(screen.getByText(/Buradasınız: Adım 3 — Risk skorunu oku\./)).toBeInTheDocument();
    expect(screen.getByText(/Sıradaki: Adım 4 — Bulguları incele\./)).toBeInTheDocument();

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
    expect(screen.getByText(/Sıradaki: Adım 2 — Tarama başlat\./)).toBeInTheDocument();
  });

  it("akış tamamsa (next=null) bunu söyler", () => {
    render(<WorkflowStepper here={6} next={null} projectId="p1" scanId="s1" />);
    expect(screen.getByText("Akışın tüm adımları tamam.")).toBeInTheDocument();
    expect(screen.queryByText("Sıradaki")).not.toBeInTheDocument();
  });

  it("bağlam yoksa (tarama yok) taramaya bağlı adımlar tıklanamaz", () => {
    render(<WorkflowStepper here={1} next={2} projectId="p1" />);

    expect(screen.getByRole("link", { name: /Tarama başlat/ })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /Risk skorunu oku/ })).not.toBeInTheDocument();
    expect(workflowStepHref(6, "p1")).toBeNull();
  });

  it("proje sayfası: Adım 1'in alt ekranı (Adım 1 yapıldı, ring yok); taramalıysa sıradaki Adım 4", async () => {
    setToken("jwt");
    installApi(fullApiRoutes());
    renderWithClient(<ProjectDetailPage params={asParams({ id: IDS.project })} />);

    expect(await screen.findByText(/Buradasınız: Proje detayı \(Adım 1 — Proje ekle sonrası alt ekran\)\./)).toBeInTheDocument();
    expect(screen.getByText(/Sıradaki: Adım 4 — Bulguları incele\./)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Bulguları incele →" }).getAttribute("href")).toMatch(/^\/scans\/.+\/findings$/);
  });

  it("proje sayfası: hiç taranmamış projede sıradaki Adım 2", async () => {
    setToken("jwt");
    installApi([{ method: "GET", path: new RegExp(`^/api/projects/${IDS.project}/scans`), body: [] }, ...fullApiRoutes()]);
    renderWithClient(<ProjectDetailPage params={asParams({ id: IDS.project })} />);

    expect(await screen.findByText(/Sıradaki: Adım 2 — Tarama başlat\./)).toBeInTheDocument();
  });

  it("tarama sonucu sayfası: Adım 3 sayfası, sıradaki Adım 4; Adım 1'e geri dönülebilir", async () => {
    setToken("jwt");
    installApi([{ method: "GET", path: new RegExp(`^/api/scans/${IDS.scan}$`), body: scan() }, ...fullApiRoutes()]);
    renderWithClient(<ScanDetailPage params={asParams({ scanId: IDS.scan })} />);

    expect(await screen.findByText(/Buradasınız: Adım 3 — Risk skorunu oku\./)).toBeInTheDocument();
    expect(screen.getByText("Adım 3 · Risk skorunu oku")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Bulguları incele →" })).toHaveAttribute("href", `/scans/${IDS.scan}/findings`);
    expect(await screen.findByRole("link", { name: /Proje ekle/ })).toHaveAttribute("href", `/projects/${IDS.project}`);
  });

  it("bulgular sayfası: Adım 4 sayfası, sıradaki Adım 6 — şeritteki 4 aynı sayfayı gösterir", async () => {
    setToken("jwt");
    installApi([{ method: "GET", path: new RegExp(`^/api/scans/${IDS.scan}$`), body: scan() }, ...fullApiRoutes()]);
    renderWithClient(<FindingsPage params={asParams({ scanId: IDS.scan })} />);

    expect(await screen.findByText(/Buradasınız: Adım 4 — Bulguları incele\./)).toBeInTheDocument();
    expect(screen.getByText("Adım 4 · Bulguları incele")).toBeInTheDocument();
    expect(screen.getByText(/Sıradaki: Adım 6 — Rapor oluştur\./)).toBeInTheDocument();
  });

  it("rapor merkezi: Adım 6 sayfası, akış tamam", async () => {
    setToken("jwt");
    installApi([{ method: "GET", path: new RegExp(`^/api/scans/${IDS.scan}$`), body: scan() }, ...fullApiRoutes()]);
    renderWithClient(<ReportCenterPage params={asParams({ scanId: IDS.scan })} />);

    expect(await screen.findByText(/Buradasınız: Adım 6 — Rapor oluştur\./)).toBeInTheDocument();
    expect(screen.getByText("Akışın tüm adımları tamam.")).toBeInTheDocument();
  });
});
