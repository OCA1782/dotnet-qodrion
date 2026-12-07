import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import ProjectDetailPage from "@/app/(app)/projects/[id]/page";
import { LatestScanCard, relativizePaths } from "@/components/projects/latest-scan-card";
import { ProjectInfoCard, summarizeTechStack } from "@/components/projects/project-info-card";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { finding, IDS, project, riskScore, scan } from "../helpers/fixtures";
import { asParams, installApi, renderWithClient } from "../helpers/harness";

describe("QODR-0185: proje sayfası detay kartları", () => {
  it("summarizeTechStack: gerçek JSON biçimini okunur etiketlere çevirir; bozuk JSON null", () => {
    const tech = summarizeTechStack(
      '{"HasSolutionFile":false,"HasCsProj":true,"HasWebConfig":true,"HasPackagesConfig":false,"HasDockerfile":false,"ProjectType":"dotnet-modern"}',
    );
    expect(tech?.projectType).toBe(".NET (modern, SDK-style)");
    expect(tech?.found).toEqual(["C# projesi (.csproj)", "web.config"]);
    expect(tech?.missing).toContain("Dockerfile");
    expect(summarizeTechStack("{bozuk")).toBeNull();
    expect(summarizeTechStack(null)).toBeNull();
  });

  it("ProjectInfoCard kaynak, kritiklik, teknoloji ve ignore kurallarını gösterir", () => {
    render(
      <ProjectInfoCard
        project={project({
          name: "test1",
          criticality: "Normal",
          techStackJson: '{"HasCsProj":true,"ProjectType":"dotnet-modern"}',
          ignoreRules: ["bin", "obj"],
        })}
      />,
    );

    expect(screen.getByText("Proje Bilgileri")).toBeInTheDocument();
    expect(screen.getByText("Yerel klasör")).toBeInTheDocument();
    expect(screen.getByText("Normal")).toBeInTheDocument();
    expect(screen.getByText(".NET (modern, SDK-style)")).toBeInTheDocument();
    expect(screen.getByText("✓ C# projesi (.csproj)")).toBeInTheDocument();
    expect(screen.getByText("bin")).toBeInTheDocument();
  });

  it("ProjectInfoCard: tech stack yokken analizin sürdüğünü söyler", () => {
    render(<ProjectInfoCard project={project({ techStackJson: null })} />);
    expect(screen.getByText(/Sürüyor/)).toBeInTheDocument();
  });

  it("LatestScanCard: gate, skor, önem dağılımı, öne çıkan bulgu ve sonuç bağlantıları", async () => {
    setToken("jwt");
    installApi(fullApiRoutes());
    renderWithClient(<LatestScanCard scan={scan({ id: "s1" })} />);

    expect(await screen.findByText("Block (75)")).toBeInTheDocument();
    expect(await screen.findByText("Kritik: 2")).toBeInTheDocument();
    expect(screen.getByText("Orta: 1")).toBeInTheDocument();
    expect(await screen.findByText(finding().title)).toBeInTheDocument();
    expect(screen.getByText(/Gate BLOCK/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Tarama sonucunu aç/ })).toHaveAttribute("href", "/scans/s1");
    expect(screen.getByRole("link", { name: "Tüm bulgular" })).toHaveAttribute("href", "/scans/s1/findings");
  });

  it("relativizePaths: ortak klasör önekini atar, en az dosya adını bırakır", () => {
    expect(
      relativizePaths([
        "/host-projects/a/b/P02/appsettings.json",
        "/host-projects/a/b/P02/src/Secrets.cs",
      ]),
    ).toEqual(["appsettings.json", "src/Secrets.cs"]);
    expect(relativizePaths(["/host-projects/a/b/P02/Web.config"])).toEqual(["Web.config"]);
    expect(relativizePaths([])).toEqual([]);
  });

  it("LatestScanCard: önceki taramayla skor değişimini gösterir ve kategorileri sıralar", async () => {
    setToken("jwt");
    installApi([
      { method: "GET", path: new RegExp("^/api/scans/prev/risk-score"), body: riskScore({ overallScore: 90 }) },
      ...fullApiRoutes(),
    ]);
    renderWithClient(<LatestScanCard scan={scan({ id: "s1" })} previousScan={scan({ id: "prev" })} />);

    expect(await screen.findByText(/Önceki taramaya göre: 90 → 75 \(-15, iyileşti\)/)).toBeInTheDocument();
    expect(await screen.findByText("Kategoriler: Security 2 · Architecture 1")).toBeInTheDocument();
  });

  it("proje sayfası sırası: Proje Bilgileri → Son Tarama Sonucu → Scan Geçmişi", async () => {
    setToken("jwt");
    installApi(fullApiRoutes());
    renderWithClient(<ProjectDetailPage params={asParams({ id: IDS.project })} />);

    const info = await screen.findByText("Proje Bilgileri");
    const latest = await screen.findByText("Son Tarama Sonucu");
    const history = await screen.findByText("Scan Geçmişi");
    expect(info.compareDocumentPosition(latest) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(latest.compareDocumentPosition(history) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("LatestScanCard: devam eden taramada bilgi verir, sonuç bağlantıları gizlidir", () => {
    setToken("jwt");
    installApi(fullApiRoutes());
    renderWithClient(<LatestScanCard scan={scan({ id: "s2", status: "AnalyzerRunning", finishedAtUtc: null })} />);

    expect(screen.getByText(/Tarama devam ediyor \(AnalyzerRunning\)/)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Tüm bulgular" })).not.toBeInTheDocument();
  });
});
