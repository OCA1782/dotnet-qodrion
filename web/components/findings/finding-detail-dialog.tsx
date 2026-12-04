"use client";

import { useState } from "react";
import { FileCode2, Lightbulb, Sparkles, Wrench } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { InfoHint } from "@/components/ui/info-hint";
import { SimpleMarkdown } from "@/components/ui/simple-markdown";
import { LifecycleStatusBadge, SeverityBadge } from "@/components/findings/severity-badge";
import { RuleKnowledgePanel } from "@/components/findings/rule-knowledge-panel";
import { canManageProjects, canReviewFindings, isAdmin, isApprover } from "@/lib/roles";
import { AiProviderNotice } from "@/components/ai-provider-notice";
import { useExplainFinding, useSuggestRemediation } from "@/lib/queries/use-ai";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { useFinding, useUpdateFindingAssignee, useUpdateFindingStatus } from "@/lib/queries/use-findings";
import { useUsers } from "@/lib/queries/use-users";
import type { FindingResponse } from "@/lib/api";

type PendingAction = "AcceptedRisk" | "Suppressed" | null;

function toDateInputValue(date: Date): string {
  return date.toISOString().slice(0, 10);
}

export function FindingDetailDialog({
  findingId,
  scanId,
  onOpenChange,
}: {
  findingId: string | null;
  scanId: string;
  onOpenChange: (open: boolean) => void;
}) {
  const findingQuery = useFinding(findingId);
  const currentUser = useCurrentUser();
  const updateStatus = useUpdateFindingStatus(scanId);
  const [pendingAction, setPendingAction] = useState<PendingAction>(null);
  const [reason, setReason] = useState("");
  const [expiresAt, setExpiresAt] = useState("");
  const [error, setError] = useState<string | null>(null);

  function resetActionForm() {
    setPendingAction(null);
    setReason("");
    setExpiresAt("");
    setError(null);
  }

  function handleOpenChange(open: boolean) {
    if (!open) resetActionForm();
    onOpenChange(open);
  }

  async function handleSimpleTransition(status: string) {
    if (!findingId) return;
    setError(null);
    const result = await updateStatus.mutateAsync({ findingId, status });
    if (!result.ok) {
      setError(result.message ?? "Durum güncellenemedi.");
    }
  }

  async function handleConfirmAction() {
    if (!findingId || !pendingAction) return;
    setError(null);

    if (!reason.trim() || !expiresAt) {
      setError("Reason ve son kullanma tarihi zorunludur.");
      return;
    }

    const result = await updateStatus.mutateAsync({
      findingId,
      status: pendingAction,
      reason: reason.trim(),
      expiresAt: new Date(expiresAt).toISOString(),
    });

    if (!result.ok) {
      setError(result.message ?? "Durum güncellenemedi.");
      return;
    }

    resetActionForm();
  }

  const role = currentUser.data?.ok ? currentUser.data.data?.role : undefined;
  const canReview = canReviewFindings(role);
  const canApprove = isApprover(role);

  const finding = findingQuery.data?.ok ? findingQuery.data.data : null;

  const minExpiresAt = new Date();
  minExpiresAt.setDate(minExpiresAt.getDate() + 1);
  const maxExpiresAt = new Date();
  maxExpiresAt.setDate(maxExpiresAt.getDate() + 90);

  return (
    <Dialog open={findingId !== null} onOpenChange={handleOpenChange}>
      <DialogContent className="max-h-[85vh] overflow-y-auto sm:max-w-2xl">
        {findingQuery.isLoading && <Skeleton className="h-40 w-full" />}

        {!findingQuery.isLoading && !finding && (
          <Alert variant="destructive">
            <AlertDescription>{findingQuery.data?.message ?? "Bulgu bulunamadı."}</AlertDescription>
          </Alert>
        )}

        {finding && (
          <>
            <DialogHeader>
              <DialogTitle>{finding.title}</DialogTitle>
              <DialogDescription>{finding.ruleId}</DialogDescription>
            </DialogHeader>

            <div className="flex flex-wrap gap-2">
              <SeverityBadge severity={finding.severity} />
              <LifecycleStatusBadge status={finding.lifecycleStatus} />
              <span className="inline-flex items-center rounded-full border px-2.5 py-0.5 text-xs font-medium text-muted-foreground">
                {finding.category}
              </span>
            </div>

            <section className="flex flex-col gap-1.5 rounded-md border p-3">
              <h3 className="inline-flex items-center gap-1.5 text-xs font-semibold tracking-wide text-muted-foreground uppercase">
                <FileCode2 className="size-3.5" />
                Konum
              </h3>
              <p className="font-mono text-sm break-all">{finding.filePath}</p>
              <p className="text-xs text-muted-foreground">
                {finding.lineStart
                  ? `Satır ${finding.lineStart}${finding.lineEnd ? `–${finding.lineEnd}` : ""}`
                  : "Satır bilgisi yok"}
                {" · "}
                {finding.analyzerName} v{finding.analyzerVersion} tarafından tespit edildi
              </p>
            </section>

            <dl className="grid grid-cols-2 gap-3 rounded-md border p-3 text-sm">
              <Field label="Confidence" value={finding.confidence} />
              <Field
                label="Evidence Type"
                value={finding.evidenceType}
                hint="Bulgunun nasıl tespit edildiğini gösterir (ör. desen eşleşmesi, statik analiz, dosya varlığı kontrolü)."
              />
              <Field
                label="Evidence Hash"
                value={finding.evidenceHash ?? "—"}
                className="col-span-2 break-all"
                hint="Gerçek kaynak kod veya secret değeri hiçbir zaman saklanmaz — burada yalnızca o kanıtın değişip değişmediğini doğrulamaya yarayan tek yönlü bir hash görürsünüz."
              />
            </dl>

            {finding.evidence && finding.evidence.length > 0 && (
              <section className="flex flex-col gap-1.5 rounded-md border p-3" aria-label="Kanıt">
                <h3 className="text-xs font-semibold tracking-wide text-muted-foreground uppercase">Kanıt (konum)</h3>
                {finding.evidence.map((e) => (
                  <div key={e.id} className="flex flex-col gap-1 text-sm">
                    <p className="font-mono break-all">{e.location}</p>
                    {e.redactedSnippet && (
                      <pre className="overflow-x-auto rounded bg-muted p-2 text-xs whitespace-pre-wrap">{e.redactedSnippet}</pre>
                    )}
                  </div>
                ))}
              </section>
            )}

            {finding.remediationHint && (
              <section className="flex flex-col gap-1.5 rounded-md border border-primary/20 bg-primary/5 p-3">
                <h3 className="inline-flex items-center gap-1.5 text-xs font-semibold tracking-wide text-primary uppercase">
                  <Lightbulb className="size-3.5" />
                  Remediation Hint
                  <InfoHint text="Analyzer kuralının kendi ürettiği, sabit ve kısa bir öneridir (AI kullanmaz, taramayla birlikte anında üretilir). Daha ayrıntılı, bu bulguya özel bir öneri için aşağıdaki 'Remediation Öner' (AI destekli) butonunu kullanabilirsiniz." />
                </h3>
                <p className="text-sm">{finding.remediationHint}</p>
              </section>
            )}

            <RuleKnowledgePanel ruleId={finding.ruleId} />

            <FindingAiActions
              key={finding.id}
              findingId={finding.id}
              canSuggestRemediation={canManageProjects(role)}
            />

            {isAdmin(role) && <FindingAssigneeControl key={finding.id} finding={finding} />}

            {error && (
              <Alert variant="destructive">
                <AlertDescription>{error}</AlertDescription>
              </Alert>
            )}

            {pendingAction && (
              <div className="flex flex-col gap-2 rounded-md border p-3">
                <label className="flex flex-col gap-1 text-sm">
                  Reason
                  <Input value={reason} onChange={(e) => setReason(e.target.value)} required />
                </label>
                <label className="flex flex-col gap-1 text-sm">
                  Expires At (en fazla 90 gün)
                  <Input
                    type="date"
                    value={expiresAt}
                    onChange={(e) => setExpiresAt(e.target.value)}
                    min={toDateInputValue(minExpiresAt)}
                    max={toDateInputValue(maxExpiresAt)}
                    required
                  />
                </label>
                <div className="flex justify-end gap-2">
                  <Button variant="outline" size="sm" onClick={resetActionForm}>
                    Vazgeç
                  </Button>
                  <Button size="sm" onClick={handleConfirmAction} disabled={updateStatus.isPending}>
                    Onayla
                  </Button>
                </div>
              </div>
            )}

            {!pendingAction && (canReview || canApprove) && (
              <DialogFooter className="gap-2">
                {canReview && finding.lifecycleStatus === "Open" && (
                  <Button size="sm" onClick={() => handleSimpleTransition("InReview")} disabled={updateStatus.isPending}>
                    İncelemeye Al
                  </Button>
                )}
                {canApprove && finding.lifecycleStatus === "InReview" && (
                  <>
                    <Button size="sm" onClick={() => setPendingAction("AcceptedRisk")}>
                      Riski Kabul Et
                    </Button>
                    <Button size="sm" variant="outline" onClick={() => setPendingAction("Suppressed")}>
                      Suppress
                    </Button>
                  </>
                )}
                {canReview && finding.lifecycleStatus !== "FalsePositive" && (
                  <Button
                    size="sm"
                    variant="ghost"
                    onClick={() => handleSimpleTransition("FalsePositive")}
                    disabled={updateStatus.isPending}
                  >
                    Yanlış Pozitif
                  </Button>
                )}
              </DialogFooter>
            )}
          </>
        )}
      </DialogContent>
    </Dialog>
  );
}

