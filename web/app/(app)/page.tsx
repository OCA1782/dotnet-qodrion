"use client";

import Link from "next/link";
import { useState } from "react";
import { useRouter } from "next/navigation";
import { CheckCircle2, FolderGit2, Loader2 } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { SortableTableHead } from "@/components/ui/sortable-table-head";
import { StatTile } from "@/components/ui/stat-tile";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { TablePagination } from "@/components/ui/table-pagination";
import { LastScanCell } from "@/components/projects/last-scan-cell";
import { clearToken } from "@/lib/auth";
import { canManageProjects } from "@/lib/roles";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useProjects } from "@/lib/queries/use-projects";
import { useTableControls } from "@/lib/use-table-controls";
import type { ProjectResponse } from "@/lib/api";

const ALL = "all";
const CRITICALITY_OPTIONS = ["Low", "Normal", "High", "Critical"];

function projectSortValue(project: ProjectResponse, key: string): string | number {
  switch (key) {
    case "name":
      return project.name.toLowerCase();
    case "domain":
      return project.domain;
    case "criticality":
      return CRITICALITY_OPTIONS.indexOf(project.criticality);
    case "techStack":
      return project.techStackJson ? 1 : 0;
    default:
      return "";
  }
}

export default function ProjectListPage() {
  const router = useRouter();
  const [criticalityFilter, setCriticalityFilter] = useState(ALL);
  const projectsQuery = useProjects();
  const currentUser = useCurrentUser();

  const projects = projectsQuery.data?.ok ? (projectsQuery.data.data ?? []) : [];
  const criticalityFiltered =
    criticalityFilter === ALL ? projects : projects.filter((p) => p.criticality === criticalityFilter);

  const table = useTableControls(criticalityFiltered, {
    searchFields: (project) => [project.name, project.domain],
    defaultSortKey: "name",
    getSortValue: projectSortValue,
  });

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
        <div className="mb-4 flex flex-wrap items-center gap-2">
          <Input
            placeholder="Proje adı veya domain'e göre ara..."
            value={table.search}
            onChange={(event) => table.setSearch(event.target.value)}
            className="max-w-sm"
          />
          <Select value={criticalityFilter} onValueChange={setCriticalityFilter}>
            <SelectTrigger className="w-40">
              <SelectValue placeholder="Kritiklik" />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value={ALL}>Tüm Kritiklik</SelectItem>
              {CRITICALITY_OPTIONS.map((c) => (
                <SelectItem key={c} value={c}>
                  {c}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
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
                  <SortableTableHead label="Ad" sortKey="name" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                  <SortableTableHead label="Domain" sortKey="domain" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                  <SortableTableHead label="Kritiklik" sortKey="criticality" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                  <SortableTableHead
                    label={
                      <span className="inline-flex items-center gap-1">
                        Tech Stack
                        <InfoHint text="Proje eklendiğinde arka planda otomatik çalışan bir 'fingerprint' taraması, .csproj/web.config gibi dosyalara bakarak teknoloji yığınını tespit eder. 'İşleniyor...' birkaç saniye sürebilir." />
                      </span>
                    }
                    sortKey="techStack"
                    activeSortKey={table.sortKey}
                    sortDirection={table.sortDirection}
                    onSort={table.toggleSort}
                  />
                  <TableHead>
                    <span className="inline-flex items-center gap-1">
                      Son Scan
                      <InfoHint text="En son tamamlanan taramanın Gate sonucu (Pass/Warn/Block) ve risk skoru. Tıklayınca tüm tarama geçmişine gidersiniz." />
                    </span>
                  </TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {table.rows.length === 0 ? (
                  <TableRow>
                    <TableCell colSpan={5} className="text-center text-sm text-muted-foreground">
                      Filtreyle eşleşen proje yok.
                    </TableCell>
                  </TableRow>
                ) : (
                  table.rows.map((project) => (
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
            <TablePagination
              page={table.page}
              totalPages={table.totalPages}
              totalCount={table.totalCount}
              pageSize={table.pageSize}
              onPageChange={table.setPage}
              onPageSizeChange={table.setPageSize}
              itemLabel="proje"
            />
          </CardContent>
        </Card>
      )}
    </div>
  );
}
