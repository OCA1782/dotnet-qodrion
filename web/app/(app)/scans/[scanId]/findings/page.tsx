"use client";

import { use, useMemo, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { BackLink } from "@/components/ui/back-link";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { SortableTableHead } from "@/components/ui/sortable-table-head";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { FindingDetailDialog } from "@/components/findings/finding-detail-dialog";
import { LifecycleStatusBadge, SeverityBadge } from "@/components/findings/severity-badge";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { WorkflowStepper } from "@/components/workflow-stepper";
import { canManageProjects } from "@/lib/roles";
import type { FindingResponse } from "@/lib/api";
import type { SortDirection } from "@/lib/use-table-controls";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useScanFindings } from "@/lib/queries/use-findings";
import { useCreateRemediationPlan } from "@/lib/queries/use-remediation";
import { useScan } from "@/lib/queries/use-scan";

const SEVERITY_ORDER = ["Low", "Medium", "High", "Critical"];

function findingSortValue(finding: FindingResponse, key: string): string | number {
  switch (key) {
    case "ruleId":
      return finding.ruleId;
    case "title":
      return finding.title.toLowerCase();
    case "category":
      return finding.category;
    case "severity":
      return SEVERITY_ORDER.indexOf(finding.severity);
    case "confidence":
      return finding.confidence;
    case "lifecycleStatus":
      return finding.lifecycleStatus;
    case "filePath":
      return finding.filePath.toLowerCase();
    default:
      return "";
  }
}

const SEVERITY_OPTIONS = ["Low", "Medium", "High", "Critical"];
const CATEGORY_OPTIONS = [
  "Architecture",
  "Security",
  "ConfigDependency",
  "Maintainability",
  "Test",
  "DockerCi",
  "Legacy",
];
const STATUS_OPTIONS = [
  "Open",
  "InReview",
  "AcceptedRisk",
  "Suppressed",
  "Fixed",
  "Reopened",
  "FalsePositive",
];

const PAGE_SIZE = 50;
const ALL = "all";

