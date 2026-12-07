"use client";

import Link from "next/link";
import { useState } from "react";
import type { FormEvent } from "react";
import { useRouter } from "next/navigation";
import { CheckCircle2, FolderGit2, Loader2, ScanSearch } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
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
import { canManageProjects, isAdmin } from "@/lib/roles";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useProjectScanCounts } from "@/lib/queries/use-project-scans";
import { useDeleteProject, useProjects, useUpdateProject, useUpdateProjectStatus } from "@/lib/queries/use-projects";
import { useTableControls } from "@/lib/use-table-controls";
import type { ProjectResponse } from "@/lib/api";
import { CriticalityBadge } from "@/components/findings/severity-badge";

const ALL = "all";
const CRITICALITY_OPTIONS = ["Low", "Normal", "High", "Critical"];
const DOMAIN_OPTIONS = ["ECommerce", "Fintech", "InternalTool", "PublicApi", "Backoffice", "Other"];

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
    case "status":
      return project.status;
    default:
      return "";
  }
}

export default function ProjectListPage() {
  const router = useRouter();
  const [criticalityFilter, setCriticalityFilter] = useState(ALL);
  const [statusFilter, setStatusFilter] = useState(ALL);
  const projectsQuery = useProjects();
  const currentUser = useCurrentUser();

  const projects = projectsQuery.data?.ok ? (projectsQuery.data.data ?? []) : [];
  const criticalityFiltered =
    criticalityFilter === ALL ? projects : projects.filter((p) => p.criticality === criticalityFilter);
  const statusFiltered =
    statusFilter === ALL ? criticalityFiltered : criticalityFiltered.filter((p) => p.status === statusFilter);

  const table = useTableControls(statusFiltered, {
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

  // "Sıradaki adım" yönlendirmesi: aktif, tech stack'i hazır ve KESİN olarak hiç taranmamış projeler.
  const scanCounts = useProjectScanCounts(projects.map((p) => p.id));
  const awaitingScan = projects.filter(
    (p) => p.status !== "Archived" && p.techStackJson && scanCounts.get(p.id) === 0,
  );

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
        <div className="mb-8 grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <StatTile label="Toplam Proje" value={projects.length} icon={FolderGit2} tone="primary" variant="vivid" />
          <StatTile
            label="Hazır"
            value={readyCount}
            icon={CheckCircle2}
            tone="success"
            variant="vivid"
            hint="Teknoloji analizi bitti, taranabilir"
          />
          <StatTile
            label="İşleniyor"
            value={processingCount}
            icon={Loader2}
            tone="warning"
            variant="vivid"
            hint="Teknoloji analizi sürüyor"
          />
          <StatTile
            label="Tarama Bekliyor"
            value={awaitingScan.length}
            icon={ScanSearch}
            tone="info"
            variant="vivid"
            hint={awaitingScan.length > 0 ? "Sıradaki adım: ilk taramayı başlatın" : "Taranmamış proje yok"}
          />
        </div>
      )}

      {awaitingScan.length > 0 && (
        <Card className="mb-6 border-sky-500/40 bg-sky-500/[0.05]">
          <CardContent className="flex flex-wrap items-center justify-between gap-4">
            <div className="flex min-w-0 items-start gap-3">
              <ScanSearch className="mt-0.5 size-5 shrink-0 text-sky-600" />
              <div>
                <p className="font-medium">
                  Sıradaki adım: {awaitingScan.length === 1 ? `"${awaitingScan[0].name}" projesini` : `${awaitingScan.length} projeyi`} taratın
                </p>
                <p className="text-sm text-muted-foreground">
                  {awaitingScan.length === 1 ? "Bu proje" : "Bu projeler"} henüz hiç taranmadı; bulgular, risk skoru ve rapor
                  ilk taramadan sonra oluşur. Taramayı başlatmak için satırdaki <strong>Tarama Başlat</strong> düğmesini kullanın.
                </p>
              </div>
            </div>
            {canCreateProject && awaitingScan.length === 1 && (
              <Button asChild>
                <Link href={`/projects/${awaitingScan[0].id}/scan/new`}>Taramayı Başlat →</Link>
              </Button>
            )}
          </CardContent>
        </Card>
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
          <Select value={statusFilter} onValueChange={setStatusFilter}>
            <SelectTrigger className="w-36">
              <SelectValue placeholder="Durum" />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value={ALL}>Tüm Durumlar</SelectItem>
              <SelectItem value="Active">Aktif</SelectItem>
              <SelectItem value="Archived">Arşivlenmiş</SelectItem>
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
                        <InfoHint text="Proje eklendiğinde arka planda otomatik çalışan bir 'fingerprint' taraması, .csproj/web.config gibi dosyalara bakarak teknoloji yığınını tespit eder. 'İşleniyor...' birkaç saniye sürebilir. 'Hazır', projenin tanındığı ve taramaya hazır olduğu anlamına gelir — bulgular ancak 'Tarama Başlat' ile ilk tarama yapıldıktan sonra oluşur." />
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
                  <SortableTableHead label="Durum" sortKey="status" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                  <TableHead className="text-right">İşlemler</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {table.rows.length === 0 ? (
                  <TableRow>
                    <TableCell colSpan={7} className="text-center text-sm text-muted-foreground">
                      Filtreyle eşleşen proje yok.
                    </TableCell>
                  </TableRow>
                ) : (
                  table.rows.map((project) => (
                    <ProjectRow
                      key={project.id}
                      project={project}
                      canManage={!!canCreateProject}
                      canDelete={isAdmin(currentUser.data?.ok ? currentUser.data.data?.role : undefined)}
                      unscanned={scanCounts.get(project.id) === 0}
                    />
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

function ProjectRow({
  project,
  canManage,
  canDelete,
  unscanned,
}: {
  project: ProjectResponse;
  canManage: boolean;
  canDelete: boolean;
  unscanned: boolean;
}) {
  const updateStatus = useUpdateProjectStatus();
  const deleteProject = useDeleteProject();
  const [editOpen, setEditOpen] = useState(false);
  const [deleteOpen, setDeleteOpen] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const isArchived = project.status === "Archived";

  async function handleStatusToggle() {
    setError(null);
    const result = await updateStatus.mutateAsync({ id: project.id, status: isArchived ? "Active" : "Archived" });
    if (!result.ok) {
      setError(result.message ?? "Durum güncellenemedi.");
    }
  }

  async function handleDelete() {
    setError(null);
    const result = await deleteProject.mutateAsync(project.id);
    if (!result.ok) {
      setError(result.message ?? "Proje silinemedi.");
      return;
    }
    setDeleteOpen(false);
  }

  return (
    <TableRow className={isArchived ? "opacity-60" : undefined}>
      <TableCell className="font-medium">
        <Link href={`/projects/${project.id}`} className="hover:underline">
          {project.name}
        </Link>
      </TableCell>
      <TableCell>{project.domain}</TableCell>
      <TableCell>
        <CriticalityBadge criticality={project.criticality} />
      </TableCell>
      <TableCell>{project.techStackJson ? "Hazır" : "İşleniyor..."}</TableCell>
      <TableCell>
        <LastScanCell projectId={project.id} />
      </TableCell>
      <TableCell>
        <Badge variant={isArchived ? "secondary" : "outline"}>{isArchived ? "Arşivlenmiş" : "Aktif"}</Badge>
      </TableCell>
      <TableCell className="text-right">
        <div className="flex items-center justify-end gap-2">
          <Button asChild size="sm" variant="outline">
            <Link href={`/projects/${project.id}`}>Detay</Link>
          </Button>
          {canManage && (
            <>
              <Button asChild size="sm" variant={unscanned && !isArchived ? "default" : "outline"} disabled={isArchived}>
                <Link
                  href={`/projects/${project.id}/scan/new`}
                  aria-disabled={isArchived}
                  tabIndex={isArchived ? -1 : undefined}
                  className={isArchived ? "pointer-events-none" : undefined}
                >
                  Tarama Başlat
                </Link>
              </Button>
              <Button size="sm" variant="outline" onClick={() => setEditOpen(true)}>
                Düzenle
              </Button>
              <Button size="sm" variant="outline" onClick={handleStatusToggle} disabled={updateStatus.isPending}>
                {isArchived ? "Aktif Et" : "Arşivle"}
              </Button>
            </>
          )}
          {canDelete && (
            <Button size="sm" variant="destructive" onClick={() => setDeleteOpen(true)}>
              Sil
            </Button>
          )}
        </div>
        {(canManage || canDelete) && error && !deleteOpen && <p className="mt-1 text-xs text-destructive">{error}</p>}
        {canDelete && (
          <Dialog open={deleteOpen} onOpenChange={setDeleteOpen}>
            <DialogContent>
              <DialogHeader>
                <DialogTitle>Projeyi sil</DialogTitle>
              </DialogHeader>
              <p className="text-sm">
                <strong>{project.name}</strong> projesi <strong>kalıcı olarak</strong> silinecek: tüm taramaları, bulguları,
                raporları ve düzeltme planları da gider. Bu işlem geri alınamaz.
              </p>
              <p className="text-sm text-muted-foreground">
                Verileri korumak istiyorsanız silmek yerine <em>Arşivle</em>yin; arşivlenen proje sonradan Aktif Et ile geri
                getirilebilir.
              </p>
              {error && <p className="text-sm text-destructive">{error}</p>}
              <DialogFooter>
                <Button variant="outline" onClick={() => setDeleteOpen(false)} disabled={deleteProject.isPending}>
                  Vazgeç
                </Button>
                <Button variant="destructive" onClick={handleDelete} disabled={deleteProject.isPending}>
                  {deleteProject.isPending ? "Siliniyor..." : "Evet, kalıcı olarak sil"}
                </Button>
              </DialogFooter>
            </DialogContent>
          </Dialog>
        )}
        {canManage && (
          <Dialog open={editOpen} onOpenChange={setEditOpen}>
            <DialogContent>
              <EditProjectForm project={project} onSuccess={() => setEditOpen(false)} />
            </DialogContent>
          </Dialog>
        )}
      </TableCell>
    </TableRow>
  );
}

function EditProjectForm({ project, onSuccess }: { project: ProjectResponse; onSuccess: () => void }) {
  const updateProject = useUpdateProject();
  const [name, setName] = useState(project.name);
  const [domain, setDomain] = useState(project.domain);
  const [criticality, setCriticality] = useState(project.criticality);
  const [ignoreRulesText, setIgnoreRulesText] = useState((project.ignoreRules ?? []).join(", "));
  const [error, setError] = useState<string | null>(null);

  async function handleSubmit(e: FormEvent) {
    e.preventDefault();
    setError(null);

    const ignoreRules = ignoreRulesText
      .split(",")
      .map((rule) => rule.trim())
      .filter((rule) => rule.length > 0);

    const result = await updateProject.mutateAsync({ id: project.id, name, domain, criticality, ignoreRules });
    if (!result.ok) {
      setError(result.message ?? "Proje güncellenemedi.");
      return;
    }

    onSuccess();
  }

  return (
    <form onSubmit={handleSubmit} className="flex flex-col gap-4">
      <DialogHeader>
        <DialogTitle>Projeyi Düzenle</DialogTitle>
      </DialogHeader>

      <label className="flex flex-col gap-1 text-sm">
        Proje adı
        <Input value={name} onChange={(e) => setName(e.target.value)} required />
      </label>

      <label className="flex flex-col gap-1 text-sm">
        Domain
        <Select value={domain} onValueChange={setDomain}>
          <SelectTrigger className="w-full">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {DOMAIN_OPTIONS.map((option) => (
              <SelectItem key={option} value={option}>
                {option}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </label>

      <label className="flex flex-col gap-1 text-sm">
        <span className="inline-flex items-center gap-1">
          Kritiklik
          <InfoHint text="Risk skorundaki 'Business Criticality' faktörünü doğrudan belirler (Low=25, Normal=50, High=75, Critical=100)." />
        </span>
        <Select value={criticality} onValueChange={setCriticality}>
          <SelectTrigger className="w-full">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {CRITICALITY_OPTIONS.map((option) => (
              <SelectItem key={option} value={option}>
                {option}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </label>

      <label className="flex flex-col gap-1 text-sm">
        <span className="inline-flex items-center gap-1">
          Ignore rules (virgülle ayrılmış)
          <InfoHint text="Tarama sırasında atlanacak klasör/dosya adı parçaları." />
        </span>
        <Input value={ignoreRulesText} onChange={(e) => setIgnoreRulesText(e.target.value)} />
      </label>

      {error && (
        <Alert variant="destructive">
          <AlertDescription>{error}</AlertDescription>
        </Alert>
      )}

      <DialogFooter>
        <Button type="submit" disabled={updateProject.isPending}>
          {updateProject.isPending ? "Kaydediliyor..." : "Kaydet"}
        </Button>
      </DialogFooter>
    </form>
  );
}
