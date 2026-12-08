"use client";

import { CheckCircle2, CircleDashed, Clock, FileText, FolderGit2, ScanSearch, ShieldAlert, Unlink } from "lucide-react";
import Link from "next/link";
import { useState } from "react";

import { SeverityBadge } from "@/components/findings/severity-badge";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { useConfirm } from "@/components/ui/confirm-dialog";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import type { PromptRunResponse } from "@/lib/api";
import {
  useDeletePromptRun,
  useFlagPromptRunForReview,
  usePromptRunDetail,
  useResolvePromptRunReview,
} from "@/lib/queries/use-ai";

export const TEMPLATE_LABELS: Record<string, string> = {
  GenerateReportNarrative: "Rapor özeti (AI anlatımı)",
  ModernizationRoadmap: "Modernizasyon yol haritası",
  ExplainFinding: "Bulgu açıklaması",
  SuggestRemediation: "Düzeltme önerisi",
};

const TEMPLATE_PURPOSE: Record<string, string> = {
  GenerateReportNarrative:
    "Taramadaki tüm bulguların özetini okunabilir bir metne çeviren AI çağrısı (Rapor Merkezi'ndeki “AI Narrative”).",
  ModernizationRoadmap: "Legacy kategorisindeki bulgulara dayanan modernizasyon yol haritasını üreten AI çağrısı.",
  ExplainFinding: "Tek bir bulgunun ne anlama geldiğini açıklayan AI çağrısı.",
  SuggestRemediation: "Tek bir bulgu için düzeltme önerisi üreten AI çağrısı.",
};

const STATUS_BADGE_VARIANT: Record<string, "outline" | "destructive" | "secondary"> = {
  Ok: "outline",
  NeedsReview: "destructive",
  Reviewed: "secondary",
};

const STATUS_LABEL: Record<string, string> = {
  Ok: "Ok — sorun yok",
  NeedsReview: "NeedsReview — inceleme bekliyor",
  Reviewed: "Reviewed — incelendi",
};

function fmt(value: string | null | undefined) {
  return value ? new Date(value).toLocaleString("tr-TR") : "—";
}

function Step({ icon, title, children, tone }: { icon: React.ReactNode; title: string; children: React.ReactNode; tone?: "warn" | "ok" | "muted" }) {
  const color = tone === "warn" ? "text-destructive" : tone === "ok" ? "text-success" : "text-muted-foreground";
  return (
    <li className="flex gap-3">
      <span className={`mt-0.5 shrink-0 ${color}`}>{icon}</span>
      <div className="min-w-0">
        <p className="text-sm font-medium">{title}</p>
        <div className="text-sm text-muted-foreground">{children}</div>
      </div>
    </li>
  );
}

function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section className="rounded-lg border p-4">
      <h3 className="mb-2 text-sm font-semibold">{title}</h3>
      {children}
    </section>
  );
}

/**
 * Bir AI kaydının tüm süreci tek yerde: ne olduğu, hangi proje/taramaya ait olduğu, ilgili bulgular,
 * otomatik kontrolün sonucu, inceleme geçmişi, yapılması gerekenler ve işlemler (incelemeye al / tamamla / sil).
 */