export default function FindingListPage({ params }: { params: Promise<{ scanId: string }> }) {
  const { scanId } = use(params);
  const router = useRouter();
  const searchParams = useSearchParams();
  const currentUser = useCurrentUser();
  const createPlan = useCreateRemediationPlan();

  const [severity, setSeverity] = useState(searchParams.get("severity") ?? ALL);
  const [category, setCategory] = useState(ALL);
  const [status, setStatus] = useState(ALL);
  const [skip, setSkip] = useState(0);
  const [sortKey, setSortKey] = useState<string | undefined>(undefined);
  const [sortDirection, setSortDirection] = useState<SortDirection>("asc");
  const [selectedFindingId, setSelectedFindingId] = useState<string | null>(null);
  const [selectedForPlan, setSelectedForPlan] = useState<Set<string>>(new Set());
  const [planError, setPlanError] = useState<string | null>(null);
  // QODR-0116 — "N-of-M" onay: boş bırakılırsa varsayılan 1 (tek onaylı, geriye dönük uyumlu).
  const [requiredApprovalCount, setRequiredApprovalCount] = useState("");

  const scanQuery = useScan(scanId);
  const findingsQuery = useScanFindings(scanId, {
    severity: severity === ALL ? undefined : severity,
    category: category === ALL ? undefined : category,
    status: status === ALL ? undefined : status,
    skip,
    take: PAGE_SIZE,
  });

  function handleFilterChange(setter: (value: string) => void, value: string) {
    setter(value);
    setSkip(0);
  }

  function toggleSort(key: string) {
    if (sortKey === key) {
      setSortDirection((prev) => (prev === "asc" ? "desc" : "asc"));
    } else {
      setSortKey(key);
      setSortDirection("asc");
    }
  }

  function toggleSelected(findingId: string, checked: boolean) {
    setSelectedForPlan((prev) => {
      const next = new Set(prev);
      if (checked) {
        next.add(findingId);
      } else {
        next.delete(findingId);
      }
      return next;
    });
  }

  async function handleCreatePlan() {
    setPlanError(null);
    const trimmedCount = requiredApprovalCount.trim();
    const result = await createPlan.mutateAsync({
      findingIds: Array.from(selectedForPlan),
      requiredApprovalCount: trimmedCount === "" ? undefined : Number(trimmedCount),
    });
    if (!result.ok || !result.data) {
      setPlanError(result.message ?? "Remediation planı oluşturulamadı.");
      return;
    }
    router.push(`/remediation-plans/${result.data.id}`);
  }

  const canManage = Boolean(currentUser.data?.ok && canManageProjects(currentUser.data.data?.role));
  // QODR-0157 — `rawFindings`'in hesaplanması `useMemo`'nun callback'ine
  // taşındı (react-hooks/exhaustive-deps önerisi).
  const findings = useMemo(() => {
    const rawFindings = findingsQuery.data?.ok ? (findingsQuery.data.data ?? []) : [];
    if (!sortKey) return rawFindings;
    const copy = [...rawFindings];
    copy.sort((a, b) => {
      const va = findingSortValue(a, sortKey);
      const vb = findingSortValue(b, sortKey);
      const cmp = typeof va === "number" && typeof vb === "number" ? va - vb : String(va).localeCompare(String(vb), "tr");
      return sortDirection === "asc" ? cmp : -cmp;
    });
    return copy;
  }, [findingsQuery.data, sortKey, sortDirection]);

  return (
    <div className="mx-auto max-w-5xl">
      <BackLink href={`/scans/${scanId}`} label="Scan Sonucuna Dön" />
      <p className="text-xs font-semibold tracking-wider text-muted-foreground uppercase">Adım 4 · Bulguları incele</p>
      <h1 className="mb-6 text-2xl font-semibold">Bulgular</h1>

      <WorkflowStepper
        here={4}
        next={6}
        projectId={scanQuery.data?.ok ? scanQuery.data.data?.projectId : undefined}
        scanId={scanId}
        message="Bir bulguya tıklayıp kanıtını okuyun ve durumunu belirleyin. İsterseniz düzeltmek istediklerinizi işaretleyip düzeltme planı başlatın (Adım 5, opsiyonel — aşağıdaki tablodan); işiniz bitince rapor oluşturun."
        action={{ label: "Rapor oluştur →", href: `/scans/${scanId}/reports` }}
      />

      <GuideBanner>
        <p>
          Bu taramada tespit edilen tüm bulgular aşağıda listelenir. Bir satıra tıklayarak detayını
          (kanıt, remediation önerisi) görebilirsiniz. Düzeltmek istediğiniz bulguları işaretleyip{" "}
          <strong>Remediation Planı Oluştur</strong>&apos;a basarak onaya bağlı bir düzeltme planı
          başlatabilirsiniz.
        </p>
      </GuideBanner>

      <div className="mb-4 flex flex-wrap gap-3">
        <FilterSelect
          label="Severity"
          value={severity}
          onChange={(v) => handleFilterChange(setSeverity, v)}
          options={SEVERITY_OPTIONS}
        />
        <FilterSelect
          label="Category"
          value={category}
          onChange={(v) => handleFilterChange(setCategory, v)}
          options={CATEGORY_OPTIONS}
        />
        <FilterSelect
          label="Status"
          value={status}
          onChange={(v) => handleFilterChange(setStatus, v)}
          options={STATUS_OPTIONS}
        />
      </div>

      {findingsQuery.isLoading && (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
        </div>
      )}

      {findingsQuery.data && !findingsQuery.data.ok && (
        <Alert variant="destructive">
          <AlertDescription>{findingsQuery.data.message ?? "Bulgular yüklenemedi."}</AlertDescription>
        </Alert>
      )}

      {!findingsQuery.isLoading && findingsQuery.data?.ok && findings.length === 0 && (
        <Card>
          <CardContent className="py-10 text-center text-sm text-muted-foreground">
            Filtreyle eşleşen bulgu yok.
          </CardContent>
        </Card>
      )}

      {!findingsQuery.isLoading && findingsQuery.data?.ok && findings.length > 0 && (
        <Card>
          <CardContent className="px-0">
            <Table>
              <TableHeader>
                <TableRow>
                  {canManage && <TableHead className="w-8" />}
                  <SortableTableHead label="Rule" sortKey="ruleId" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead label="Title" sortKey="title" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead label="Category" sortKey="category" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead label="Severity" sortKey="severity" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead label="Confidence" sortKey="confidence" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead
                    label={
                      <span className="inline-flex items-center gap-1">
                        Status
                        <InfoHint text="Open: henüz ele alınmadı. InReview: incelemede. AcceptedRisk/Suppressed: bilinçli olarak kabul edilmiş/susturulmuş (gerekçe+son kullanma tarihi zorunlu). Fixed: düzeltildi. Reopened: susturma/kabul süresi dolup tekrar açıldı. FalsePositive: yanlış pozitif olarak işaretlendi." />
                      </span>
                    }
                    sortKey="lifecycleStatus"
                    activeSortKey={sortKey}
                    sortDirection={sortDirection}
                    onSort={toggleSort}
                  />
                  <SortableTableHead label="File" sortKey="filePath" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                </TableRow>
              </TableHeader>
              <TableBody>
                {findings.map((finding) => (
                  <TableRow
                    key={finding.id}
                    className="cursor-pointer"
                    onClick={() => setSelectedFindingId(finding.id)}
                  >
                    {canManage && (
                      <TableCell onClick={(e) => e.stopPropagation()}>
                        <Checkbox
                          checked={selectedForPlan.has(finding.id)}
                          onCheckedChange={(checked) => toggleSelected(finding.id, checked === true)}
                        />
                      </TableCell>
                    )}
                    <TableCell className="font-mono text-xs">{finding.ruleId}</TableCell>
                    <TableCell className="font-medium">{finding.title}</TableCell>
                    <TableCell>{finding.category}</TableCell>
                    <TableCell>
                      <SeverityBadge severity={finding.severity} />
                    </TableCell>
                    <TableCell>{finding.confidence}</TableCell>
                    <TableCell>
                      <LifecycleStatusBadge status={finding.lifecycleStatus} />
                    </TableCell>
                    <TableCell className="max-w-64 truncate text-xs text-muted-foreground">
                      {finding.filePath}
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      )}

      <div className="mt-4 flex items-center justify-between gap-2">
        {canManage && (
          <div className="flex items-center gap-2">
            <label className="flex items-center gap-1 text-xs text-muted-foreground">
              Gerekli onay
              <InfoHint text="Bu remediation planının uygulanabilmesi için gereken bağımsız onay sayısı (1-10, varsayılan 1). Birden fazla onay istenirse (N-of-M), plan ancak o kadar farklı yetkili kullanıcı onayladıktan sonra ilerleyebilir — ör. yüksek riskli bir değişiklik için 2 kişinin onayını zorunlu kılabilirsiniz." />
              <Input
                type="number"
                min={1}
                max={10}
                value={requiredApprovalCount}
                onChange={(e) => setRequiredApprovalCount(e.target.value)}
                placeholder="1"
                className="h-8 w-14 text-xs"
              />
            </label>
            <Button size="sm" disabled={selectedForPlan.size === 0 || createPlan.isPending} onClick={handleCreatePlan}>
              {createPlan.isPending
                ? "Oluşturuluyor..."
                : `Remediation Planı Oluştur (${selectedForPlan.size})`}
            </Button>
          </div>
        )}
        <div className="flex gap-2">
          <Button variant="outline" size="sm" disabled={skip === 0} onClick={() => setSkip(Math.max(0, skip - PAGE_SIZE))}>
            Önceki
          </Button>
          <Button
            variant="outline"
            size="sm"
            disabled={findings.length < PAGE_SIZE}
            onClick={() => setSkip(skip + PAGE_SIZE)}
          >
            Sonraki
          </Button>
        </div>
      </div>

      {planError && (
        <Alert variant="destructive" className="mt-4">
          <AlertDescription>{planError}</AlertDescription>
        </Alert>
      )}

      <FindingDetailDialog
        findingId={selectedFindingId}
        scanId={scanId}
        onOpenChange={(open) => !open && setSelectedFindingId(null)}
      />
    </div>
  );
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
    <Select value={value} onValueChange={onChange}>
      <SelectTrigger className="w-40">
        <SelectValue placeholder={label} />
      </SelectTrigger>
      <SelectContent>
        <SelectItem value={ALL}>Tümü ({label})</SelectItem>
        {options.map((option) => (
          <SelectItem key={option} value={option}>
            {option}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  );
}
