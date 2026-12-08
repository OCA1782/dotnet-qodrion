"use client";

import { use, useEffect, useState } from "react";
import type { FormEvent } from "react";
import { CircleCheck, Clock3, GitCommitHorizontal, XCircle } from "lucide-react";

import { recordRemediationPlanStatus } from "@/lib/workflow-progress";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { BackLink } from "@/components/ui/back-link";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { SeverityBadge } from "@/components/findings/severity-badge";
import { UnifiedDiffViewer } from "@/components/remediation/unified-diff-viewer";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { canManageProjects, isApprover } from "@/lib/roles";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import {
  useApproveRemediationPlan,
  useLatestValidationResult,
  usePatchRun,
  useRollbackGuidance,
  usePlanFindings,
  useRejectRemediationPlan,
  useMarkRemediationApplied,
  useRemediationPlan,
  useTriggerDryRun,
} from "@/lib/queries/use-remediation";

const PATCH_RUN_IN_PROGRESS = new Set(["Queued", "DryRunning"]);
const PATCH_RUN_FAILED_STATUSES = new Set(["DryRunFailed", "Failed"]);

export default function RemediationPlanDetailPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params);
  const planQuery = useRemediationPlan(id);
  const currentUser = useCurrentUser();
  const approvePlan = useApproveRemediationPlan(id);
  const rejectPlan = useRejectRemediationPlan(id);
  const triggerDryRun = useTriggerDryRun(id);
  const latestValidation = useLatestValidationResult(id);

  const [rejecting, setRejecting] = useState(false);
  const [rejectReason, setRejectReason] = useState("");
  const [actionError, setActionError] = useState<string | null>(null);
  const [dryRunPath, setDryRunPath] = useState("");
  const [activePatchRunId, setActivePatchRunId] = useState<string | null>(null);
  const markApplied = useMarkRemediationApplied(id);
  const [commitRef, setCommitRef] = useState("");
  const [appliedBranch, setAppliedBranch] = useState("");
  const [appliedNote, setAppliedNote] = useState("");

  const patchRunId = activePatchRunId ?? (latestValidation.data?.ok ? (latestValidation.data.data?.id ?? null) : null);

  const role = currentUser.data?.ok ? currentUser.data.data?.role : undefined;
  // Policies.ApproverOnly — remediation onay/red (v6.1 §4: yalnızca Approver) (bkz. RemediationPlanEndpoints).
  const canApprove = isApprover(role);
  // Policies.AdminOrReviewer — plan oluşturma/dry-run tetikleme.
  const canManage = canManageProjects(role);

  const plan = planQuery.data?.ok ? planQuery.data.data : null;
  const findingIds = plan?.findingIds ?? [];
  const findingsQuery = usePlanFindings(findingIds);

  // İş akışı şeridi (Adım 5): plan onaylandıysa yapıldı, reddedildiyse gri "reddedildi" gösterilir.
  const planScanId = findingsQuery.data?.find((result) => result.ok)?.data?.scanRunId;
  const planStatus = plan?.status;
  useEffect(() => {
    if (planScanId && planStatus) recordRemediationPlanStatus(planScanId, planStatus);
  }, [planScanId, planStatus]);

  async function handleApprove() {
    setActionError(null);
    const result = await approvePlan.mutateAsync();
    if (!result.ok) {
      setActionError(result.message ?? "Plan onaylanamadı.");
    }
  }

  async function handleReject() {
    setActionError(null);
    if (!rejectReason.trim()) {
      setActionError("Reddetmek için bir gerekçe (Reason) gereklidir.");
      return;
    }
    const result = await rejectPlan.mutateAsync(rejectReason.trim());
    if (!result.ok) {
      setActionError(result.message ?? "Plan reddedilemedi.");
      return;
    }
    setRejecting(false);
    setRejectReason("");
  }

  async function handleMarkApplied(e: FormEvent) {
    e.preventDefault();
    setActionError(null);
    if (!commitRef.trim()) {
      setActionError("Commit/değişiklik referansı zorunludur.");
      return;
    }
    const result = await markApplied.mutateAsync({
      commitRef: commitRef.trim(),
      branch: appliedBranch.trim() || undefined,
      note: appliedNote.trim() || undefined,
    });
    if (!result.ok) {
      setActionError(result.message ?? "Uygulama kaydı oluşturulamadı.");
      return;
    }
    setCommitRef("");
    setAppliedBranch("");
    setAppliedNote("");
  }

  async function handleTriggerDryRun(e: FormEvent) {
    e.preventDefault();
    setActionError(null);
    const result = await triggerDryRun.mutateAsync(dryRunPath);
    if (!result.ok || !result.data) {
      setActionError(result.message ?? "Dry-run başlatılamadı.");
      return;
    }
    setActivePatchRunId(result.data.id);
  }

  if (planQuery.isLoading) {
    return (
      <div className="mx-auto max-w-3xl">
        <Skeleton className="h-8 w-64" />
      </div>
    );
  }

  if (!plan) {
    return (
      <div className="mx-auto max-w-3xl">
        <BackLink label="Geri Dön" />
        <Alert variant="destructive">
          <AlertDescription>{planQuery.data?.message ?? "Plan bulunamadı."}</AlertDescription>
        </Alert>
      </div>
    );
  }

  const firstFinding = findingsQuery.data?.find((result) => result.ok)?.data;

  return (
    <div className="mx-auto max-w-3xl">
      <BackLink
        href={firstFinding ? `/scans/${firstFinding.scanRunId}/findings` : undefined}
        label="Bulgulara Dön"
      />
      <div className="mb-6 flex items-center justify-between gap-4">
        <h1 className="text-2xl font-semibold">Remediation Planı</h1>
        <Badge
          variant={plan.status === "Rejected" ? "destructive" : plan.status === "Approved" ? "outline" : "secondary"}
        >
          {plan.status}
        </Badge>
      </div>

      <GuideBanner
        items={[
          { term: "1. PendingApproval", description: "Onay bekliyor.", icon: Clock3 },
          { term: "2. Approved", description: "Onaylandı; dry-run tetiklenebilir.", icon: CircleCheck },
          {
            term: "3. Dry-Run",
            description: "Gerçek bir git diff üretilir — hiçbir değişiklik otomatik uygulanmaz veya commit edilmez.",
            icon: GitCommitHorizontal,
          },
          { term: "veya: Rejected", description: "Gerekçeyle reddedildi.", icon: XCircle },
        ]}
      >
        <p>Üretilen diff&apos;i uygulamak her zaman manuel bir karardır.</p>
      </GuideBanner>

      <Card className="mb-4">
        <CardHeader>
          <CardTitle>Bulgular ({findingIds.length})</CardTitle>
        </CardHeader>
        <CardContent className="flex flex-col gap-2">
          {findingsQuery.isLoading && <Skeleton className="h-10 w-full" />}
          {findingsQuery.data?.map((result, index) =>
            result.ok && result.data ? (
              <div key={result.data.id} className="flex items-center gap-2 text-sm">
                <span className="font-mono text-xs text-muted-foreground">{result.data.ruleId}</span>
                <span>{result.data.title}</span>
                <SeverityBadge severity={result.data.severity} />
              </div>
            ) : (
              <div key={findingIds[index]} className="text-sm text-muted-foreground">
                {findingIds[index]} (yüklenemedi)
              </div>
            ),
          )}
        </CardContent>
      </Card>

      {plan.status === "Rejected" && plan.rejectionReason && (
        <Alert variant="destructive" className="mb-4">
          <AlertDescription>Reddedildi: {plan.rejectionReason}</AlertDescription>
        </Alert>
      )}

      {actionError && (
        <Alert variant="destructive" className="mb-4">
          <AlertDescription>{actionError}</AlertDescription>
        </Alert>
      )}

      {plan.status === "PendingApproval" && canApprove && (
        <Card className="mb-4">
          <CardHeader>
            <CardTitle className="inline-flex items-center gap-1">
              Onay
              <InfoHint text="Yalnızca Approver rolündeki kullanıcılar onaylayabilir/reddedebilir. Plan birden fazla onay gerektiriyorsa (N-of-M), her onay ayrı bir kullanıcıdan gelmelidir — aynı kişi iki kez onaylayarak sayıyı tamamlayamaz." />
            </CardTitle>
          </CardHeader>
          <CardContent className="flex flex-col gap-3">
            {plan.requiredApprovalCount > 1 && (
              <p className="text-sm text-muted-foreground">
                {plan.approvedCount}/{plan.requiredApprovalCount} onaylandı
              </p>
            )}
            {!rejecting ? (
              <div className="flex gap-2">
                <Button size="sm" onClick={handleApprove} disabled={approvePlan.isPending}>
                  Onayla
                </Button>
                <Button size="sm" variant="outline" onClick={() => setRejecting(true)}>
                  Reddet
                </Button>
              </div>
            ) : (
              <div className="flex flex-col gap-2">
                <label className="flex flex-col gap-1 text-sm">
                  Reddetme gerekçesi
                  <Input value={rejectReason} onChange={(e) => setRejectReason(e.target.value)} required />
                </label>
                <div className="flex justify-end gap-2">
                  <Button size="sm" variant="outline" onClick={() => setRejecting(false)}>
                    Vazgeç
                  </Button>
                  <Button size="sm" variant="destructive" onClick={handleReject} disabled={rejectPlan.isPending}>
                    Reddi Onayla
                  </Button>
                </div>
              </div>
            )}
          </CardContent>
        </Card>
      )}

      {plan.status === "Approved" && canManage && (
        <Card className="mb-4">
          <CardHeader>
            <CardTitle className="inline-flex items-center gap-1">
              Dry-Run Tetikle
              <InfoHint text="Belirttiğiniz yerel klasördeki koda karşı bir 'kuru deneme' çalıştırır: gerçek bir git branch/commit/push YAPILMAZ — yalnızca uygulanabilecek değişikliği gösteren bir unified diff metni üretilir. Diff'i uygulamak tamamen sizin elinizdedir." />
            </CardTitle>
          </CardHeader>
          <CardContent>
            <form onSubmit={handleTriggerDryRun} className="flex flex-col gap-3">
              <label className="flex flex-col gap-1 text-sm">
                Local klasör yolu
                <Input
                  value={dryRunPath}
                  onChange={(e) => setDryRunPath(e.target.value)}
                  placeholder="C:\Projeler\OrnekProje"
                  required
                />
              </label>
              <Button type="submit" size="sm" className="w-fit" disabled={triggerDryRun.isPending}>
                {triggerDryRun.isPending ? "Başlatılıyor..." : "Dry-Run Başlat"}
              </Button>
            </form>
          </CardContent>
        </Card>
      )}

      {patchRunId && <PatchRunViewer patchRunId={patchRunId} />}

      {plan.status === "Approved" && plan.appliedAtUtc && (
        <Card className="mt-4" aria-label="Uygulama kaydı">
          <CardHeader>
            <CardTitle>Geliştirici uyguladı</CardTitle>
          </CardHeader>
          <CardContent className="flex flex-col gap-1 text-sm">
            <p>
              <span className="text-muted-foreground">Commit/referans:</span>{" "}
              <span className="font-mono">{plan.appliedCommitRef}</span>
            </p>
            {plan.appliedBranch && (
              <p>
                <span className="text-muted-foreground">Dal:</span> <span className="font-mono">{plan.appliedBranch}</span>
              </p>
            )}
            {plan.appliedNote && (
              <p>
                <span className="text-muted-foreground">Not:</span> {plan.appliedNote}
              </p>
            )}
            <p className="text-xs text-muted-foreground">
              Bildirim zamanı: {new Date(plan.appliedAtUtc).toLocaleString("tr-TR")}. Kayıt denetim günlüğüne işlendi.
              Bulguların &quot;Fixed&quot; olması için projeyi yeniden tarayın; doğrulamayı tarama yapar.
            </p>
          </CardContent>
        </Card>
      )}

      {plan.status === "Approved" && !plan.appliedAtUtc && canManage && (
        <Card className="mt-4">
          <CardHeader>
            <CardTitle className="inline-flex items-center gap-1">
              Uygulandığını Bildir
              <InfoHint text="Araç hiçbir değişikliği commit/push etmez; bunu geliştirici kendi deposunda yapar. Uyguladıktan sonra commit referansını (hash/PR) buraya girin: kim, ne zaman, hangi commit ile bildirdi denetim günlüğüne yazılır. Bulgular bu adımla otomatik kapanmaz; yeniden tarama doğrular." />
            </CardTitle>
          </CardHeader>
          <CardContent>
            <form onSubmit={handleMarkApplied} className="flex flex-col gap-3">
              <label className="flex flex-col gap-1 text-sm">
                Commit hash veya PR bağlantısı
                <Input value={commitRef} onChange={(e) => setCommitRef(e.target.value)} placeholder="ör. a1b2c3d" required />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Dal (opsiyonel)
                <Input value={appliedBranch} onChange={(e) => setAppliedBranch(e.target.value)} placeholder="ör. fix/qodrion-sql-injection" />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Not (opsiyonel)
                <Input value={appliedNote} onChange={(e) => setAppliedNote(e.target.value)} />
              </label>
              <Button type="submit" size="sm" className="w-fit" disabled={markApplied.isPending}>
                {markApplied.isPending ? "Kaydediliyor..." : "Uyguladım, kaydet"}
              </Button>
            </form>
          </CardContent>
        </Card>
      )}
    </div>
  );
}

