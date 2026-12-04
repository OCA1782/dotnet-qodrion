"use client";

import { useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { AiProviderNotice } from "@/components/ai-provider-notice";
import { Button } from "@/components/ui/button";
import { useGenerateModernizationRoadmap } from "@/lib/queries/use-ai";

/**
 * QODR-0087 — Web Console'daki ilk AI-tetiklemeli ekran. Roadmap
 * senkron üretilir (rapor üretiminin aksine kuyruk/polling yok);
 * yalnızca en son üretilen metni gösterir, kalıcı bir geçmiş/liste
 * ekranı bu görevin kapsamında değil.
 */
export function ModernizationRoadmapControl({ scanId }: { scanId: string }) {
  const generateRoadmap = useGenerateModernizationRoadmap();
  const [roadmapText, setRoadmapText] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [source, setSource] = useState<{ model: string; isStub: boolean } | null>(null);

  async function handleGenerate() {
    setError(null);
    setRoadmapText(null);
    const result = await generateRoadmap.mutateAsync(scanId);
    if (!result.ok) {
      setError(result.message ?? "Roadmap oluşturulamadı.");
      return;
    }
    setRoadmapText(result.data?.text ?? null);
    setSource(result.data ? { model: result.data.model, isStub: result.data.isStub } : null);
  }

  return (
    <div className="flex flex-col gap-3">
      <div>
        <Button size="sm" onClick={handleGenerate} disabled={generateRoadmap.isPending}>
          {generateRoadmap.isPending ? "Oluşturuluyor..." : "Roadmap Oluştur"}
        </Button>
      </div>

      {error && (
        <Alert variant="destructive">
          <AlertDescription>{error}</AlertDescription>
        </Alert>
      )}

      {roadmapText && (
        <div className="flex flex-col gap-2">
          <AiProviderNotice model={source?.model} isStub={source?.isStub} />
          <div className="rounded-md border bg-muted/30 p-3 text-sm whitespace-pre-wrap">{roadmapText}</div>
        </div>
      )}
    </div>
  );
}
