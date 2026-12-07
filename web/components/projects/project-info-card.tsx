import { Badge } from "@/components/ui/badge";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import type { ProjectResponse } from "@/lib/api";
import { CriticalityBadge } from "@/components/findings/severity-badge";

const TECH_FLAG_LABELS: Record<string, string> = {
  HasSolutionFile: "Solution dosyası (.sln)",
  HasCsProj: "C# projesi (.csproj)",
  HasWebConfig: "web.config",
  HasPackagesConfig: "packages.config",
  HasDockerfile: "Dockerfile",
};

const PROJECT_TYPE_LABELS: Record<string, string> = {
  "dotnet-modern": ".NET (modern, SDK-style)",
  "dotnet-legacy": ".NET Framework (eski)",
  "container-only": "Yalnızca konteyner (Dockerfile)",
};

export type TechStackSummary = { projectType: string | null; found: string[]; missing: string[] };

/** `techStackJson` → okunabilir özet; bozuk/boş JSON'da null. */
export function summarizeTechStack(json: string | null): TechStackSummary | null {
  if (!json) return null;
  try {
    const parsed = JSON.parse(json) as Record<string, unknown>;
    const found: string[] = [];
    const missing: string[] = [];
    for (const [key, label] of Object.entries(TECH_FLAG_LABELS)) {
      (parsed[key] === true ? found : missing).push(label);
    }
    const type = typeof parsed.ProjectType === "string" ? parsed.ProjectType : null;
    return { projectType: type ? (PROJECT_TYPE_LABELS[type] ?? type) : null, found, missing };
  } catch {
    return null;
  }
}

function Row({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="flex flex-col gap-0.5 sm:flex-row sm:gap-4">
      <dt className="w-40 shrink-0 text-sm text-muted-foreground">{label}</dt>
      <dd className="min-w-0 text-sm">{children}</dd>
    </div>
  );
}

/** Proje sayfasının "Proje Bilgileri" kartı: kaynak, sınıflandırma, tespit edilen teknoloji, ignore kuralları. */
export function ProjectInfoCard({ project }: { project: ProjectResponse }) {
  const tech = summarizeTechStack(project.techStackJson);

  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>Proje Bilgileri</CardTitle>
      </CardHeader>
      <CardContent>
        <dl className="flex flex-col gap-3">
          <Row label="Kaynak">
            {project.isGitSourced ? `Git deposu${project.gitProvider ? ` (${project.gitProvider})` : ""}` : "Yerel klasör"}
          </Row>
          <Row label="Domain">{project.domain}</Row>
          <Row label="Kritiklik">
            <CriticalityBadge criticality={project.criticality} />
          </Row>
          <Row label="Durum">
            <Badge variant={project.status === "Archived" ? "secondary" : "outline"}>
              {project.status === "Archived" ? "Arşivlenmiş" : "Aktif"}
            </Badge>
          </Row>
          <Row label="Oluşturulma">{new Date(project.createdAtUtc).toLocaleString("tr-TR")}</Row>
          <Row label="Teknoloji analizi">
            {!tech ? (
              <span className="text-muted-foreground">
                {project.techStackJson ? "Okunamadı" : "Sürüyor… (birkaç saniye)"}
              </span>
            ) : (
              <div className="flex flex-col gap-2">
                {tech.projectType && <span className="font-medium">{tech.projectType}</span>}
                <div className="flex flex-wrap gap-1.5">
                  {tech.found.map((item) => (
                    <Badge key={item} variant="outline" className="border-success/40 text-success">
                      ✓ {item}
                    </Badge>
                  ))}
                  {tech.missing.map((item) => (
                    <Badge key={item} variant="secondary" className="text-muted-foreground">
                      – {item} yok
                    </Badge>
                  ))}
                </div>
              </div>
            )}
          </Row>
          <Row label="Yok sayılanlar">
            {project.ignoreRules && project.ignoreRules.length > 0 ? (
              <span className="flex flex-wrap gap-1.5">
                {project.ignoreRules.map((rule) => (
                  <code key={rule} className="rounded bg-muted px-1.5 py-0.5 text-xs">
                    {rule}
                  </code>
                ))}
              </span>
            ) : (
              <span className="text-muted-foreground">Yok</span>
            )}
          </Row>
        </dl>
      </CardContent>
    </Card>
  );
}
