"use client";

import { ClipboardCheck, History, Trash2 } from "lucide-react";
import { useMemo, useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { PromptRunDetailDialog, TEMPLATE_LABELS } from "@/components/ai/prompt-run-detail-dialog";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { ServerPageControls } from "@/components/ui/server-page-controls";
import { SortableTableHead } from "@/components/ui/sortable-table-head";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { usePromptRuns } from "@/lib/queries/use-ai";
import { isAdmin, isAdminOrApprover } from "@/lib/roles";
import type { PromptRunResponse } from "@/lib/api";
import type { SortDirection } from "@/lib/use-table-controls";

const STATUS_OPTIONS = ["Ok", "NeedsReview", "Reviewed"];
const STATUS_BADGE_VARIANT: Record<string, "outline" | "destructive" | "secondary"> = {
  Ok: "outline",
  NeedsReview: "destructive",
  Reviewed: "secondary",
};
const ALL = "all";

function promptRunSortValue(run: PromptRunResponse, key: string): string | number {
  switch (key) {
    case "createdAtUtc":
      return new Date(run.createdAtUtc).getTime();
    case "templateId":
      return run.templateId;
    case "model":
      return run.model;
    case "tokenCount":
      return run.tokenCount;
    case "redactionApplied":
      return run.redactionApplied ? 1 : 0;
    case "status":
      return run.status;
    default:
      return "";
  }
}

/**
 * QODR-0091 — `PromptRun` entity'sinin kendi doküman yorumu: "Tam
 * prompt/response metni bilinçli olarak SAKLANMAZ (yalnızca hash'ler)".
 * Bu ekran, Audit Log ekranıyla aynı ruhta bir metadata trail'dir —
 * geçmiş bir AI çağrısının gerçek yanıt metnini GÖSTERMEZ (zaten hiçbir
 * yerde saklanmıyor).
 */
export default function PromptRunsPage() {
  const currentUser = useCurrentUser();
  const [status, setStatus] = useState(ALL);
  const [templateId, setTemplateId] = useState("");
  const [includeArchived, setIncludeArchived] = useState(false);
  const [openId, setOpenId] = useState<string | null>(null);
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

  const promptRunsQuery = usePromptRuns({
    status: status === ALL ? undefined : status,
    templateId: templateId.trim() || undefined,
    includeArchived,
    skip,
    take: pageSize,
  });

  // QODR-0157 — bkz. `audit-logs/page.tsx`'teki aynı düzeltme: bu
  // `useMemo`, aşağıdaki erken `return`'den (role kontrolü) ÖNCE
  // çağrılmalı (react-hooks/rules-of-hooks); `rawPromptRuns`'ın
  // hesaplanması da callback'in içine taşındı (exhaustive-deps).
  const promptRuns = useMemo(() => {
    const rawPromptRuns = promptRunsQuery.data?.ok ? (promptRunsQuery.data.data ?? []) : [];
    if (!sortKey) return rawPromptRuns;
    const copy = [...rawPromptRuns];
    copy.sort((a, b) => {
      const va = promptRunSortValue(a, sortKey);
      const vb = promptRunSortValue(b, sortKey);
      const cmp = typeof va === "number" && typeof vb === "number" ? va - vb : String(va).localeCompare(String(vb), "tr");
      return sortDirection === "asc" ? cmp : -cmp;
    });
    return copy;
  }, [promptRunsQuery.data, sortKey, sortDirection]);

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
      <h1 className="mb-6 text-2xl font-semibold">AI Geçmişi</h1>

      <GuideBanner
        items={[
          {
            term: "Bu ekran ne işe yarar?",
            icon: History,
            description:
              "Yapılan her AI çağrısının denetim kaydıdır: ne zaman, hangi projede, hangi şablon ve modelle. Prompt ve yanıt metni saklanmaz.",
          },
          {
            term: "NeedsReview ne demek?",
            icon: ClipboardCheck,
            description:
              "Yanıt otomatik kontrolü geçemedi (nedeni Durum sütununda yazar) ya da elle işaretlendi. Satırdaki “Detay”a girin: süreç, ilgili bulgular ve yapmanız gerekenler orada; kontrol edip “İncelemeyi tamamla” deyin.",
          },
          {
            term: "Kayıtlar ne zaman silinir?",
            icon: Trash2,
            description:
              "90 gün sonra kendiliğinden, proje silinince de projeyle birlikte. Admin, Detay’dan elle de silebilir. Arşivli projelerin kayıtları gizlenir.",
          },
        ]}
      />

      <div className="mb-4 flex flex-wrap items-end gap-3">
        <label className="flex flex-col gap-1 text-sm">
          Status
          <Select
            value={status}
            onValueChange={(v) => {
              setStatus(v);
              setSkip(0);
            }}
          >
            <SelectTrigger className="w-48">
              <SelectValue placeholder="Status" />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value={ALL}>Tümü</SelectItem>
              {STATUS_OPTIONS.map((option) => (
                <SelectItem key={option} value={option}>
                  {option}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </label>
        <label className="flex flex-col gap-1 text-sm">
          Template ID
          <Input
            defaultValue={templateId}
            placeholder="ör. explain-finding"
            className="w-56"
            onKeyDown={(e) => {
              if (e.key === "Enter") {
                setTemplateId(e.currentTarget.value);
                setSkip(0);
              }
            }}
            onBlur={(e) => {
              setTemplateId(e.currentTarget.value);
              setSkip(0);
            }}
          />
        </label>
        <label className="flex items-center gap-2 pb-2 text-sm">
          <input
            type="checkbox"
            checked={includeArchived}
            onChange={(e) => {
              setIncludeArchived(e.target.checked);
              setSkip(0);
            }}
          />
          Arşivlenmiş projelerin kayıtlarını da göster
        </label>
      </div>

      {promptRunsQuery.isLoading && (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
        </div>
      )}

      {promptRunsQuery.data && !promptRunsQuery.data.ok && (
        <Alert variant="destructive">
          <AlertDescription>{promptRunsQuery.data.message ?? "AI geçmişi yüklenemedi."}</AlertDescription>
        </Alert>
      )}

      {!promptRunsQuery.isLoading && promptRunsQuery.data?.ok && promptRuns.length === 0 && (
        <Card>
          <CardContent className="py-10 text-center text-sm text-muted-foreground">
            Filtreyle eşleşen kayıt yok.
          </CardContent>
        </Card>
      )}

      {!promptRunsQuery.isLoading && promptRunsQuery.data?.ok && promptRuns.length > 0 && (
        <Card>
          <CardContent className="px-0">
            <Table className="min-w-0">
              <TableHeader>
                <TableRow>
                  <SortableTableHead label="Zaman" sortKey="createdAtUtc" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead label="Template" sortKey="templateId" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <TableHead>Proje / Tarama</TableHead>
                  <SortableTableHead label="Model" sortKey="model" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead
                    label={
                      <span className="inline-flex items-center gap-1">
                        Durum
                        <InfoHint text="Ok: otomatik güvenlik kontrolünden geçti. NeedsReview: bir Admin/Approver bu çağrıyı manuel inceleme gereken olarak işaretledi ya da yanıt otomatik kontrolden geçemedi (ör. kanıt dışına taşan veya yasak ifade içeren bir yanıt) — 'İncelemeyi Tamamla' ile kapatılabilir. Reviewed: inceleme harici olarak yapılıp kapatıldı; gerçek prompt/response içeriği yine de hiçbir zaman gösterilmez/saklanmaz, bu yalnızca bir denetim kaydıdır." />
                      </span>
                    }
                    sortKey="status"
                    activeSortKey={sortKey}
                    sortDirection={sortDirection}
                    onSort={toggleSort}
                  />
                  <TableHead className="text-right">Aksiyon</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {promptRuns.map((promptRun) => (
                  <PromptRunRow key={promptRun.id} promptRun={promptRun} onOpen={() => setOpenId(promptRun.id)} />
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      )}

      <PromptRunDetailDialog
        run={promptRuns.find((r) => r.id === openId) ?? null}
        canDelete={isAdmin(role)}
        onClose={() => setOpenId(null)}
      />

      <ServerPageControls
        skip={skip}
        pageSize={pageSize}
        rowCount={promptRuns.length}
        onSkipChange={setSkip}
        onPageSizeChange={setPageSize}
      />
    </div>
  );
}

function PromptRunRow({ promptRun, onOpen }: { promptRun: PromptRunResponse; onOpen: () => void }) {
  return (
    <TableRow className="cursor-pointer" onClick={onOpen}>
      <TableCell className="text-sm whitespace-nowrap">{new Date(promptRun.createdAtUtc).toLocaleString("tr-TR")}</TableCell>
      <TableCell className="font-medium">
        {TEMPLATE_LABELS[promptRun.templateId] ?? promptRun.templateId}
        <span className="block text-xs font-normal text-muted-foreground">
          {promptRun.templateId} · v{promptRun.templateVersion}
        </span>
      </TableCell>
      <TableCell className="text-sm">
        {!promptRun.projectId ? (
          <span className="text-xs text-muted-foreground">Proje silinmiş</span>
        ) : (
          <span className="font-medium">
            {promptRun.projectName}
            {promptRun.projectArchived && <Badge variant="secondary" className="ml-1.5">Arşivli</Badge>}
          </span>
        )}
      </TableCell>
      <TableCell className="text-xs">{promptRun.model}</TableCell>
      <TableCell>
        <Badge variant={STATUS_BADGE_VARIANT[promptRun.status] ?? "outline"}>{promptRun.status}</Badge>
        {promptRun.status === "NeedsReview" && (
          <p className="mt-1 max-w-64 text-xs text-muted-foreground">
            {promptRun.reviewReason ?? "Neden kaydedilmemiş (eski kayıt)."}
          </p>
        )}
      </TableCell>
      <TableCell className="text-right">
        <Button size="sm" variant={promptRun.status === "NeedsReview" ? "default" : "outline"} onClick={onOpen}>
          Detay
        </Button>
      </TableCell>
    </TableRow>
  );
}
