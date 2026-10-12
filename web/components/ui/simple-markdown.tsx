import type { ReactNode } from "react";

import { cn } from "@/lib/utils";

/**
 * QODR-0149 — AI açıklama/remediation önerisi yanıtları artık
 * yapılandırılmış Markdown (başlık + kod bloğu) istiyor; projede henüz
 * bir Markdown kütüphanesi yok ve ihtiyaç duyulan altküme dar (başlık,
 * kalın, liste, kod bloğu) olduğundan küçük, bağımlılıksız bir
 * render edici yeterli.
 */
export function SimpleMarkdown({ text }: { text: string }) {
  return <div className="flex flex-col gap-2.5 text-sm leading-relaxed">{parseBlocks(text)}</div>;
}

function parseBlocks(text: string): ReactNode[] {
  const lines = text.split("\n");
  const nodes: ReactNode[] = [];
  let i = 0;
  let key = 0;

  while (i < lines.length) {
    const line = lines[i];

    if (line.trim() === "") {
      i++;
      continue;
    }

    if (line.trim().startsWith("```")) {
      const lang = line.trim().slice(3).trim();
      const codeLines: string[] = [];
      i++;
      while (i < lines.length && !lines[i].trim().startsWith("```")) {
        codeLines.push(lines[i]);
        i++;
      }
      i++;
      nodes.push(
        <pre key={key++} className="overflow-x-auto rounded-md border bg-muted/60 p-3 font-mono text-xs">
          {lang && (
            <div className="mb-1.5 text-[10px] font-semibold tracking-wide text-muted-foreground uppercase">
              {lang}
            </div>
          )}
          <code>{codeLines.join("\n")}</code>
        </pre>,
      );
      continue;
    }

    const headerMatch = /^(#{1,4})\s+(.*)/.exec(line);
    if (headerMatch) {
      const level = headerMatch[1].length;
      nodes.push(
        <p
          key={key++}
          className={cn(
            "font-semibold",
            level <= 2 ? "mt-1 text-sm" : "text-xs tracking-wide text-muted-foreground uppercase",
          )}
        >
          {renderInline(headerMatch[2])}
        </p>,
      );
      i++;
      continue;
    }

    if (/^(-|\*|\d+\.)\s+/.test(line.trim())) {
      const ordered = /^\d+\./.test(line.trim());
      const matchesListType = (l: string) => (ordered ? /^\d+\.\s+/.test(l.trim()) : /^(-|\*)\s+/.test(l.trim()));
      const items: string[] = [];
      while (i < lines.length && matchesListType(lines[i])) {
        items.push(lines[i].trim().replace(/^(-|\*|\d+\.)\s+/, ""));
        i++;
      }
      nodes.push(
        ordered ? (
          <ol key={key++} className="flex list-decimal flex-col gap-1 pl-5">
            {items.map((item, idx) => (
              <li key={idx}>{renderInline(item)}</li>
            ))}
          </ol>
        ) : (
          <ul key={key++} className="flex list-disc flex-col gap-1 pl-5">
            {items.map((item, idx) => (
              <li key={idx}>{renderInline(item)}</li>
            ))}
          </ul>
        ),
      );
      continue;
    }

    const paraLines: string[] = [];
    while (
      i < lines.length &&
      lines[i].trim() !== "" &&
      !lines[i].trim().startsWith("```") &&
      !/^(#{1,4})\s+/.test(lines[i]) &&
      !/^(-|\*|\d+\.)\s+/.test(lines[i].trim())
    ) {
      paraLines.push(lines[i]);
      i++;
    }
    nodes.push(<p key={key++}>{renderInline(paraLines.join(" "))}</p>);
  }

  return nodes;
}

function renderInline(text: string): ReactNode[] {
  const parts = text.split(/(\*\*[^*]+\*\*|`[^`]+`)/g);
  return parts.map((part, idx) => {
    if (part.startsWith("**") && part.endsWith("**")) {
      return <strong key={idx}>{part.slice(2, -2)}</strong>;
    }
    if (part.startsWith("`") && part.endsWith("`")) {
      return (
        <code key={idx} className="rounded bg-muted px-1 py-0.5 font-mono text-xs">
          {part.slice(1, -1)}
        </code>
      );
    }
    return part;
  });
}
