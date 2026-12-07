import Link from "next/link";
import { CornerDownRight } from "lucide-react";

import { Button } from "@/components/ui/button";
import { cn } from "@/lib/utils";

type StepNumber = 1 | 2 | 3 | 4 | 5 | 6;

/** Kılavuzdaki (Temel İş Akışı) 6 adım — ekranlarda aynı sırayla ve aynı adlarla gösterilir. */
export const WORKFLOW_STEPS = [
  { title: "Proje ekle" },
  { title: "Tarama başlat" },
  { title: "Risk skorunu oku" },
  { title: "Bulguları incele" },
  { title: "Düzeltme planı", optional: true },
  { title: "Rapor oluştur" },
] as const;

export type WorkflowAction = { label: string; href: string };

/**
 * Her adımın SAYFASI (1 adım = 1 sayfa; şeritteki numara hep aynı sayfaya gider):
 * 1 proje sayfası · 2 yeni tarama formu · 3 tarama sonucu · 4 bulgular (ve 5: düzeltme planı buradan
 * başlatılır) · 6 rapor merkezi. Gerekli bağlam (proje/tarama) yoksa null (adım tıklanamaz).
 */
export function workflowStepHref(step: number, projectId?: string, scanId?: string): string | null {
  switch (step) {
    case 1:
      return projectId ? `/projects/${projectId}` : null;
    case 2:
      return projectId ? `/projects/${projectId}/scan/new` : null;
    case 3:
      return scanId ? `/scans/${scanId}` : null;
    case 4:
    case 5:
      return scanId ? `/scans/${scanId}/findings` : null;
    case 6:
      return scanId ? `/scans/${scanId}/reports` : null;
    default:
      return null;
  }
}

/**
 * İş akışı şeridi iki ayrı şeyi gösterir: <b>buradasınız</b> (`here`: açık olan sayfanın adımı) ve
 * <b>sıradaki</b> (`next`: yapmanız önerilen adım; yoksa akış tamamdır). `next`'ten önceki adımlar
 * tamamlanmış (yeşil) sayılır; opsiyonel "Düzeltme planı" yalnızca burada açıkken yeşil olur.
 */
