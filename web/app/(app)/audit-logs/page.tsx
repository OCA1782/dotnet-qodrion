"use client";

import { useMemo, useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Card, CardContent } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { GuideBanner } from "@/components/ui/guide-banner";
import { ServerPageControls } from "@/components/ui/server-page-controls";
import { SortableTableHead } from "@/components/ui/sortable-table-head";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import type { AuditLogResponse } from "@/lib/api";
import type { SortDirection } from "@/lib/use-table-controls";
import { useAuditLogs } from "@/lib/queries/use-audit-logs";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useProjects } from "@/lib/queries/use-projects";
import { isAdminOrApprover } from "@/lib/roles";

function auditSortValue(log: AuditLogResponse, key: string): string | number {
  switch (key) {
    case "timestampUtc":
      return new Date(log.timestampUtc).getTime();
    case "action":
      return log.action;
    case "entityType":
      return log.entityType;
    case "actorId":
      return log.actorId ?? "";
    default:
      return "";
  }
}

const ACTION_OPTIONS = [
  "ProjectCreated",
  "UserCreated",
  "UserRoleChanged",
  "UserStatusChanged",
  "FindingStatusChanged",
  "RemediationPlanCreated",
  "RemediationApproved",
  "RemediationRejected",
  "DryRunStarted",
  "DryRunCompleted",
  "DryRunFailed",
  "PatchGenerated",
  "PolicyRuleEnabled",
  "PolicyRuleDisabled",
];
const ENTITY_TYPE_OPTIONS = ["Project", "User", "Finding", "RemediationPlan", "PatchRun", "PolicyRule"];

const ALL = "all";

