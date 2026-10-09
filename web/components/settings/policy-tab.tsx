"use client";

import { useState } from "react";
import { ShieldCheck, UserCog } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { SortableTableHead } from "@/components/ui/sortable-table-head";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { TablePagination } from "@/components/ui/table-pagination";
import { PolicyRuleDiffTable } from "@/components/settings/policy-rule-diff-table";
import { useTableControls } from "@/lib/use-table-controls";
import {
  exportPolicyPack,
  type ActivePolicyResponse,
  type PolicyChangeRequestResponse,
  type PolicyPackSummaryResponse,
  type PolicyRuleResponse,
} from "@/lib/api";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import {
  useActivatePolicyPack,
  useActivePolicy,
  useApprovePolicyChangeRequest,
  useImportPolicyPack,
  usePolicyChangeRequests,
  usePolicyPackDiff,
  usePolicyPacks,
  usePreviewPolicyPackDiff,
  useProposePackActivation,
  useProposeRuleToggle,
  useRejectPolicyChangeRequest,
  useUpdatePolicyRule,
} from "@/lib/queries/use-policy";

const ALL = "all";
const CATEGORY_OPTIONS = ["Architecture", "Security", "ConfigDependency", "Maintainability", "Test", "DockerCi", "Legacy"];
const SEVERITY_OPTIONS = ["Critical", "High", "Medium", "Low"];

function ruleSortValue(rule: PolicyRuleResponse, key: string): string | number {
  switch (key) {
    case "ruleId":
      return rule.ruleId;
    case "category":
      return rule.category;
    case "severity":
      return rule.severity;
    case "title":
      return rule.title.toLowerCase();
    case "isEnabled":
      return rule.isEnabled ? 1 : 0;
    default:
      return "";
  }
}

const CHANGE_TYPE_LABELS: Record<string, string> = {
  RuleToggle: "Kural Aç/Kapa",
  PackActivation: "Pack Aktivasyonu",
};

const STATUS_LABELS: Record<string, string> = {
  Pending: "Beklemede",
  Approved: "Onaylandı",
  Rejected: "Reddedildi",
};

export function PolicyTab() {
  const currentUser = useCurrentUser();
  const role = currentUser.data?.ok ? currentUser.data.data?.role : undefined;
  const isAdmin = role === "Admin";
  const isReviewer = role === "Reviewer";
  const isApprover = role === "Approver";

  const policyQuery = useActivePolicy();

  return (
    <div className="flex flex-col gap-6">
      <GuideBanner
        items={[
          { term: "Admin", description: "Değişiklikleri doğrudan uygular.", icon: ShieldCheck },
          {
            term: "Reviewer",
            description:
              "Değişikliği yalnızca önerebilir — öneri \"Bekleyen Öneriler\" listesinde bir Admin/Approver'ın onayını bekler (isteğe bağlı olarak birden fazla onay — N-of-M — istenebilir).",
            icon: UserCog,
          },
        ]}
      >
        <p>Hangi kuralların taramalarda çalışacağını ve hangi policy pack&apos;in aktif olduğunu yönetir.</p>
      </GuideBanner>

      <PackManagementSection isAdmin={isAdmin} isReviewer={isReviewer} />

      <div>
        <h3 className="mb-2 text-sm font-medium text-muted-foreground">Aktif Pack Kuralları</h3>
        {policyQuery.isLoading ? (
          <Skeleton className="h-40 w-full" />
        ) : !policyQuery.data?.ok || !policyQuery.data.data ? (
          <Alert variant="destructive">
            <AlertDescription>{policyQuery.data?.message ?? "Policy yüklenemedi."}</AlertDescription>
          </Alert>
        ) : (
          <RulesTable policy={policyQuery.data.data} isAdmin={isAdmin} isReviewer={isReviewer} />
        )}
      </div>

      <ChangeRequestsSection canReview={isAdmin || isApprover} />
    </div>
  );
}