const UNASSIGNED = "unassigned";

/**
 * QODR-0106 — `GET /api/users` zaten Admin-only olduğu için bu kontrol
 * de tutarlı olarak yalnızca Admin'e gösterilir (bkz. `isAdmin`).
 */
function FindingAssigneeControl({ finding }: { finding: FindingResponse }) {
  const usersQuery = useUsers();
  const updateAssignee = useUpdateFindingAssignee();
  const [error, setError] = useState<string | null>(null);

  const users = usersQuery.data?.ok ? (usersQuery.data.data ?? []) : [];

  async function handleChange(value: string) {
    setError(null);
    const userId = value === UNASSIGNED ? null : value;
    const result = await updateAssignee.mutateAsync({ findingId: finding.id, userId });
    if (!result.ok) {
      setError(result.message ?? "Atama güncellenemedi.");
    }
  }

  return (
    <div className="flex flex-col gap-2 rounded-md border p-3">
      <label className="flex flex-col gap-1 text-sm">
        Atanan
        <Select
          value={finding.assignedToUserId ?? UNASSIGNED}
          onValueChange={handleChange}
          disabled={updateAssignee.isPending}
        >
          <SelectTrigger className="w-full">
            <SelectValue placeholder="Atanmadı" />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value={UNASSIGNED}>Atanmadı</SelectItem>
            {users.map((user) => (
              <SelectItem key={user.id} value={user.id}>
                {user.displayName}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </label>
      {error && <p className="text-xs text-destructive">{error}</p>}
    </div>
  );
}

function Field({
  label,
  value,
  className,
  hint,
}: {
  label: string;
  value: string;
  className?: string;
  hint?: string;
}) {
  return (
    <div className={className}>
      <dt className="inline-flex items-center gap-1 text-xs text-muted-foreground">
        {label}
        {hint && <InfoHint text={hint} />}
      </dt>
      <dd className="font-medium">{value}</dd>
    </div>
  );
}

/**
 * QODR-0089 — `explain-finding` (herhangi bir rol) ve `suggest-remediation`
 * (yalnızca Admin/Reviewer) için bağımsız trigger+sonuç kontrolleri.
 * `ModernizationRoadmapControl` ile aynı desen (senkron, polling yok).
 */
function FindingAiActions({ findingId, canSuggestRemediation }: { findingId: string; canSuggestRemediation: boolean }) {
  const explain = useExplainFinding();
  const suggest = useSuggestRemediation();
  const [explanation, setExplanation] = useState<string | null>(null);
  const [explanationSource, setExplanationSource] = useState<{ model: string; isStub: boolean } | null>(null);
  const [suggestionSource, setSuggestionSource] = useState<{ model: string; isStub: boolean } | null>(null);
  const [explainError, setExplainError] = useState<string | null>(null);
  const [suggestion, setSuggestion] = useState<string | null>(null);
  const [suggestError, setSuggestError] = useState<string | null>(null);

  async function handleExplain() {
    setExplainError(null);
    const result = await explain.mutateAsync(findingId);
    if (!result.ok) {
      setExplainError(result.message ?? "Açıklama üretilemedi.");
      return;
    }
    setExplanation(result.data?.text ?? null);
    setExplanationSource(result.data ? { model: result.data.model, isStub: result.data.isStub } : null);
  }

  async function handleSuggest() {
    setSuggestError(null);
    const result = await suggest.mutateAsync(findingId);
    if (!result.ok) {
      setSuggestError(result.message ?? "Remediation önerisi üretilemedi.");
      return;
    }
    setSuggestion(result.data?.text ?? null);
    setSuggestionSource(result.data ? { model: result.data.model, isStub: result.data.isStub } : null);
  }

  return (
    <div className="flex flex-col gap-3 rounded-md border p-3">
      <div>
        <h3 className="inline-flex items-center gap-1.5 text-xs font-semibold tracking-wide text-muted-foreground uppercase">
          <Sparkles className="size-3.5" />
          Bu Bulguya Özel Analiz (AI)
          <InfoHint text="Yukarıdaki 'Kural Bilgisi' bu RuleId için HER ZAMAN AYNI, genel bir referanstır (AI kullanmaz). Aşağıdaki iki buton ise bu BELİRLİ bulgunun şu anki durumuna (lifecycle status, bu taramanın risk skoruna/gate sonucuna katkısı) bakan, bulgudan bulguya değişen dinamik bir AI analizi üretir — jenerik açıklamayı/kod örneğini tekrarlamaz, onun yerine 'şimdi ne yapmalıyım' sorusuna odaklanır." />
        </h3>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <Button size="sm" variant="outline" onClick={handleExplain} disabled={explain.isPending}>
          <Sparkles className="size-3.5" />
          {explain.isPending ? "Açıklanıyor..." : "Açıkla (AI)"}
        </Button>
        <InfoHint text="Bu bulgunun GÜNCEL durumunu açıklar: lifecycle status'ü (Open/InReview/AcceptedRisk vb.) ne anlama geliyor, bu bulgu taramanın Gate sonucuna (Pass/Warn/Block) ve risk skoruna nasıl katkıda bulunuyor, ve şimdi tek bir sonraki adım olarak ne yapmalısınız. Kural Bilgisi'ndeki genel açıklamayı tekrarlamaz. Yalnızca redakte edilmiş metadata ve bulgunun üyesinden alınmış KISA, redakte edilmiş (sırlar/kişisel veri maskeli) bir kod dilimi gönderilir — tüm dosya/depo asla gönderilmez; sır bulgularında kod dilimi hiç gönderilmez." />
        {canSuggestRemediation && (
          <>
            <Button size="sm" variant="outline" onClick={handleSuggest} disabled={suggest.isPending}>
              <Sparkles className="size-3.5" />
              {suggest.isPending ? "Öneriliyor..." : "Remediation Öner (AI)"}
            </Button>
            <InfoHint text="Kural Bilgisi'ndeki jenerik kod örneğini TEKRARLAMAZ. Bunun yerine, analyzer'ın bu bulguya özel 'Remediation Hint'ini temel alarak Qodrion'un kendi onay/dry-run akışında atılacak somut bir sonraki adımı önerir (ör. kaç onay gerektiğini, bu bulguyu Remediation Planı Oluştur'a nasıl ekleyeceğinizi). Öneri otomatik uygulanmaz — yalnızca bir rehberdir." />
          </>
        )}
      </div>

      {explain.isPending && <Skeleton className="h-16 w-full" />}
      {explainError && (
        <Alert variant="destructive">
          <AlertDescription>{explainError}</AlertDescription>
        </Alert>
      )}
      {explanation && (
        <div className="flex flex-col gap-1.5 rounded-md border bg-muted/20 p-3">
          <h4 className="inline-flex items-center gap-1.5 text-xs font-semibold tracking-wide text-muted-foreground uppercase">
            <Sparkles className="size-3.5" />
            AI Açıklaması
          </h4>
          <AiProviderNotice model={explanationSource?.model} isStub={explanationSource?.isStub} />
          <SimpleMarkdown text={explanation} />
        </div>
      )}

      {suggest.isPending && <Skeleton className="h-16 w-full" />}
      {suggestError && (
        <Alert variant="destructive">
          <AlertDescription>{suggestError}</AlertDescription>
        </Alert>
      )}
      {suggestion && (
        <div className="flex flex-col gap-1.5 rounded-md border bg-muted/20 p-3">
          <h4 className="inline-flex items-center gap-1.5 text-xs font-semibold tracking-wide text-muted-foreground uppercase">
            <Wrench className="size-3.5" />
            AI Remediation Önerisi
          </h4>
          <AiProviderNotice model={suggestionSource?.model} isStub={suggestionSource?.isStub} />
          <SimpleMarkdown text={suggestion} />
        </div>
      )}
    </div>
  );
}
