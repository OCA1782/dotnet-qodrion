import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { LatestScanCard } from "@/components/projects/latest-scan-card";
import { ProjectInfoCard, summarizeTechStack } from "@/components/projects/project-info-card";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { finding, project, scan } from "../helpers/fixtures";
import { installApi, renderWithClient } from "../helpers/harness";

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

  it("LatestScanCard: devam eden taramada bilgi verir, sonuç bağlantıları gizlidir", () => {
    setToken("jwt");
    installApi(fullApiRoutes());
    renderWithClient(<LatestScanCard scan={scan({ id: "s2", status: "AnalyzerRunning", finishedAtUtc: null })} />);

    expect(screen.getByText(/Tarama devam ediyor \(AnalyzerRunning\)/)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Tüm bulgular" })).not.toBeInTheDocument();
  });
});