export function PromptRunDetailDialog({
  run,
  canDelete,
  onClose,
}: {
  run: PromptRunResponse | null;
  canDelete: boolean;
  onClose: () => void;
}) {
  const detailQuery = usePromptRunDetail(run?.id ?? null);
  const flagForReview = useFlagPromptRunForReview();
  const resolveReview = useResolvePromptRunReview();
  const deleteRun = useDeletePromptRun();
  const { confirm, confirmDialog } = useConfirm();
  const [note, setNote] = useState("");
  const [error, setError] = useState<string | null>(null);

  // Beklenmeyen/eksik yanıt gövdesi (ör. proxy veya hata sayfası) pencereyi çökertmesin: biçim doğrulanmazsa detay yok sayılır.
  const rawDetail = detailQuery.data?.ok ? detailQuery.data.data : null;
  const detail = rawDetail?.run && Array.isArray(rawDetail.findings) ? rawDetail : null;
  // Liste yenilenince güncel kayıt (durum) gelir; detay sorgusu ek bilgi (bulgular, inceleyen) içindir.
  const current = run ? (detail?.run && detail.run.id === run.id ? { ...detail.run, ...run } : run) : null;

  function close() {
    setNote("");
    setError(null);
    onClose();
  }

  async function handleFlag() {
    if (!run) return;
    setError(null);
    const result = await flagForReview.mutateAsync(run.id);
    if (!result.ok) setError(result.message ?? "İşaretlenemedi.");
  }

  async function handleResolve() {
    if (!run) return;
    setError(null);
    const result = await resolveReview.mutateAsync({ id: run.id, note });
    if (!result.ok) {
      setError(result.message ?? "İnceleme kapatılamadı.");
      return;
    }
    setNote("");
  }

  async function handleDelete() {
    if (!run) return;
    setError(null);
    const ok = await confirm({
      title: "AI kaydı silinsin mi?",
      description: "Bu AI denetim kaydı kalıcı olarak silinir. Bu işlem geri alınamaz.",
      confirmLabel: "Evet, sil",
    });
    if (!ok) return;
    const result = await deleteRun.mutateAsync(run.id);
    if (!result.ok) {
      setError(result.message ?? "Silinemedi.");
      return;
    }
    close();
  }

  const status = current?.status ?? "";
  const hasSource = Boolean(current?.projectId);

  return (
    <Dialog open={run !== null} onOpenChange={(open) => !open && close()}>
      <DialogContent className="max-h-[90vh] overflow-x-hidden overflow-y-auto sm:max-w-5xl">
        {confirmDialog}
        {current && (
          <>
            <DialogHeader>
              <DialogTitle className="flex flex-wrap items-center gap-2 pr-6">
                {TEMPLATE_LABELS[current.templateId] ?? current.templateId}
                <Badge variant={STATUS_BADGE_VARIANT[status] ?? "outline"}>{STATUS_LABEL[status] ?? status}</Badge>
              </DialogTitle>
              <DialogDescription>
                {TEMPLATE_PURPOSE[current.templateId] ?? "Bir AI çağrısının denetim kaydı."}
              </DialogDescription>
            </DialogHeader>

            <div className="flex flex-col gap-4">
              <div className="grid gap-4 md:grid-cols-2">
              <Section title="Süreç">
                <ol className="flex flex-col gap-3">
                  <Step icon={<Clock className="size-4" />} title={`1. AI çağrısı yapıldı — ${fmt(current.createdAtUtc)}`}>
                    Model: <strong>{current.model}</strong> · {current.tokenCount} token ·{" "}
                    {current.redactionApplied ? "gizli veri maskelendi" : "maskeleme gerekmedi"}
                  </Step>
                  {status === "Ok" ? (
                    <Step icon={<CheckCircle2 className="size-4" />} tone="ok" title="2. Otomatik güvenlik kontrolü geçti">
                      Yanıt kanıtlara uygun, yasak ifade içermiyor. İşlem gerekmez.
                    </Step>
                  ) : (
                    <Step icon={<ShieldAlert className="size-4" />} tone="warn" title="2. Otomatik kontrol / işaretleme: inceleme gerekli">
                      {current.reviewReason ?? "Neden kaydedilmemiş (eski kayıt)."}
                    </Step>
                  )}
                  {status === "Ok" && (
                    <Step icon={<CircleDashed className="size-4" />} tone="muted" title="3. İnceleme: gerekmiyor">
                      İsterseniz kaydı elle “incelemeye alabilirsiniz”.
                    </Step>
                  )}
                  {status === "NeedsReview" && (
                    <Step icon={<CircleDashed className="size-4" />} tone="warn" title="3. İnceleme: bekliyor">
                      Aşağıdaki “Yapmanız gerekenler”i izleyip incelemeyi tamamlayın.
                    </Step>
                  )}
                  {status === "Reviewed" && (
                    <Step icon={<CheckCircle2 className="size-4" />} tone="ok" title={`3. İnceleme tamamlandı — ${fmt(current.reviewedAtUtc)}`}>
                      İnceleyen: <strong>{detail?.reviewedByName ?? "—"}</strong>
                      {current.reviewNote ? <> · Not: “{current.reviewNote}”</> : " · Not girilmemiş"}
                    </Step>
                  )}
                </ol>
              </Section>

              <Section title="Hangi proje / tarama?">
                {hasSource ? (
                  <div className="flex flex-col gap-4">
                    <div className="flex items-start gap-3">
                      <div className="flex size-10 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
                        <FolderGit2 className="size-5" />
                      </div>
                      <div className="min-w-0">
                        <p className="text-xs uppercase tracking-wide text-muted-foreground">Proje</p>
                        <p className="flex flex-wrap items-center gap-2 text-base font-semibold">
                          <span className="break-words">{current.projectName}</span>
                          {current.projectArchived && <Badge variant="secondary">Arşivli</Badge>}
                        </p>
                      </div>
                    </div>
                    <div className="flex flex-wrap gap-2">
                      <Button asChild size="sm" variant="outline">
                        <Link href={`/projects/${current.projectId}`}>
                          <FolderGit2 className="size-4" /> Projeyi aç
                        </Link>
                      </Button>
                      {current.scanRunId && (
                        <Button asChild size="sm" variant="outline">
                          <Link href={`/scans/${current.scanRunId}`}>
                            <ScanSearch className="size-4" /> Taramayı aç
                          </Link>
                        </Button>
                      )}
                      {current.scanRunId && (
                        <Button asChild size="sm" variant="outline">
                          <Link href={`/scans/${current.scanRunId}/reports`}>
                            <FileText className="size-4" /> Rapor Merkezi
                          </Link>
                        </Button>
                      )}
                    </div>
                  </div>
                ) : (
                  <div className="flex items-start gap-3 rounded-md bg-muted/50 p-3">
                    <Unlink className="mt-0.5 size-5 shrink-0 text-muted-foreground" />
                    <p className="text-sm text-muted-foreground">
                      Bu kaydın projesi veya taraması silinmiş; yalnızca denetim izi olarak duruyor. Gerek yoksa aşağıdan silebilirsiniz.
                    </p>
                  </div>
                )}
              </Section>
              </div>

              <Section title={`Dayanak bulgular${detail ? ` (${detail.findingCount})` : ""}`}>
                {detailQuery.isLoading && <Skeleton className="h-16 w-full" />}
                {detail && detail.findings.length === 0 && (
                  <p className="text-sm text-muted-foreground">Bulgulara artık ulaşılamıyor (tarama silinmiş olabilir).</p>
                )}
                {detail && detail.findings.length > 0 && (
                  <ul className="flex flex-col gap-1.5">
                    {detail.findings.slice(0, 10).map((f) => (
                      <li key={f.id} className="flex items-start gap-2 text-sm">
                        <SeverityBadge severity={f.severity} />
                        <span className="min-w-0 flex-1">
                          <span className="font-medium">{f.ruleId}</span> — {f.title}
                          <span className="block break-all text-xs text-muted-foreground">
                            {f.filePath}
                            {f.lineStart ? `:${f.lineStart}` : ""}
                          </span>
                        </span>
                      </li>
                    ))}
                    {detail.findingCount > 10 && (
                      <li className="text-xs text-muted-foreground">… ve {detail.findingCount - 10} bulgu daha</li>
                    )}
                  </ul>
                )}
              </Section>

              <Section title="Yapmanız gerekenler">
                {status === "Ok" && (
                  <p className="text-sm text-muted-foreground">
                    Bir işlem gerekmez. Yanıttan şüphelendiyseniz <strong>İncelemeye al</strong> ile kaydı “inceleme bekliyor”a
                    taşıyıp ekip arkadaşlarınızın görmesini sağlayabilirsiniz.
                  </p>
                )}
                {status === "NeedsReview" && (
                  <ol className="list-decimal space-y-1 pl-5 text-sm text-muted-foreground">
                    <li>Yukarıdaki nedeni okuyun.</li>
                    <li>
                      {hasSource ? "Taramayı / Rapor Merkezi'ni açıp" : "İlgili rapora bakıp"} AI özetinin bulgularla uyumlu olduğunu kontrol edin.
                    </li>
                    <li>
                      Sorun yoksa not yazıp <strong>İncelemeyi tamamla</strong> deyin; kayıt “Reviewed” olur ve kimin ne zaman kapattığı
                      saklanır.
                    </li>
                  </ol>
                )}
                {status === "Reviewed" && <p className="text-sm text-muted-foreground">İnceleme tamamlandı; yapılacak bir şey yok.</p>}
              </Section>

              <details className="text-xs text-muted-foreground">
                <summary className="cursor-pointer text-sm">Teknik bilgiler</summary>
                <dl className="mt-2 grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 break-all">
                  <dt>Kayıt kimliği</dt>
                  <dd>{current.id}</dd>
                  <dt>Şablon</dt>
                  <dd>
                    {current.templateId} v{current.templateVersion}
                  </dd>
                  <dt>Bağlam hash</dt>
                  <dd>{current.contextHash}</dd>
                  <dt>Yanıt hash</dt>
                  <dd>{current.responseHash}</dd>
                </dl>
              </details>

              {error && (
                <Alert variant="destructive">
                  <AlertDescription>{error}</AlertDescription>
                </Alert>
              )}

              <div className="flex flex-wrap items-center justify-between gap-2 border-t pt-4">
                <div className="flex flex-wrap items-center gap-2">
                  {status === "Ok" && (
                    <Button variant="outline" onClick={handleFlag} disabled={flagForReview.isPending}>
                      İncelemeye al
                    </Button>
                  )}
                  {status === "NeedsReview" && (
                    <>
                      <Input
                        value={note}
                        onChange={(e) => setNote(e.target.value)}
                        placeholder="İnceleme notu (opsiyonel)"
                        aria-label="İnceleme notu"
                        className="h-9 w-56"
                      />
                      <Button onClick={handleResolve} disabled={resolveReview.isPending}>
                        {resolveReview.isPending ? "Kapatılıyor..." : "İncelemeyi tamamla"}
                      </Button>
                    </>
                  )}
                </div>
                <div className="flex items-center gap-2">
                  {canDelete && (
                    <Button variant="outline" className="text-destructive" onClick={handleDelete} disabled={deleteRun.isPending}>
                      Kaydı sil
                    </Button>
                  )}
                  <Button variant="outline" onClick={close}>
                    Kapat
                  </Button>
                </div>
              </div>
            </div>
          </>
        )}
      </DialogContent>
    </Dialog>
  );
}
