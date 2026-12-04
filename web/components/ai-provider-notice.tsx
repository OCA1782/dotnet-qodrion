import { Bot, TriangleAlert } from "lucide-react";

/**
 * QODR-0170 — AI yanıtının kaynağını AÇIKÇA belirtir. Stub sağlayıcı deterministik bir yer tutucudur (gerçek bir model değildir);
 * kullanıcı bunu gerçek yapay zekâ analizi sanmamalı. Gerçek sağlayıcıda yalnızca model adı gösterilir.
 */
export function AiProviderNotice({ model, isStub }: { model?: string | null; isStub?: boolean }) {
  if (isStub) {
    return (
      <p role="note" className="flex items-start gap-1.5 rounded-md border border-amber-500/40 bg-amber-500/10 p-2 text-xs text-amber-800 dark:text-amber-300">
        <TriangleAlert className="mt-0.5 size-3.5 shrink-0" />
        <span>
          Bu yanıt <strong>gerçek bir yapay zekâ tarafından üretilmedi</strong> — Stub sağlayıcı (<code>{model || "stub"}</code>) deterministik bir
          yer tutucudur. Gerçek analiz için Ayarlar&apos;dan bir AI sağlayıcısı yapılandırın.
        </span>
      </p>
    );
  }

  if (!model) {
    return null;
  }

  return (
    <p className="flex items-center gap-1.5 text-xs text-muted-foreground">
      <Bot className="size-3.5" />
      Model: {model}
    </p>
  );
}