/**
 * QODR-0172 — v6.1 §12: otomatik geri alma YOK; kullanıcı manuel döner. Rehber gösterildiğinde API `RollbackGuidanceShown`
 * audit olayını yazar (bu yüzden metin sayfada sabit durmaz, bir tıkla getirilir).
 */
function RollbackGuidance({ patchRunId }: { patchRunId: string }) {
  const guidance = useRollbackGuidance(patchRunId);
  const result = guidance.data;

  return (
    <div className="flex flex-col gap-2 rounded-md border p-3 text-sm">
      {!result?.ok && (
        <div>
          <Button size="sm" variant="outline" onClick={() => guidance.mutate()} disabled={guidance.isPending}>
            Geri alma rehberini göster
          </Button>
          {result && !result.ok && (
            <p className="mt-2 text-xs text-destructive">{result.message ?? "Rehber yüklenemedi."}</p>
          )}
        </div>
      )}
      {result?.ok && result.data && (
        <>
          <span className="font-medium">Geri alma rehberi (otomatik geri alma yoktur)</span>
          <ol className="list-decimal space-y-1 pl-5 text-muted-foreground">
            {result.data.steps.map((step) => (
              <li key={step}>{step}</li>
            ))}
          </ol>
        </>
      )}
    </div>
  );
}

