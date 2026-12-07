import Link from "next/link";
import { ArrowDown, ArrowRight, Ban, Check, CheckCircle2, MapPin, X } from "lucide-react";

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

/** Zorunlu adımların sırası (5. adım opsiyoneldir). */
export const REQUIRED_STEPS = [1, 2, 3, 4, 6] as const;

/** `step` adımına geçmeden önce tamamlanması gereken adımlar (5. adım için 1-4; opsiyonel adım zorunlu değildir). */
export function prerequisitesOf(step: number): number[] {
  if (step === 5) return [1, 2, 3, 4];
  return REQUIRED_STEPS.filter((s) => s < step);
}

/** Tamamlanmış adımlara göre ilk yapılmamış zorunlu adım; hepsi tamamsa null. */
export function firstIncompleteStep(completed: ReadonlySet<number>): number | null {
  return REQUIRED_STEPS.find((s) => !completed.has(s)) ?? null;
}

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
  completed,
  failed,
  rejected,
  confirm,
  next,
  nextLabel,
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
  /**
   * Gerçekten yapılmış adımlar (numara kümesi). Verilirse her adımın "yapıldı" durumu yalnızca buna göre
   * belirlenir: atlanan adım yapılmış görünmez. Verilmezse `next`'ten önceki adımlar yapılmış sayılır.
   */
  completed?: ReadonlySet<number>;
  /** İptal edilen / başarısız olan adımlar (kırmızı). */
  failed?: ReadonlySet<number>;
  /** Reddedilen adımlar (gri; ör. reddedilen düzeltme planı). */
  rejected?: ReadonlySet<number>;
  /**
   * Sayfada tetiklenecek bir işlev yoksa kullanıcının "kontrol ettim / okudum" diye onayladığı düğme.
   * Sayfayı açmak adımı tamamlamaz; yalnızca bu onay (ya da sayfadaki gerçek işlem) tik verir.
   */
  confirm?: { label: string; done: boolean; onToggle: () => void };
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
    <section aria-label="İş akışı" className={cn("mb-6 rounded-xl border bg-card p-5 shadow-sm", className)}>
      <ol className="flex items-start">
        {WORKFLOW_STEPS.map((s, index) => {
          const number = (index + 1) as StepNumber;
          const isHere = number === here && !hereSub;
          const isSubParent = number === here && !!hereSub;
          const isNext = number === next;
          const isOptional = "optional" in s && s.optional;
          // opsiyonel adım, üzerinde bulunulmuyorsa "yapıldı" sayılmaz (bilmiyoruz)
          const done = completed
            ? completed.has(number)
            : number <= progress && !(isOptional && !isHere && !isSubParent);
          const isRejected = !!rejected?.has(number);
          const isFailed = !isRejected && !!failed?.has(number);
          const isDone = done && !isRejected && !isFailed;
          const isNextOpen = isNext && !isDone && !isRejected && !isFailed;
          const isPending = !isDone && !isNextOpen && !isRejected && !isFailed; // henüz başlanmadı
          const missing = completed ? prerequisitesOf(number).find((p) => !completed.has(p)) : undefined;
          const locked = missing !== undefined && !isHere && !isSubParent;
          const href = isHere || isSubParent || locked ? null : workflowStepHref(number, projectId, scanId);

          const circle = (
            <span
              className={cn(
                "relative z-10 flex size-9 items-center justify-center rounded-full border-2 text-sm font-semibold transition-all duration-200",
                isDone && "border-success bg-success text-white",
                isNextOpen && "border-primary bg-primary text-primary-foreground shadow-md shadow-primary/30",
                isPending && "border-amber-400 bg-amber-100 text-amber-800 dark:bg-amber-400/20 dark:text-amber-200",
                isPending && isOptional && "border-dashed",
                isFailed && "border-red-500 bg-red-500 text-white",
                isRejected && "border-gray-400 bg-gray-300 text-gray-700 dark:bg-gray-600 dark:text-gray-100",
                isHere && "ring-2 ring-foreground/70 ring-offset-2 ring-offset-card",
                href && "group-hover:scale-110 group-hover:shadow-md",
              )}
            >
              {isNextOpen && (
                <span
                  aria-hidden
                  className="absolute inset-0 -z-10 rounded-full bg-primary/40 motion-safe:animate-ping"
                />
              )}
              {number}
              {isFailed && (
                <span
                  aria-label="iptal edildi / başarısız"
                  className="absolute -top-1 -right-1 flex size-4 items-center justify-center rounded-full border-2 border-card bg-white text-red-600 shadow-sm"
                >
                  <X aria-hidden className="size-2.5 stroke-[4]" />
                </span>
              )}
              {isRejected && (
                <span
                  aria-label="reddedildi"
                  className="absolute -top-1 -right-1 flex size-4 items-center justify-center rounded-full border-2 border-card bg-white text-gray-600 shadow-sm"
                >
                  <Ban aria-hidden className="size-2.5 stroke-[3]" />
                </span>
              )}
              {isDone && (
                <span
                  aria-label="tamamlandı"
                  className="absolute -top-1 -right-1 flex size-4 items-center justify-center rounded-full border-2 border-card bg-white text-success shadow-sm"
                >
                  <Check aria-hidden className="size-2.5 stroke-[4]" />
                </span>
              )}
            </span>
          );

          const label = (
            <span
              className={cn(
                "mt-2 flex max-w-[7.5rem] flex-col items-center text-center text-xs leading-tight",
                isHere || isNextOpen
                  ? "font-semibold text-foreground"
                  : isDone
                    ? "font-medium text-success"
                    : isFailed
                      ? "font-medium text-red-600"
                      : isRejected
                        ? "text-gray-500"
                        : "font-medium text-amber-700 dark:text-amber-300",
              )}
            >
              {s.title}
              {isOptional && <span className="text-[10px] font-normal text-muted-foreground">opsiyonel</span>}
              {isHere && <span className="mt-0.5 rounded bg-foreground px-1.5 py-px text-[10px] text-background">buradasınız</span>}
              {isNextOpen && !isHere && (
                <span className="mt-0.5 rounded bg-primary px-1.5 py-px text-[10px] text-primary-foreground">{nextLabel ?? "Sıradaki"}</span>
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
                    (completed ? completed.has(number) && completed.has(number + 1) : number + 1 <= progress) ? "bg-success" : "bg-border",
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
                  aria-disabled={locked || undefined}
                  className={cn("flex flex-col items-center px-1 pb-1", locked && "opacity-60")}
                  title={
                    isHere || isSubParent
                      ? "Şu an bu adımın sayfasındasınız"
                      : locked
                        ? `Önce Adım ${missing} — ${WORKFLOW_STEPS[(missing as number) - 1].title} tamamlanmalı`
                        : "Bu adım için henüz sayfa yok"
                  }
                >
                  {circle}
                  {label}
                </div>
              )}
              {isSubParent && (
                <div className="mt-1 flex flex-col items-center" title="Alt sayfa: bu adımdan sonra açılan ekran">
                  <span aria-hidden className="h-3 w-0.5 bg-amber-500" />
                  <ArrowDown aria-hidden className="-mt-1 size-4 text-amber-500" />
                  <span className="flex flex-col items-center rounded-lg border-2 border-amber-500 bg-amber-50 px-2.5 py-1 text-center text-xs font-semibold text-amber-900 shadow-sm dark:bg-amber-950/40 dark:text-amber-100">
                    {hereSub}
                    <span className="text-[10px] font-normal tracking-wide text-amber-700 uppercase dark:text-amber-300">
                      alt sayfa · buradasınız
                    </span>
                  </span>
                </div>
              )}
            </li>
          );
        })}
      </ol>

      <div aria-label="Simgeler" className="mt-3 flex flex-wrap justify-end gap-x-4 gap-y-1 text-[11px] text-muted-foreground">
        <span className="flex items-center gap-1.5">
          <span className="relative flex size-3.5 items-center justify-center rounded-full bg-success">
            <Check aria-hidden className="size-2.5 stroke-[4] text-white" />
          </span>
          Tamamlandı
        </span>
        <span className="flex items-center gap-1.5">
          <span className="size-3.5 rounded-full bg-primary" />
          Sıradaki adım
        </span>
        <span className="flex items-center gap-1.5">
          <span className="size-3.5 rounded-full border-2 border-amber-400 bg-amber-100" />
          Başlanmadı
        </span>
        <span className="flex items-center gap-1.5">
          <span className="size-3.5 rounded-full bg-red-500" />
          İptal / başarısız
        </span>
        <span className="flex items-center gap-1.5">
          <span className="size-3.5 rounded-full bg-gray-300" />
          Reddedildi
        </span>
        <span>Tamamlanan adımlar yeniden açılıp tekrarlanabilir.</span>
      </div>

      <div className="mt-5 grid gap-3 border-t pt-5 sm:grid-cols-2">
        <div className="rounded-lg border bg-muted/30 p-3.5">
          <p className="flex items-center gap-1.5 text-[11px] font-semibold tracking-wider text-muted-foreground uppercase">
            <MapPin aria-hidden className="size-3.5" />
            Buradasınız
          </p>
          <p className="mt-1.5 font-semibold">{hereSub ?? `Adım ${here} — ${hereStep.title}`}</p>
          {hereSub && (
            <p className="mt-0.5 text-xs text-muted-foreground">
              Adım {here} — {hereStep.title} sonrası alt sayfa
            </p>
          )}
        </div>

        {next === null ? (
          <div className="rounded-lg border border-success/30 bg-success/5 p-3.5">
            <p className="flex items-center gap-1.5 text-[11px] font-semibold tracking-wider text-success uppercase">
              <CheckCircle2 aria-hidden className="size-3.5" />
              Durum
            </p>
            <p className="mt-1.5 font-semibold">Akışın tüm adımları tamam</p>
          </div>
        ) : (
          <div className="flex items-center justify-between gap-3 rounded-lg border border-primary/30 bg-primary/5 p-3.5">
            <div className="min-w-0">
              <p className="flex items-center gap-1.5 text-[11px] font-semibold tracking-wider text-primary uppercase">
                <ArrowRight aria-hidden className="size-3.5" />
                {next === here ? "Durum" : "Sıradaki"}
              </p>
              <p className="mt-1.5 font-semibold">
                {next === here ? (nextLabel ?? "Bu adımı tamamlayın") : `Adım ${next} — ${nextStep?.title}`}
              </p>
            </div>
          </div>
        )}
      </div>

      {(message || action || confirm) && (
        <div className="mt-3 flex flex-wrap items-center justify-between gap-3">
          {message ? <p className="min-w-0 flex-1 text-sm leading-relaxed text-muted-foreground">{message}</p> : <span />}
          <div className="flex flex-wrap items-center gap-2">
            {confirm && (
              <Button
                type="button"
                variant={confirm.done ? "secondary" : "outline"}
                aria-pressed={confirm.done}
                onClick={confirm.onToggle}
                title={confirm.done ? "Onayı geri almak için tıklayın" : "Bu adımı tamamlandı olarak işaretleyin"}
                className={cn(confirm.done && "border-success/40 bg-success/10 text-success hover:bg-success/15")}
              >
                <Check aria-hidden className="size-4" />
                {confirm.done ? `${confirm.label} ✓` : confirm.label}
              </Button>
            )}
            {action && (
              <Button asChild>
                <Link href={action.href}>{action.label}</Link>
              </Button>
            )}
          </div>
        </div>
      )}
    </section>
  );
}
