"use client";

import type { ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";

import { BackLink } from "@/components/ui/back-link";
import { WorkflowStepper, WORKFLOW_STEPS, firstIncompleteStep, workflowStepHref } from "@/components/workflow-stepper";
import { getScan } from "@/lib/api";
import { REJECTED_FLAG, setStepDone, useDoneSteps } from "@/lib/workflow-progress";

type StepperProps = Parameters<typeof WorkflowStepper>[0];

/** Sıradaki adım otomatik hesaplandığında gösterilen yönlendirme metinleri. */
const AUTO_MESSAGES: Record<number, string> = {
  2: "Taranacak kaynağı seçip taramayı başlatın.",
  3: "Risk skoruna ve Gate sonucuna bakın; okuyunca \"Risk skorunu okudum\" ile onaylayın.",
  4: "Bulguları inceleyin; bitince \"Bulguları inceledim\" ile onaylayın. İsterseniz düzeltme planı da başlatabilirsiniz (Adım 5, opsiyonel).",
  6: "Raporu oluşturup indirin; bu adım rapor üretilince tamamlanır.",
};

/**
 * İş akışındaki tüm sayfaların ortak üst alanı: geri bağlantısı → başlık (+ alt başlık, sağda eylem) →
 * iş akışı şeridi. Her sayfa aynı düzen ve aralıkla başlar; yalnızca içerik değişir.
 */
export function WorkflowPageHeader({
  backHref,
  backLabel,
  title,
  subtitle,
  actions,
  confirmLabel,
  scanStatus: scanStatusProp,
  ...stepper
}: {
  backHref?: string;
  backLabel: string;
  title: ReactNode;
  subtitle?: ReactNode;
  actions?: ReactNode;
  /** Sayfada tetiklenecek işlev yoksa sayfanın adımını onaylatan düğmenin metni (ör. "Bulguları inceledim"). */
  confirmLabel?: string;
  /** Taramanın durumu biliniyorsa verilir (yoksa sunucudan okunur). */
  scanStatus?: string;
} & Omit<StepperProps, "next"> & { next?: StepperProps["next"] }) {
  const { here, projectId, scanId } = stepper;
  const { next: explicitNext, ...stepperRest } = stepper;
  const done = useDoneSteps(scanId);
  const scanQuery = useQuery({
    queryKey: ["scan", scanId],
    queryFn: () => getScan(scanId as string),
    enabled: !!scanId && !scanStatusProp,
  });
  const scanStatus = scanStatusProp ?? (scanQuery.data?.ok ? scanQuery.data.data?.status : undefined);

  const completed = new Set<number>([1]); // bu sayfalar bir projenin içinde açılır
  const failed = new Set<number>();
  const rejected = new Set<number>();
  if (scanStatus === "Completed" || scanStatus === "PartialCompleted") completed.add(2);
  if (scanStatus === "Failed" || scanStatus === "Cancelled") failed.add(2);
  for (const step of done) {
    if (step === REJECTED_FLAG + 5) rejected.add(5);
    else if (step < REJECTED_FLAG) completed.add(step);
  }
  if (rejected.has(5)) completed.delete(5);

  // `next` verilmezse sıradaki adım, yapılanlara göre ilk yapılmamış zorunlu adımdır.
  const autoNext = explicitNext === undefined;
  const next = (autoNext ? firstIncompleteStep(completed) : explicitNext) as StepperProps["next"];
  const autoHref = autoNext && next !== null && next !== here ? workflowStepHref(next, projectId, scanId) : null;
  const auto =
    autoNext
      ? {
          message: next === null ? "Akış tamam. Bulguları düzelttikten sonra yeniden tarayarak skorun düşüp düşmediğini görebilirsiniz." : AUTO_MESSAGES[next],
          action: autoHref
            ? { label: `${WORKFLOW_STEPS[(next as number) - 1].title} →`, href: autoHref }
            : next === null && projectId
              ? { label: "Yeniden tara →", href: `/projects/${projectId}/scan/new` }
              : undefined,
        }
      : {};

  return (
    <header className="mb-6">
      <BackLink href={backHref} label={backLabel} />
      <div className="mb-5 flex flex-wrap items-start justify-between gap-4">
        <div className="min-w-0 space-y-1.5">
          <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>
          {subtitle && <div className="flex flex-wrap items-center gap-2 text-sm text-muted-foreground">{subtitle}</div>}
        </div>
        {actions && <div className="flex shrink-0 items-center gap-2">{actions}</div>}
      </div>
      <WorkflowStepper className="mb-0" completed={completed}
        failed={failed}
        rejected={rejected}
        next={next}
        confirm={
          confirmLabel && scanId
            ? { label: confirmLabel, done: done.has(here), onToggle: () => setStepDone(scanId, here, !done.has(here)) }
            : undefined
        }
        {...auto}
        {...stepperRest} />
    </header>
  );
}
