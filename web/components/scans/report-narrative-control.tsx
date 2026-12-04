"use client";

import { useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { AiProviderNotice } from "@/components/ai-provider-notice";
import { Button } from "@/components/ui/button";
import { useGenerateReportNarrative } from "@/lib/queries/use-ai";

/**
 * QODR-0090 — `ModernizationRoadmapControl` ile aynı trigger+sonuç
 * deseni. Narrative senkron üretilir, kuyruk/polling yok.
 */
export function ReportNarrativeControl({ scanId }: { scanId: string }) {
  const generateNarrative = useGenerateReportNarrative();
  const [narrativeText, setNarrativeText] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [source, setSource] = useState<{ model: string; isStub: boolean } | null>(null);

  async function handleGenerate() {
    setError(null);
    setNarrativeText(null);
    const result = await generateNarrative.mutateAsync(scanId);
    if (!result.ok) {
      setError(result.message ?? "Narrative oluşturulamadı.");
      return;
    }
    setNarrativeText(result.data?.text ?? null);
    setSource(result.data ? { model: result.data.model, isStub: result.data.isStub } : null);
  }

  return (
    <div className="flex flex-col gap-3">
      <div>
        <Button size="sm" onClick={handleGenerate} disabled={generateNarrative.isPending}>
          {generateNarrative.isPending ? "Oluşturuluyor..." : "Narrative Oluştur"}
        </Button>
      </div>

      {error && (
        <Alert variant="destructive">
          <AlertDescription>{error}</AlertDescription>
        </Alert>
      )}

      {narrativeText && (
        <div className="flex flex-col gap-2">
          <AiProviderNotice model={source?.model} isStub={source?.isStub} />
          <div className="rounded-md border bg-muted/30 p-3 text-sm whitespace-pre-wrap">{narrativeText}</div>
        </div>
      )}
    </div>
  );
}