export function WorkflowStepper({
  here,
  hereSub,
  next,
  nextLabel = "Sıradaki",
  message,
  action,
  projectId,
  scanId,
  className,
}: {
  here: StepNumber;
  /**
   * Açık sayfa şeritteki bir adımın kendisi değil, o adımın ardından açılan bir alt ekransa (ör. proje
   * listesinden açılan proje detayı) adı. Adım "yapıldı" kalır; altına "↳ alt ekran" oku konur.
   */
  hereSub?: string;
  next: StepNumber | null;
  /** Sıradaki adımın etiketi (ör. tarama sürerken "Devam ediyor"). */
  nextLabel?: string;
  message?: string;
  action?: WorkflowAction;
  projectId?: string;
  scanId?: string;
  className?: string;
}) {
  const progress = next === null ? 6 : next - 1; // bu adıma kadar (dahil) tamamlanmış
  const hereStep = WORKFLOW_STEPS[here - 1];
  const nextStep = next === null ? null : WORKFLOW_STEPS[next - 1];

  return (
    <section aria-label="İş akışı" className={cn("mb-6 rounded-xl border bg-card px-4 pt-5 pb-4 shadow-sm", className)}>
      <ol className="flex items-start">
        {WORKFLOW_STEPS.map((s, index) => {
          const number = (index + 1) as StepNumber;
          const isHere = number === here && !hereSub;
          const isSubParent = number === here && !!hereSub;
          const isNext = number === next;
          const isOptional = "optional" in s && s.optional;
          // opsiyonel adım, üzerinde bulunulmuyorsa "yapıldı" sayılmaz (bilmiyoruz)
          const done = number <= progress && !(isOptional && !isHere && !isSubParent);
          const href = isHere || isSubParent ? null : workflowStepHref(number, projectId, scanId);

          const circle = (
            <span
              className={cn(
                "relative z-10 flex size-9 items-center justify-center rounded-full border-2 text-sm font-semibold transition-all duration-200",
                done && "border-success bg-success text-white",
                isNext && "border-primary bg-primary text-primary-foreground shadow-md shadow-primary/30",
                !done && !isNext && "border-muted-foreground/30 bg-card text-muted-foreground",
                isOptional && !done && !isNext && "border-dashed",
                isHere && "ring-2 ring-foreground/70 ring-offset-2 ring-offset-card",
                href && "group-hover:scale-110 group-hover:shadow-md",
              )}
            >
              {isNext && (
                <span
                  aria-hidden
                  className="absolute inset-0 -z-10 rounded-full bg-primary/40 motion-safe:animate-ping"
                />
              )}
              {number}
            </span>
          );

          const label = (
            <span
              className={cn(
                "mt-2 flex max-w-[7.5rem] flex-col items-center text-center text-xs leading-tight",
                isHere || isNext ? "font-semibold text-foreground" : done ? "font-medium text-success" : "text-muted-foreground",
              )}
            >
              {s.title}
              {isOptional && <span className="text-[10px] font-normal text-muted-foreground">opsiyonel</span>}
              {isHere && <span className="mt-0.5 rounded bg-foreground px-1.5 py-px text-[10px] text-background">buradasınız</span>}
              {isSubParent && (
                <span className="mt-1 inline-flex items-center gap-0.5 rounded bg-foreground px-1.5 py-px text-[10px] text-background">
                  <CornerDownRight aria-hidden className="size-3" />
                  {hereSub}
                </span>
              )}
              {isNext && !isHere && (
                <span className="mt-0.5 rounded bg-primary px-1.5 py-px text-[10px] text-primary-foreground">{nextLabel}</span>
              )}
            </span>
          );

          return (
            <li
              key={s.title}
              aria-current={isHere || isSubParent ? "page" : undefined}
              className="relative flex flex-1 flex-col items-center"
            >
              {/* bağlantı çizgisi: bu adımın dairesinden sonrakine; kat edilen yol yeşil */}
              {index < WORKFLOW_STEPS.length - 1 && (
                <span
                  aria-hidden
                  className={cn(
                    "absolute top-[17px] left-1/2 h-0.5 w-full transition-colors duration-300",
                    number + 1 <= progress ? "bg-success" : "bg-border",
                  )}
                />
              )}
              {href ? (
                <Link
                  href={href}
                  title={`Adım ${number}: ${s.title} sayfasına git`}
                  className="group flex flex-col items-center rounded-md px-1 pb-1 outline-none focus-visible:ring-2 focus-visible:ring-primary/50"
                >
                  {circle}
                  {label}
                </Link>
              ) : (
                <div
                  className="flex flex-col items-center px-1 pb-1"
                  title={isHere || isSubParent ? "Şu an bu adımın sayfasındasınız" : "Bu adım için henüz sayfa yok"}
                >
                  {circle}
                  {label}
                </div>
              )}
            </li>
          );
        })}
      </ol>

      <div className="mt-4 flex flex-wrap items-center justify-between gap-3 border-t pt-3">
        <p className="min-w-0 flex-1 text-sm">
          <span className="font-medium">
            {hereSub
              ? `Buradasınız: ${hereSub} (Adım ${here} — ${hereStep.title} sonrası alt ekran).`
              : `Buradasınız: Adım ${here} — ${hereStep.title}.`}
          </span>{" "}
          {nextStep && next !== here && (
            <span className="font-medium">
              Sıradaki: Adım {next} — {nextStep.title}.
            </span>
          )}
          {next === null && <span className="font-medium">Akışın tüm adımları tamam.</span>}{" "}
          {message && <span className="text-muted-foreground">{message}</span>}
        </p>
        {action && (
          <Button asChild>
            <Link href={action.href}>{action.label}</Link>
          </Button>
        )}
      </div>
    </section>
  );
}
