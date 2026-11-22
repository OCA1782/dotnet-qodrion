"use client";

import { useMemo, useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { ServerPageControls } from "@/components/ui/server-page-controls";
import { SortableTableHead } from "@/components/ui/sortable-table-head";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useFlagPromptRunForReview, usePromptRuns, useResolvePromptRunReview } from "@/lib/queries/use-ai";
import { isAdminOrApprover } from "@/lib/roles";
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

      <GuideBanner>
        <p>
          Geçmiş AI çağrılarının (Modernization Roadmap, AI Narrative gibi) denetim kaydı. Gerçek
          prompt/response metni bilinçli olarak <strong>hiç saklanmaz</strong> — AI&apos;a yalnızca
          redakte edilmiş metadata (RuleId/Severity/dosya yolu gibi) gönderilir; burada yalnızca
          hangi şablon/modelin kullanıldığı ve hash bilgileri görünür.
        </p>
      </GuideBanner>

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
            <Table>
              <TableHeader>
                <TableRow>
                  <SortableTableHead label="Zaman" sortKey="createdAtUtc" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead label="Template" sortKey="templateId" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead label="Model" sortKey="model" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead label="Tokens" sortKey="tokenCount" activeSortKey={sortKey} sortDirection={sortDirection} onSort={toggleSort} />
                  <SortableTableHead
                    label={
                      <span className="inline-flex items-center gap-1">
                        Redaction
                        <InfoHint text="Dış AI sağlayıcısına gönderilmeden önce serbest metin alanlarının (Title/RemediationHint) bir redaction katmanından geçip geçmediğini gösterir — savunma derinliği amacıyla, zaten yalnızca metadata gönderilse bile ikinci bir kontrol katmanıdır." />
                      </span>
                    }
                    sortKey="redactionApplied"
                    activeSortKey={sortKey}
                    sortDirection={sortDirection}
                    onSort={toggleSort}
                  />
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
                  <PromptRunRow key={promptRun.id} promptRun={promptRun} />
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      )}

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

function PromptRunRow({ promptRun }: { promptRun: PromptRunResponse }) {
  // QODR-0091 — `mark-review` status'u NeedsReview'e AYARLAR (Admin/
  // Approver'ın bir kaydı manuel olarak "gözden geçirilmesi gerekiyor"
  // diye işaretlemesi için); bu yüzden yalnızca hâlâ `Ok` durumundaki
  // satırlarda gösterilir.
  // QODR-0148 — NeedsReview önceden tek yönlü bir bayraktı, kapatacak
  // hiçbir aksiyon yoktu. `resolve-review` bunu kapatıp Reviewed'e
  // taşıyan tek aksiyondur (yalnızca NeedsReview'den mümkündür).
  const flagForReview = useFlagPromptRunForReview();
  const resolveReview = useResolvePromptRunReview();
  const [error, setError] = useState<string | null>(null);
  const [showResolveForm, setShowResolveForm] = useState(false);
  const [note, setNote] = useState("");

  async function handleFlagForReview() {
    setError(null);
    const result = await flagForReview.mutateAsync(promptRun.id);
    if (!result.ok) {
      setError(result.message ?? "İşaretlenemedi.");
    }
  }

  async function handleResolveReview() {
    setError(null);
    const result = await resolveReview.mutateAsync({ id: promptRun.id, note });
    if (!result.ok) {
      setError(result.message ?? "İnceleme kapatılamadı.");
      return;
    }
    setShowResolveForm(false);
    setNote("");
  }

  return (
    <TableRow>
      <TableCell className="text-sm whitespace-nowrap">
        {new Date(promptRun.createdAtUtc).toLocaleString("tr-TR")}
      </TableCell>
      <TableCell className="font-medium">
        {promptRun.templateId} <span className="text-xs text-muted-foreground">(v{promptRun.templateVersion})</span>
      </TableCell>
      <TableCell className="text-xs">{promptRun.model}</TableCell>
      <TableCell className="text-xs text-muted-foreground">{promptRun.tokenCount}</TableCell>
      <TableCell>
        <Badge variant={promptRun.redactionApplied ? "secondary" : "outline"}>
          {promptRun.redactionApplied ? "Evet" : "Hayır"}
        </Badge>
      </TableCell>
      <TableCell>
        <Badge variant={STATUS_BADGE_VARIANT[promptRun.status] ?? "outline"}>{promptRun.status}</Badge>
        {promptRun.status === "Reviewed" && promptRun.reviewedAtUtc && (
          <p
            className="mt-1 max-w-48 truncate text-xs text-muted-foreground"
            title={promptRun.reviewNote ?? undefined}
          >
            İncelendi: {new Date(promptRun.reviewedAtUtc).toLocaleString("tr-TR")}
            {promptRun.reviewNote ? ` — ${promptRun.reviewNote}` : ""}
          </p>
        )}
        {error && <p className="mt-1 text-xs text-destructive">{error}</p>}
      </TableCell>
      <TableCell className="text-right">
        {promptRun.status === "Ok" && (
          <Button size="sm" variant="outline" onClick={handleFlagForReview} disabled={flagForReview.isPending}>
            İncelemeye Al
          </Button>
        )}
        {promptRun.status === "NeedsReview" && !showResolveForm && (
          <Button size="sm" variant="outline" onClick={() => setShowResolveForm(true)}>
            İncelemeyi Tamamla
          </Button>
        )}
        {promptRun.status === "NeedsReview" && showResolveForm && (
          <div className="flex items-center justify-end gap-1.5">
            <Input
              value={note}
              onChange={(e) => setNote(e.target.value)}
              placeholder="Not (opsiyonel)"
              className="h-8 w-40 text-xs"
            />
            <Button size="sm" variant="outline" onClick={() => setShowResolveForm(false)}>
              Vazgeç
            </Button>
            <Button size="sm" onClick={handleResolveReview} disabled={resolveReview.isPending}>
              {resolveReview.isPending ? "Kapatılıyor..." : "Onayla"}
            </Button>
          </div>
        )}
      </TableCell>
    </TableRow>
  );
}
