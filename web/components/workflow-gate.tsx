"use client";

import Link from "next/link";
import type { ReactNode } from "react";
import { Lock } from "lucide-react";

import { BackLink } from "@/components/ui/back-link";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { WORKFLOW_STEPS, workflowStepHref } from "@/components/workflow-stepper";
import { useDoneSteps, useHydrated } from "@/lib/workflow-progress";

/**
 * Adım sırası kapısı: `requires` adımları (bu tarayıcıda onaylananlar) tamamlanmadan `step` sayfasının içeriği
 * açılmaz; kullanıcı eksik adıma yönlendirilir. Şeritteki kilit ile aynı kuralı doğrudan bağlantılara/adrese karşı da uygular.
 */
export function WorkflowGate({
  scanId,
  step,
  requires,
  children,
}: {
  scanId: string;
  step: number;
  requires: number[];
  children: ReactNode;
}) {
  const done = useDoneSteps(scanId);
  const hydrated = useHydrated();
  if (!hydrated) return null;

  const missing = requires.find((s) => !done.has(s));
  if (missing === undefined) return <>{children}</>;

  const missingStep = WORKFLOW_STEPS[missing - 1];
  const href = workflowStepHref(missing, undefined, scanId) ?? `/scans/${scanId}`;

  return (
    <div className="mx-auto max-w-2xl">
      <BackLink href={href} label={`Adım ${missing}'e Dön`} />
      <Card>
        <CardContent className="flex flex-col items-center gap-3 py-10 text-center">
          <span className="flex size-11 items-center justify-center rounded-full bg-amber-100 text-amber-700">
            <Lock aria-hidden className="size-5" />
          </span>
          <h1 className="text-lg font-semibold">Adım {step} henüz açılamaz</h1>
          <p className="max-w-md text-sm text-muted-foreground">
            Akış sırayla ilerler. Önce <strong>Adım {missing} — {missingStep.title}</strong> adımını tamamlayın
            (sayfadaki onay düğmesine basarak), sonra buraya dönün.
          </p>
          <Button asChild>
            <Link href={href}>Adım {missing}&apos;e git →</Link>
          </Button>
        </CardContent>
      </Card>
    </div>
  );
}