export default function AuditLogPage() {
  const currentUser = useCurrentUser();
  const projectsQuery = useProjects();
  const [action, setAction] = useState(ALL);
  const [entityType, setEntityType] = useState(ALL);
  const [projectId, setProjectId] = useState(ALL);
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [skip, setSkip] = useState(0);
  const [pageSize, setPageSize] = useState(50);
  const [sortKey, setSortKey] = useState<string | undefined>(undefined);
  const [sortDirection, setSortDirection] = useState<SortDirection>("desc");

  function toggleSort(key: string) {
    if (sortKey === key) {
      setSortDirection((prev) => (prev === "asc" ? "desc" : "asc"));
    } else {
      setSortKey(key);
      setSortDirection("asc");
    }
  }

  const auditLogsQuery = useAuditLogs({
    action: action === ALL ? undefined : action,
    entityType: entityType === ALL ? undefined : entityType,
    projectId: projectId === ALL ? undefined : projectId,
    from: from ? new Date(from).toISOString() : undefined,
    to: to ? new Date(to).toISOString() : undefined,
    skip,
    take: pageSize,
  });

  const projects = projectsQuery.data?.ok ? (projectsQuery.data.data ?? []) : [];

  // QODR-0157 — bu `useMemo`, aşağıdaki erken `return`'den (role kontrolü)
  // ÖNCE çağrılmalı; aksi halde hook sırası render'lar arası değişir
  // (react-hooks/rules-of-hooks). `rawLogs`'un hesaplanması da callback'in
  // İÇİNE taşındı (react-hooks/exhaustive-deps önerisi).
  const logs = useMemo(() => {
    const rawLogs = auditLogsQuery.data?.ok ? (auditLogsQuery.data.data ?? []) : [];
    if (!sortKey) return rawLogs;
    const copy = [...rawLogs];
    copy.sort((a, b) => {
      const va = auditSortValue(a, sortKey);
      const vb = auditSortValue(b, sortKey);
      const cmp = typeof va === "number" && typeof vb === "number" ? va - vb : String(va).localeCompare(String(vb), "tr");
      return sortDirection === "asc" ? cmp : -cmp;
    });
    return copy;
  }, [auditLogsQuery.data, sortKey, sortDirection]);

  function handleFilterChange(setter: (value: string) => void, value: string) {
    setter(value);
    setSkip(0);
  }

  const role = currentUser.data?.ok ? currentUser.data.data?.role : undefined;

  if (currentUser.data && !isAdminOrApprover(role)) {
    return (
      <div className="mx-auto max-w-3xl">
        <Alert variant="destructive">
          <AlertDescription>Bu sayfayı görüntülemek için Admin veya Approver rolü gereklidir.</AlertDescription>
        </Alert>
      </div>
    );
  }

  return (
    <div className="mx-auto max-w-6xl">
      <h1 className="mb-6 text-2xl font-semibold">Audit Log</h1>

      <GuideBanner>
        <p>
          Sistemdeki her kritik aksiyonun (kullanıcı/rol değişikliği, remediation onay/red,
          dry-run, policy kural değişikliği, Break-Glass override vb.) değiştirilemez (append-only)
          kaydı burada tutulur. Yalnızca Admin/Approver rolleri bu ekranı görebilir.
        </p>
      </GuideBanner>

      <div className="mb-4 flex flex-wrap items-end gap-3">
        <FilterSelect
          label="Action"
          value={action}
          onChange={(v) => handleFilterChange(setAction, v)}
          options={ACTION_OPTIONS}
        />
        <FilterSelect
          label="Entity Type"
          value={entityType}
          onChange={(v) => handleFilterChange(setEntityType, v)}
          options={ENTITY_TYPE_OPTIONS}
        />
        <label className="flex flex-col gap-1 text-sm">
          Proje
          <Select value={projectId} onValueChange={(v) => handleFilterChange(setProjectId, v)}>
            <SelectTrigger className="w-48">
              <SelectValue placeholder="Proje" />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value={ALL}>Tümü</SelectItem>
              {projects.map((project) => (
                <SelectItem key={project.id} value={project.id}>
                  {project.name}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </label>
        <label className="flex flex-col gap-1 text-sm">
          Başlangıç
          <Input
            type="date"
            value={from}
            onChange={(e) => {
              setFrom(e.target.value);
              setSkip(0);
            }}
            className="w-40"
          />
        </label>
        <label className="flex flex-col gap-1 text-sm">
          Bitiş
          <Input
            type="date"
            value={to}
            onChange={(e) => {
              setTo(e.target.value);
              setSkip(0);
            }}
            className="w-40"
          />
        </label>
      </div>

      {auditLogsQuery.isLoading && (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
        </div>
      )}

      {auditLogsQuery.data && !auditLogsQuery.data.ok && (
        <Alert variant="destructive">
          <AlertDescription>{auditLogsQuery.data.message ?? "Audit log kayıtları yüklenemedi."}</AlertDescription>
        </Alert>
      )}

      {!auditLogsQuery.isLoading && auditLogsQuery.data?.ok && logs.length === 0 && (
        <Card>
          <CardContent className="py-10 text-center text-sm text-muted-foreground">
            Filtreyle eşleşen kayıt yok.
          </CardContent>
        </Card>
      )}

      {!auditLogsQuery.isLoading && auditLogsQuery.data?.ok && logs.length > 0 && (
        <Card>
          <CardContent className="px-0">
            <Table>
              <TableHeader>
                <TableRow>
                  <SortableTableHead label="Zaman" sortKey="timestampUtc" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead label="Action" sortKey="action" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead label="Entity" sortKey="entityType" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead label="Actor" sortKey="actorId" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <TableHead>Metadata</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {logs.map((log) => (
                  <TableRow key={log.id}>
                    <TableCell className="text-sm whitespace-nowrap">
                      {new Date(log.timestampUtc).toLocaleString("tr-TR")}
                    </TableCell>
                    <TableCell className="font-medium">{log.action}</TableCell>
                    <TableCell className="text-xs">
                      {log.entityType} <span className="text-muted-foreground">({log.entityId})</span>
                    </TableCell>
                    <TableCell className="font-mono text-xs text-muted-foreground">
                      {log.actorId ?? "sistem"}
                    </TableCell>
                    <TableCell>
                      {log.metadataJson ? (
                        <pre className="max-w-xs overflow-x-auto text-xs text-muted-foreground">
                          {formatMetadata(log.metadataJson)}
                        </pre>
                      ) : (
                        <span className="text-xs text-muted-foreground">—</span>
                      )}
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      )}

      <ServerPageControls
        skip={skip}
        pageSize={pageSize}
        rowCount={logs.length}
        onSkipChange={setSkip}
        onPageSizeChange={setPageSize}
      />
    </div>
  );
}

function formatMetadata(metadataJson: string): string {
  try {
    return JSON.stringify(JSON.parse(metadataJson), null, 2);
  } catch {
    return metadataJson;
  }
}

function FilterSelect({
  label,
  value,
  onChange,
  options,
}: {
  label: string;
  value: string;
  onChange: (value: string) => void;
  options: string[];
}) {
  return (
    <label className="flex flex-col gap-1 text-sm">
      {label}
      <Select value={value} onValueChange={onChange}>
        <SelectTrigger className="w-48">
          <SelectValue placeholder={label} />
        </SelectTrigger>
        <SelectContent>
          <SelectItem value={ALL}>Tümü</SelectItem>
          {options.map((option) => (
            <SelectItem key={option} value={option}>
              {option}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
    </label>
  );
}
