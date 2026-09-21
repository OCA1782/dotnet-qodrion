"use client";

import { useState } from "react";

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
import { LifecycleStatusBadge, SeverityBadge } from "@/components/findings/severity-badge";
import { canManageProjects, canReviewFindings, isAdmin, isAdminOrApprover } from "@/lib/roles";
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
  const canApprove = isAdminOrApprover(role);

  const finding = findingQuery.data?.ok ? findingQuery.data.data : null;

  const minExpiresAt = new Date();
  minExpiresAt.setDate(minExpiresAt.getDate() + 1);
  const maxExpiresAt = new Date();
  maxExpiresAt.setDate(maxExpiresAt.getDate() + 90);

  return (
    <Dialog open={findingId !== null} onOpenChange={handleOpenChange}>
      <DialogContent className="max-h-[85vh] overflow-y-auto sm:max-w-xl">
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
            </div>

            <dl className="grid grid-cols-2 gap-3 text-sm">
              <Field label="Category" value={finding.category} />
              <Field label="Confidence" value={finding.confidence} />
              <Field label="File" value={finding.filePath} className="col-span-2 break-all" />
              <Field
                label="Lines"
                value={
                  finding.lineStart
                    ? `${finding.lineStart}${finding.lineEnd ? `-${finding.lineEnd}` : ""}`
                    : "—"
                }
              />
              <Field label="Evidence Type" value={finding.evidenceType} />
              <Field label="Evidence Hash" value={finding.evidenceHash ?? "—"} className="col-span-2 break-all" />
              <Field
                label="Analyzer"
                value={`${finding.analyzerName} (${finding.analyzerVersion})`}
                className="col-span-2"
              />
              {finding.remediationHint && (
                <Field label="Remediation Hint" value={finding.remediationHint} className="col-span-2" />
              )}
            </dl>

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

function Field({ label, value, className }: { label: string; value: string; className?: string }) {
  return (
    <div className={className}>
      <dt className="text-muted-foreground">{label}</dt>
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
  }

  async function handleSuggest() {
    setSuggestError(null);
    const result = await suggest.mutateAsync(findingId);
    if (!result.ok) {
      setSuggestError(result.message ?? "Remediation önerisi üretilemedi.");
      return;
    }
    setSuggestion(result.data?.text ?? null);
  }

  return (
    <div className="flex flex-col gap-2 rounded-md border p-3">
      <div className="flex flex-wrap gap-2">
        <Button size="sm" variant="outline" onClick={handleExplain} disabled={explain.isPending}>
          {explain.isPending ? "Açıklanıyor..." : "Açıkla"}
        </Button>
        {canSuggestRemediation && (
          <Button size="sm" variant="outline" onClick={handleSuggest} disabled={suggest.isPending}>
            {suggest.isPending ? "Öneriliyor..." : "Remediation Öner"}
          </Button>
        )}
      </div>

      {explainError && <p className="text-xs text-destructive">{explainError}</p>}
      {explanation && <div className="rounded-md bg-muted/30 p-2 text-xs whitespace-pre-wrap">{explanation}</div>}

      {suggestError && <p className="text-xs text-destructive">{suggestError}</p>}
      {suggestion && <div className="rounded-md bg-muted/30 p-2 text-xs whitespace-pre-wrap">{suggestion}</div>}
    </div>
  );
}