function RulesTable({
  policy,
  isAdmin,
  isReviewer,
}: {
  policy: ActivePolicyResponse;
  isAdmin: boolean;
  isReviewer: boolean;
}) {
  const [categoryFilter, setCategoryFilter] = useState(ALL);
  const [severityFilter, setSeverityFilter] = useState(ALL);
  const [statusFilter, setStatusFilter] = useState(ALL);

  const filtered = policy.rules
    .filter((r) => categoryFilter === ALL || r.category === categoryFilter)
    .filter((r) => severityFilter === ALL || r.severity === severityFilter)
    .filter((r) => statusFilter === ALL || (statusFilter === "enabled" ? r.isEnabled : !r.isEnabled));

  const table = useTableControls(filtered, {
    searchFields: (rule) => [rule.ruleId, rule.title],
    defaultSortKey: "ruleId",
    getSortValue: ruleSortValue,
    pageSize: 10,
  });

  return (
    <div className="flex flex-col gap-2">
      <p className="text-sm text-muted-foreground">
        Aktif pack: <span className="font-medium text-foreground">{policy.name}</span> (v{policy.version})
      </p>

      <div className="flex flex-wrap items-center gap-2">
        <Input
          placeholder="Rule ID veya başlığa göre ara..."
          value={table.search}
          onChange={(e) => table.setSearch(e.target.value)}
          className="w-56"
        />
        <Select value={categoryFilter} onValueChange={setCategoryFilter}>
          <SelectTrigger className="w-40">
            <SelectValue placeholder="Category" />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value={ALL}>Tüm Category</SelectItem>
            {CATEGORY_OPTIONS.map((c) => (
              <SelectItem key={c} value={c}>
                {c}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <Select value={severityFilter} onValueChange={setSeverityFilter}>
          <SelectTrigger className="w-36">
            <SelectValue placeholder="Severity" />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value={ALL}>Tüm Severity</SelectItem>
            {SEVERITY_OPTIONS.map((s) => (
              <SelectItem key={s} value={s}>
                {s}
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
            <SelectItem value="enabled">Enabled</SelectItem>
            <SelectItem value="disabled">Disabled</SelectItem>
          </SelectContent>
        </Select>
      </div>

      <Card>
        <CardContent className="px-0">
          <Table>
            <TableHeader>
              <TableRow>
                <SortableTableHead label="Rule ID" sortKey="ruleId" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                <SortableTableHead label="Category" sortKey="category" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                <SortableTableHead label="Severity" sortKey="severity" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                <SortableTableHead label="Title" sortKey="title" activeSortKey={table.sortKey} sortDirection={table.sortDirection} onSort={table.toggleSort} />
                <SortableTableHead
                  label={
                    <span className="inline-flex items-center gap-1">
                      Durum
                      <InfoHint text="Disabled bir kural, bundan SONRA tamamlanan taramalarda bulgu üretmeye devam eder ama bu bulgular veritabanına yazılmaz ve risk skoruna dahil edilmez. Geçmiş taramalardaki bulgular geriye dönük silinmez." />
                    </span>
                  }
                  sortKey="isEnabled"
                  activeSortKey={table.sortKey}
                  sortDirection={table.sortDirection}
                  onSort={table.toggleSort}
                />
                {(isAdmin || isReviewer) && <TableHead className="text-right">Aksiyon</TableHead>}
              </TableRow>
            </TableHeader>
            <TableBody>
              {table.rows.length === 0 ? (
                <TableRow>
                  <TableCell colSpan={isAdmin || isReviewer ? 6 : 5} className="text-center text-sm text-muted-foreground">
                    Filtreyle eşleşen kural yok.
                  </TableCell>
                </TableRow>
              ) : (
                table.rows.map((rule) => <RuleRow key={rule.id} rule={rule} isAdmin={isAdmin} isReviewer={isReviewer} />)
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
            itemLabel="kural"
          />
        </CardContent>
      </Card>
    </div>
  );
}

function RuleRow({ rule, isAdmin, isReviewer }: { rule: PolicyRuleResponse; isAdmin: boolean; isReviewer: boolean }) {
  const updateRule = useUpdatePolicyRule();
  const proposeToggle = useProposeRuleToggle();
  const [disabling, setDisabling] = useState(false);
  const [reason, setReason] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [proposed, setProposed] = useState(false);
  // QODR-0116 — "N-of-M" onay: boş bırakılırsa varsayılan 1 (tek onaylı, geriye dönük uyumlu).
  const [requiredApprovalCount, setRequiredApprovalCount] = useState("");

  function parsedRequiredApprovalCount() {
    const trimmed = requiredApprovalCount.trim();
    return trimmed === "" ? undefined : Number(trimmed);
  }

  async function handleEnable() {
    setError(null);
    const result = await updateRule.mutateAsync({ ruleId: rule.ruleId, isEnabled: true });
    if (!result.ok) {
      setError(result.message ?? "Kural etkinleştirilemedi.");
    }
  }

  async function handleConfirmDisable() {
    setError(null);
    if (!reason.trim()) {
      setError("Devre dışı bırakmak için bir gerekçe gereklidir.");
      return;
    }
    const result = await updateRule.mutateAsync({ ruleId: rule.ruleId, isEnabled: false, reason: reason.trim() });
    if (!result.ok) {
      setError(result.message ?? "Kural devre dışı bırakılamadı.");
      return;
    }
    setDisabling(false);
    setReason("");
  }

  async function handleProposeEnable() {
    setError(null);
    const result = await proposeToggle.mutateAsync({
      ruleId: rule.ruleId,
      isEnabled: true,
      requiredApprovalCount: parsedRequiredApprovalCount(),
    });
    if (!result.ok) {
      setError(result.message ?? "Öneri oluşturulamadı.");
      return;
    }
    setProposed(true);
  }

  async function handleProposeDisable() {
    setError(null);
    if (!reason.trim()) {
      setError("Devre dışı bırakmayı önermek için bir gerekçe gereklidir.");
      return;
    }
    const result = await proposeToggle.mutateAsync({
      ruleId: rule.ruleId,
      isEnabled: false,
      reason: reason.trim(),
      requiredApprovalCount: parsedRequiredApprovalCount(),
    });
    if (!result.ok) {
      setError(result.message ?? "Öneri oluşturulamadı.");
      return;
    }
    setDisabling(false);
    setReason("");
    setProposed(true);
  }

  return (
    <TableRow>
      <TableCell className="font-mono text-xs">{rule.ruleId}</TableCell>
      <TableCell>{rule.category}</TableCell>
      <TableCell>{rule.severity}</TableCell>
      <TableCell className="max-w-64 truncate">{rule.title}</TableCell>
      <TableCell>
        <Badge variant={rule.isEnabled ? "outline" : "secondary"}>
          {rule.isEnabled ? "Enabled" : "Disabled"}
        </Badge>
        {!rule.isEnabled && rule.disabledReason && (
          <p className="mt-1 text-xs text-muted-foreground">{rule.disabledReason}</p>
        )}
        {error && <p className="mt-1 text-xs text-destructive">{error}</p>}
        {proposed && <p className="mt-1 text-xs text-muted-foreground">Öneri gönderildi, onay bekliyor.</p>}
      </TableCell>
      {isAdmin && (
        <TableCell className="text-right">
          {!disabling ? (
            rule.isEnabled ? (
              <Button size="sm" variant="outline" onClick={() => setDisabling(true)}>
                Disable
              </Button>
            ) : (
              <Button size="sm" variant="outline" onClick={handleEnable} disabled={updateRule.isPending}>
                Enable
              </Button>
            )
          ) : (
            <div className="flex items-center justify-end gap-2">
              <Input value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Gerekçe" className="h-8 w-48" />
              <Button size="sm" variant="outline" onClick={() => setDisabling(false)}>
                Vazgeç
              </Button>
              <Button size="sm" variant="destructive" onClick={handleConfirmDisable} disabled={updateRule.isPending}>
                Onayla
              </Button>
            </div>
          )}
        </TableCell>
      )}
      {isReviewer && (
        <TableCell className="text-right">
          <div className="flex flex-col items-end gap-1">
            <div className="flex items-center gap-1">
              <span className="text-xs text-muted-foreground">Gerekli onay</span>
              <Input
                type="number"
                min={1}
                max={10}
                value={requiredApprovalCount}
                onChange={(e) => setRequiredApprovalCount(e.target.value)}
                placeholder="1"
                className="h-7 w-14 text-xs"
              />
            </div>
            {!disabling ? (
              rule.isEnabled ? (
                <Button size="sm" variant="outline" onClick={() => setDisabling(true)} disabled={proposeToggle.isPending}>
                  Devre Dışı Bırakmayı Öner
                </Button>
              ) : (
                <Button size="sm" variant="outline" onClick={handleProposeEnable} disabled={proposeToggle.isPending}>
                  Etkinleştirmeyi Öner
                </Button>
              )
            ) : (
              <div className="flex items-center justify-end gap-2">
                <Input value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Gerekçe" className="h-8 w-48" />
                <Button size="sm" variant="outline" onClick={() => setDisabling(false)}>
                  Vazgeç
                </Button>
                <Button size="sm" variant="secondary" onClick={handleProposeDisable} disabled={proposeToggle.isPending}>
                  Öner
                </Button>
              </div>
            )}
          </div>
        </TableCell>
      )}
    </TableRow>
  );
}

function PackManagementSection({ isAdmin, isReviewer }: { isAdmin: boolean; isReviewer: boolean }) {
  const packsQuery = usePolicyPacks();
  const activatePack = useActivatePolicyPack();
  const proposeActivation = useProposePackActivation();
  const importPack = useImportPolicyPack();
  const previewDiff = usePreviewPolicyPackDiff();
  const [yaml, setYaml] = useState("");
  const [importError, setImportError] = useState<string | null>(null);
  const [previewError, setPreviewError] = useState<string | null>(null);
  const [exported, setExported] = useState<{ packId: string; text: string } | null>(null);
  const [exportError, setExportError] = useState<string | null>(null);
  // QODR-0116 — "N-of-M" onay: pack başına opsiyonel gerekli onay sayısı (boş = 1).
  const [requiredApprovalCounts, setRequiredApprovalCounts] = useState<Record<string, string>>({});

  if (packsQuery.isLoading) {
    return <Skeleton className="h-24 w-full" />;
  }

  if (!packsQuery.data?.ok || !packsQuery.data.data) {
    return null;
  }

  const packs = packsQuery.data.data;

  async function handleActivate(id: string) {
    await activatePack.mutateAsync(id);
  }

  async function handleProposeActivation(id: string) {
    const raw = requiredApprovalCounts[id]?.trim();
    await proposeActivation.mutateAsync({
      policyPackId: id,
      requiredApprovalCount: raw ? Number(raw) : undefined,
    });
  }

  async function handleExport(id: string) {
    setExportError(null);
    const result = await exportPolicyPack(id);
    if (!result.ok || result.text === null) {
      setExportError(result.message ?? "Pack dışa aktarılamadı.");
      return;
    }
    setExported({ packId: id, text: result.text });
  }

  async function handlePreview() {
    setPreviewError(null);
    previewDiff.reset();
    if (!yaml.trim()) {
      setPreviewError("Önizlemek için bir YAML gövdesi gereklidir.");
      return;
    }
    const result = await previewDiff.mutateAsync(yaml);
    if (!result.ok) {
      setPreviewError(result.message ?? "Önizleme oluşturulamadı.");
    }
  }

  async function handleImport() {
    setImportError(null);
    if (!yaml.trim()) {
      setImportError("İçe aktarmak için bir YAML gövdesi gereklidir.");
      return;
    }
    const result = await importPack.mutateAsync(yaml);
    if (!result.ok) {
      setImportError(result.message ?? "Pack içe aktarılamadı.");
      return;
    }
    setYaml("");
    previewDiff.reset();
  }

  return (
    <div className="flex flex-col gap-2">
      <h3 className="text-sm font-medium text-muted-foreground">Policy Pack&apos;leri</h3>

      <Card>
        <CardContent className="px-0">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Ad</TableHead>
                <TableHead>Sürüm</TableHead>
                <TableHead>Durum</TableHead>
                <TableHead className="text-right">Aksiyon</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {packs.map((pack) => (
                <TableRow key={pack.id}>
                  <TableCell>{pack.name}</TableCell>
                  <TableCell>{pack.version}</TableCell>
                  <TableCell>
                    <Badge variant={pack.isActive ? "default" : "outline"}>{pack.isActive ? "Aktif" : "Pasif"}</Badge>
                  </TableCell>
                  <TableCell className="text-right">
                    <div className="flex items-center justify-end gap-2">
                      {isAdmin && (
                        <Button size="sm" variant="outline" onClick={() => handleExport(pack.id)}>
                          Dışa Aktar
                        </Button>
                      )}
                      {isAdmin && !pack.isActive && (
                        <Button size="sm" onClick={() => handleActivate(pack.id)} disabled={activatePack.isPending}>
                          Aktive Et
                        </Button>
                      )}
                      {isReviewer && !pack.isActive && (
                        <>
                          <Input
                            type="number"
                            min={1}
                            max={10}
                            value={requiredApprovalCounts[pack.id] ?? ""}
                            onChange={(e) =>
                              setRequiredApprovalCounts((prev) => ({ ...prev, [pack.id]: e.target.value }))
                            }
                            placeholder="1"
                            title="Gerekli onay sayısı"
                            className="h-8 w-14 text-xs"
                          />
                          <Button
                            size="sm"
                            variant="secondary"
                            onClick={() => handleProposeActivation(pack.id)}
                            disabled={proposeActivation.isPending}
                          >
                            Aktivasyon Öner
                          </Button>
                        </>
                      )}
                    </div>
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </CardContent>
      </Card>

      {exportError && (
        <Alert variant="destructive">
          <AlertDescription>{exportError}</AlertDescription>
        </Alert>
      )}

      {exported && (
        <div className="flex flex-col gap-1">
          <div className="flex items-center justify-between">
            <p className="text-xs text-muted-foreground">Dışa aktarılan YAML</p>
            <Button size="sm" variant="ghost" onClick={() => setExported(null)}>
              Kapat
            </Button>
          </div>
          <pre className="max-h-64 overflow-auto rounded-md border bg-muted p-3 text-xs">{exported.text}</pre>
        </div>
      )}

      {isAdmin && (
        <div className="flex flex-col gap-2 pt-2">
          <p className="inline-flex items-center gap-1 text-sm font-medium text-muted-foreground">
            Yeni Pack İçe Aktar
            <InfoHint text="Yerleşik 36 kuralın yanına kendi kurallarınızı eklemek için bir YAML policy pack tanımlayın (ruleId/category/severity/title/enabled alanları). 'Önizle' ile aktif pack'e göre farkı görün, ardından 'İçe Aktar'la kaydedin — içe aktarmak paketi otomatik aktif etmez, ayrıca 'Aktive Et' gerekir." />
          </p>
          <textarea
            value={yaml}
            onChange={(e) => setYaml(e.target.value)}
            placeholder={"name: My Custom Pack\nversion: \"1.0\"\nrules:\n  - ruleId: QD-CUSTOM-001\n    category: Security\n    severity: High\n    title: ...\n    enabled: true"}
            rows={8}
            className="border-input w-full rounded-md border bg-transparent px-3 py-2 font-mono text-xs shadow-xs outline-none focus-visible:border-ring focus-visible:ring-ring/50 focus-visible:ring-[3px]"
          />
          {previewError && <p className="text-xs text-destructive">{previewError}</p>}
          <div className="flex gap-2">
            <Button size="sm" variant="outline" onClick={handlePreview} disabled={previewDiff.isPending}>
              Önizle
            </Button>
            <Button size="sm" onClick={handleImport} disabled={importPack.isPending}>
              İçe Aktar
            </Button>
          </div>
          {importError && <p className="text-xs text-destructive">{importError}</p>}

          {previewDiff.data?.ok && previewDiff.data.data && (
            <div className="flex flex-col gap-1 pt-2">
              <p className="text-xs text-muted-foreground">
                Aktif pack&apos;e göre değişiklikler (bu görev henüz içe aktarılmadı):
              </p>
              <Card>
                <CardContent className="px-0">
                  <PolicyRuleDiffTable entries={previewDiff.data.data} />
                </CardContent>
              </Card>
            </div>
          )}
        </div>
      )}
    </div>
  );
}

function ChangeRequestsSection({ canReview }: { canReview: boolean }) {
  const query = usePolicyChangeRequests();

  return (
    <div>
      <h3 className="mb-2 inline-flex items-center gap-1 text-sm font-medium text-muted-foreground">
        Bekleyen Öneriler
        <InfoHint text="Reviewer rolünün önerdiği kural aç/kapa veya pack aktivasyon talepleri burada listelenir. Onaylamak/reddetmek için Admin veya Approver rolü gerekir; birden fazla onay isteniyorsa (N-of-M), öneri gerekli sayıya ulaşana kadar 'Beklemede' kalır." />
      </h3>
      {query.isLoading ? (
        <Skeleton className="h-24 w-full" />
      ) : !query.data?.ok || !query.data.data ? (
        <Alert variant="destructive">
          <AlertDescription>{query.data?.message ?? "Öneriler yüklenemedi."}</AlertDescription>
        </Alert>
      ) : query.data.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">Bekleyen öneri yok.</p>
      ) : (
        <Card>
          <CardContent className="px-0">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Tür</TableHead>
                  <TableHead>Hedef</TableHead>
                  <TableHead>Durum</TableHead>
                  <TableHead>Oluşturulma</TableHead>
                  {canReview && <TableHead className="text-right">Aksiyon</TableHead>}
                </TableRow>
              </TableHeader>
              <TableBody>
                {query.data.data.map((request) => (
                  <ChangeRequestRow key={request.id} request={request} canReview={canReview} />
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      )}
    </div>
  );
}

function ChangeRequestRow({ request, canReview }: { request: PolicyChangeRequestResponse; canReview: boolean }) {
  const approve = useApprovePolicyChangeRequest();
  const reject = useRejectPolicyChangeRequest();
  const [rejecting, setRejecting] = useState(false);
  const [reason, setReason] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [showDiff, setShowDiff] = useState(false);

  const isPending = request.status === "Pending";
  const diffQuery = usePolicyPackDiff(
    showDiff && request.type === "PackActivation" ? request.targetId : null,
  );

  async function handleApprove() {
    setError(null);
    const result = await approve.mutateAsync(request.id);
    if (!result.ok) {
      setError(result.message ?? "Öneri onaylanamadı.");
    }
  }

  async function handleConfirmReject() {
    setError(null);
    if (!reason.trim()) {
      setError("Reddetmek için bir gerekçe gereklidir.");
      return;
    }
    const result = await reject.mutateAsync({ id: request.id, reason: reason.trim() });
    if (!result.ok) {
      setError(result.message ?? "Öneri reddedilemedi.");
      return;
    }
    setRejecting(false);
    setReason("");
  }

  return (
    <>
      <TableRow>
        <TableCell>{CHANGE_TYPE_LABELS[request.type] ?? request.type}</TableCell>
        <TableCell className="text-xs">
          {request.type === "RuleToggle" ? (
            <span>
              <span className="font-mono">{request.targetId}</span>
              {request.ruleTitle && <span className="text-muted-foreground"> — {request.ruleTitle}</span>}
              {request.proposedIsEnabled !== null && (
                <span className="ml-1 text-muted-foreground">
                  ({request.proposedIsEnabled ? "Enable" : "Disable"} öneriliyor)
                </span>
              )}
            </span>
          ) : (
            <div className="flex items-center gap-2">
              <span>
                {request.targetPackName ?? request.targetId}
                {request.targetPackVersion && <span className="text-muted-foreground"> (v{request.targetPackVersion})</span>}
              </span>
              <Button size="sm" variant="ghost" className="h-6 px-2 text-xs" onClick={() => setShowDiff((prev) => !prev)}>
                {showDiff ? "Diff'i Gizle" : "Diff'i Göster"}
              </Button>
            </div>
          )}
        </TableCell>
        <TableCell>
          <Badge variant={request.status === "Approved" ? "default" : request.status === "Rejected" ? "secondary" : "outline"}>
            {STATUS_LABELS[request.status] ?? request.status}
          </Badge>
          {request.status === "Rejected" && request.rejectionReason && (
            <p className="mt-1 text-xs text-muted-foreground">{request.rejectionReason}</p>
          )}
          {isPending && request.requiredApprovalCount > 1 && (
            <p className="mt-1 text-xs text-muted-foreground">
              {request.approvedCount}/{request.requiredApprovalCount} onaylandı
            </p>
          )}
          {error && <p className="mt-1 text-xs text-destructive">{error}</p>}
        </TableCell>
        <TableCell className="text-xs text-muted-foreground">{new Date(request.createdAtUtc).toLocaleString("tr-TR")}</TableCell>
        {canReview && (
          <TableCell className="text-right">
            {!isPending ? null : !rejecting ? (
              <div className="flex items-center justify-end gap-2">
                <Button size="sm" variant="outline" onClick={() => setRejecting(true)}>
                  Reddet
                </Button>
                <Button size="sm" onClick={handleApprove} disabled={approve.isPending}>
                  Onayla
                </Button>
              </div>
            ) : (
              <div className="flex items-center justify-end gap-2">
                <Input value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Gerekçe" className="h-8 w-48" />
                <Button size="sm" variant="outline" onClick={() => setRejecting(false)}>
                  Vazgeç
                </Button>
                <Button size="sm" variant="destructive" onClick={handleConfirmReject} disabled={reject.isPending}>
                  Onayla
                </Button>
              </div>
            )}
          </TableCell>
        )}
      </TableRow>
      {showDiff && request.type === "PackActivation" && (
        <TableRow>
          <TableCell colSpan={canReview ? 5 : 4} className="bg-muted/30">
            {diffQuery.isLoading ? (
              <Skeleton className="h-16 w-full" />
            ) : !diffQuery.data?.ok || !diffQuery.data.data ? (
              <p className="text-xs text-destructive">{diffQuery.data?.message ?? "Diff yüklenemedi."}</p>
            ) : (
              <PolicyRuleDiffTable entries={diffQuery.data.data} />
            )}
          </TableCell>
        </TableRow>
      )}
    </>
  );
}