function PatchRunViewer({ patchRunId }: { patchRunId: string }) {
  const patchRunQuery = usePatchRun(patchRunId);

  if (patchRunQuery.isLoading) {
    return <Skeleton className="h-40 w-full" />;
  }

  if (!patchRunQuery.data?.ok || !patchRunQuery.data.data) {
    return (
      <Alert variant="destructive">
        <AlertDescription>{patchRunQuery.data?.message ?? "Patch run yüklenemedi."}</AlertDescription>
      </Alert>
    );
  }

  const patchRun = patchRunQuery.data.data;

  return (
    <Card>
      <CardHeader>
        <div className="flex items-center justify-between">
          <CardTitle className="inline-flex items-center gap-1">
            Dry-Run Sonucu
            <InfoHint text="DryRunSucceeded: diff başarıyla üretildi, aşağıda inceleyip isterseniz kendiniz uygulayabilirsiniz. DryRunFailed/Failed: patch şablonu bu kod tabanına uygulanamadı — ayrıntı için hata mesajına bakın." />
          </CardTitle>
          <Badge
            variant={
              PATCH_RUN_FAILED_STATUSES.has(patchRun.status)
                ? "destructive"
                : patchRun.status === "DryRunSucceeded"
                  ? "outline"
                  : "secondary"
            }
          >
            {patchRun.status}
          </Badge>
        </div>
      </CardHeader>
      <CardContent className="flex flex-col gap-3">
        {PATCH_RUN_IN_PROGRESS.has(patchRun.status) && (
          <p className="text-sm text-muted-foreground">
            Dry-run çalışıyor, bu bölüm 2 saniyede bir otomatik güncellenir.
          </p>
        )}

        {PATCH_RUN_FAILED_STATUSES.has(patchRun.status) && (
          <Alert variant="destructive">
            <AlertDescription>{patchRun.validationDiagnostics ?? "Dry-run başarısız oldu."}</AlertDescription>
          </Alert>
        )}

        {patchRun.buildOutcome && <BuildOutcomeNote outcome={patchRun.buildOutcome} />}

        {patchRun.status === "DryRunSucceeded" && patchRun.diffText && (
          <>
            <UnifiedDiffViewer diffText={patchRun.diffText} />
            {patchRun.branchSuggestion && (
              <div className="flex flex-col gap-1 rounded-md border bg-muted/30 p-3" role="region" aria-label="Yerel dal önerisi">
                <h4 className="text-xs font-semibold tracking-wide text-muted-foreground uppercase">Yerel dal önerisi</h4>
                <pre className="text-xs whitespace-pre-wrap">{patchRun.branchSuggestion}</pre>
              </div>
            )}
            <RollbackGuidance patchRunId={patchRun.id} />
          </>
        )}
      </CardContent>
    </Card>
  );
}

const BUILD_OUTCOME_TEXT: Record<string, { label: string; ok: boolean }> = {
  Passed: { label: "Yamalı kopyada build ve testler başarılı.", ok: true },
  BuildFailed: { label: "Yamalı kopyada derleme başarısız.", ok: false },
  TestsFailed: { label: "Yamalı kopyada testler başarısız.", ok: false },
  TimedOut: { label: "Build/test zaman aşımına uğradı.", ok: false },
  NotRun: { label: "Build doğrulanamadı — yalnızca söz dizimi denetlendi (Worker'da BuildTest kapalı ya da SDK yok).", ok: false },
};

/** QODR-0175 — dry-run build sonucu: kaynak klasöre dokunulmadan geçici kopyada doğrulanır. */
function BuildOutcomeNote({ outcome }: { outcome: string }) {
  const info = BUILD_OUTCOME_TEXT[outcome] ?? { label: outcome, ok: false };
  return (
    <p
      role="status"
      aria-label="Build doğrulaması"
      className={info.ok ? "text-sm text-success" : "text-sm text-muted-foreground"}
    >
      {info.label}
    </p>
  );
}
