"use client";

import Link from "next/link";
import { useMemo, useState } from "react";
import { useRouter } from "next/navigation";
import { CheckCircle2, FolderGit2, Loader2 } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { StatTile } from "@/components/ui/stat-tile";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { LastScanCell } from "@/components/projects/last-scan-cell";
import { clearToken } from "@/lib/auth";
import { canManageProjects } from "@/lib/roles";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useProjects } from "@/lib/queries/use-projects";

export default function ProjectListPage() {
  const router = useRouter();
  const [search, setSearch] = useState("");
  const projectsQuery = useProjects();
  const currentUser = useCurrentUser();

  const projects = projectsQuery.data?.ok ? (projectsQuery.data.data ?? []) : [];
  const filteredProjects = useMemo(() => {
    const term = search.trim().toLowerCase();
    if (!term) return projects;
    return projects.filter(
      (project) =>
        project.name.toLowerCase().includes(term) || project.domain.toLowerCase().includes(term),
    );
  }, [projects, search]);

  if (projectsQuery.data?.status === 401) {
    clearToken();
    router.replace("/login");
  }

  const canCreateProject = currentUser.data?.ok && canManageProjects(currentUser.data.data?.role);

  const readyCount = projects.filter((p) => p.techStackJson).length;
  const processingCount = projects.length - readyCount;

  return (
    <div className="mx-auto max-w-5xl">
      <div className="mb-8 flex items-center justify-between gap-4">
        <div className="flex items-center gap-3.5">
          <div className="flex size-11 items-center justify-center rounded-xl bg-gradient-to-br from-primary/25 to-primary/5 text-primary shadow-sm">
            <FolderGit2 className="size-5" />
          </div>
          <div>
            <h1 className="text-2xl font-semibold tracking-tight">Projeler</h1>
            <p className="text-sm text-muted-foreground">Taranan .NET kod tabanlarınızın tamamı</p>
          </div>
        </div>
        {canCreateProject && (
          <Button asChild size="lg" className="shadow-md shadow-primary/20">
            <Link href="/projects/new">+ Yeni Proje</Link>
          </Button>
        )}
      </div>

      {projects.length > 0 && (
        <div className="mb-8 grid grid-cols-1 gap-4 sm:grid-cols-3">
          <StatTile label="Toplam Proje" value={projects.length} icon={FolderGit2} tone="primary" variant="vivid" />
          <StatTile label="Hazır" value={readyCount} icon={CheckCircle2} tone="success" variant="vivid" />
          <StatTile label="İşleniyor" value={processingCount} icon={Loader2} tone="warning" variant="vivid" />
        </div>
      )}

      <GuideBanner>
        <p>
          Her <strong>proje</strong>, taramak istediğiniz yerel bir .NET kod klasörünü (veya Git
          working copy&apos;sini) temsil eder. Qodrion local-first çalışır: gerçek dosya yolu ve
          kaynak kod hiçbir zaman bu makineden dışarı çıkmaz — yalnızca bulgular (dosya adı/satır
          numarası gibi metadata) saklanır.
        </p>
      </GuideBanner>

      {projects.length > 0 && (
        <div className="mb-4">
          <Input
            placeholder="Proje adı veya domain'e göre ara..."
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            className="max-w-sm"
          />
        </div>
      )}

      {projectsQuery.isLoading && (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
        </div>
      )}

      {projectsQuery.data && !projectsQuery.data.ok && projectsQuery.data.status !== 401 && (
        <Alert variant="destructive">
          <AlertDescription>{projectsQuery.data.message ?? "Projeler yüklenemedi."}</AlertDescription>
        </Alert>
      )}

      {!projectsQuery.isLoading && projectsQuery.data?.ok && projects.length === 0 && (
        <Card>
          <CardContent className="flex flex-col items-center gap-2 py-10 text-center">
            <p>Henüz proje eklenmedi.</p>
            <p className="text-sm text-muted-foreground">
              Qodrion local-first çalışır: kaynak kodunuz bu makineden dışarı çıkmaz.
            </p>
            {canCreateProject && (
              <Button asChild variant="link">
                <Link href="/projects/new">İlk projenizi ekleyin →</Link>
              </Button>
            )}
          </CardContent>
        </Card>
      )}

      {!projectsQuery.isLoading && projectsQuery.data?.ok && projects.length > 0 && (
        <Card>
          <CardContent className="px-0">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Ad</TableHead>
                  <TableHead>Domain</TableHead>
                  <TableHead>Kritiklik</TableHead>
                  <TableHead>
                    <span className="inline-flex items-center gap-1">
                      Tech Stack
                      <InfoHint text="Proje eklendiğinde arka planda otomatik çalışan bir 'fingerprint' taraması, .csproj/web.config gibi dosyalara bakarak teknoloji yığınını tespit eder. 'İşleniyor...' birkaç saniye sürebilir." />
                    </span>
                  </TableHead>
                  <TableHead>
                    <span className="inline-flex items-center gap-1">
                      Son Scan
                      <InfoHint text="En son tamamlanan taramanın Gate sonucu (Pass/Warn/Block) ve risk skoru. Tıklayınca tüm tarama geçmişine gidersiniz." />
                    </span>
                  </TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {filteredProjects.length === 0 ? (
                  <TableRow>
                    <TableCell colSpan={5} className="text-center text-sm text-muted-foreground">
                      Aramayla eşleşen proje yok.
                    </TableCell>
                  </TableRow>
                ) : (
                  filteredProjects.map((project) => (
                    <TableRow key={project.id}>
                      <TableCell className="font-medium">
                        <Link href={`/projects/${project.id}`} className="hover:underline">
                          {project.name}
                        </Link>
                      </TableCell>
                      <TableCell>{project.domain}</TableCell>
                      <TableCell>{project.criticality}</TableCell>
                      <TableCell>{project.techStackJson ? "Hazır" : "İşleniyor..."}</TableCell>
                      <TableCell>
                        <LastScanCell projectId={project.id} />
                      </TableCell>
                    </TableRow>
                  ))
                )}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      )}
    </div>
  );
}
