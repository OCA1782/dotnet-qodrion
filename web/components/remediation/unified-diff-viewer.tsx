import { cn } from "@/lib/utils";

/**
 * QODR-0102 — dry-run diff'i düz metin olarak gösteriliyordu; satır
 * bazlı unified diff sözdizimine göre hafif bir renklendirme eklendi
 * (harici bir diff/syntax-highlight kütüphanesi gerektirmez).
 */
export function UnifiedDiffViewer({ diffText }: { diffText: string }) {
  const lines = diffText.split("\n");

  return (
    <pre className="max-h-96 overflow-auto rounded-md border bg-muted/30 p-4 text-xs">
      {lines.map((line, index) => (
        <div key={index} className={cn("whitespace-pre-wrap", classNameForLine(line))}>
          {line.length === 0 ? " " : line}
        </div>
      ))}
    </pre>
  );
}

function classNameForLine(line: string): string {
  if (line.startsWith("+++") || line.startsWith("---")) {
    return "font-semibold text-muted-foreground";
  }
  if (line.startsWith("@@")) {
    return "text-sky-600 dark:text-sky-400";
  }
  if (line.startsWith("+")) {
    return "bg-emerald-50 text-emerald-700 dark:bg-emerald-950/40 dark:text-emerald-300";
  }
  if (line.startsWith("-")) {
    return "bg-red-50 text-red-700 dark:bg-red-950/40 dark:text-red-300";
  }
  return "";
}
