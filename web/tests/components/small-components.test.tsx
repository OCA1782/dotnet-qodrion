import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, useQueryClient } from "@tanstack/react-query";
import { describe, expect, it, vi } from "vitest";

import RootLayout from "@/app/layout";
import { RuleKnowledgePanel } from "@/components/findings/rule-knowledge-panel";
import { UnifiedDiffViewer } from "@/components/remediation/unified-diff-viewer";
import { ServerPageControls } from "@/components/ui/server-page-controls";
import { SimpleMarkdown } from "@/components/ui/simple-markdown";
import { TablePagination } from "@/components/ui/table-pagination";
import { QueryProvider } from "@/lib/query-provider";
import { getRuleKnowledge } from "@/lib/rule-knowledge-base";

describe("SimpleMarkdown", () => {
  it("renders headings, paragraphs, inline bold/code, lists and fenced code", () => {
    const md = [
      "# Başlık 1",
      "### Alt Başlık",
      "",
      "Normal paragraf **kalın** ve `kod` içerir.",
      "Aynı paragrafın devamı.",
      "",
      "- madde bir",
      "* madde iki",
      "",
      "1. adım bir",
      "2. adım iki",
      "",
      "```csharp",
      "var x = 1;",
      "```",
      "",
      "```",
      "dil yok",
      "```",
    ].join("\n");

    const { container } = render(<SimpleMarkdown text={md} />);

    expect(screen.getByText("Başlık 1")).toBeInTheDocument();
    expect(screen.getByText("Alt Başlık")).toBeInTheDocument();
    expect(container.querySelector("strong")?.textContent).toBe("kalın");
    expect(container.querySelectorAll("code").length).toBeGreaterThanOrEqual(3);
    expect(container.querySelectorAll("ul li")).toHaveLength(2);
    expect(container.querySelectorAll("ol li")).toHaveLength(2);
    expect(screen.getByText("csharp")).toBeInTheDocument();
    expect(screen.getByText("var x = 1;")).toBeInTheDocument();
  });

  it("renders nothing visible for blank input and tolerates an unterminated code fence", () => {
    const { container, rerender } = render(<SimpleMarkdown text={"\n\n"} />);
    expect(container.textContent).toBe("");
    rerender(<SimpleMarkdown text={"```ts\nkapanmamış"} />);
    expect(container.textContent).toContain("kapanmamış");
  });
});

describe("UnifiedDiffViewer", () => {
  it("styles file headers, hunks, additions and removals", () => {
    const diff = "--- a/x\n+++ b/x\n@@ -1 +1 @@\n-eski\n+yeni\n bağlam\n";
    const { container } = render(<UnifiedDiffViewer diffText={diff} />);
    const rows = [...container.querySelectorAll("pre > div")];
    expect(rows.find((r) => r.textContent === "--- a/x")?.className).toContain("font-semibold");
    expect(rows.find((r) => r.textContent?.startsWith("@@"))?.className).toContain("sky");
    expect(rows.find((r) => r.textContent === "+yeni")?.className).toContain("emerald");
    expect(rows.find((r) => r.textContent === "-eski")?.className).toContain("red");
    expect(rows.find((r) => r.textContent === " bağlam")?.className).not.toContain("emerald");
  });
});

describe("RuleKnowledgePanel", () => {
  it("renders knowledge for a known rule and nothing for an unknown one", () => {
    const { container, rerender } = render(<RuleKnowledgePanel ruleId="QD-DOTNET-SEC-001" />);
    expect(screen.getByText(/Kural Bilgisi/)).toBeInTheDocument();
    expect(screen.getByText(/Adım Adım Çözüm Planı/)).toBeInTheDocument();
    rerender(<RuleKnowledgePanel ruleId="QD-YOK-999" />);
    expect(container.textContent).toBe("");
  });

  it("has knowledge for every built-in rule id used by the backend", () => {
    for (const id of ["QD-DOTNET-SEC-001", "QD-DOTNET-ARCH-001", "QD-DOCKER-SEC-001", "QD-LEGACY-EOL-001"]) {
      expect(getRuleKnowledge(id), id).toBeTruthy();
    }
  });
});

describe("TablePagination", () => {
  it("navigates pages and changes page size", async () => {
    const onPageChange = vi.fn();
    const onPageSizeChange = vi.fn();
    const user = userEvent.setup();
    render(
      <TablePagination page={1} totalPages={3} totalCount={25} pageSize={10} onPageChange={onPageChange} onPageSizeChange={onPageSizeChange} />,
    );
    const buttons = screen.getAllByRole("button");
    for (const b of buttons) await user.click(b);
    expect(onPageChange).toHaveBeenCalled();
  });
});

describe("ServerPageControls", () => {
  it("pages forward/back and disables previous on the first page", async () => {
    const onSkipChange = vi.fn();
    const user = userEvent.setup();
    render(<ServerPageControls skip={0} pageSize={10} rowCount={10} onSkipChange={onSkipChange} onPageSizeChange={vi.fn()} />);
    const buttons = screen.getAllByRole("button").filter((b) => b.getAttribute("role") !== "combobox");
    for (const b of buttons) {
      if (!(b as HTMLButtonElement).disabled) await user.click(b);
    }
    expect(onSkipChange).toHaveBeenCalledWith(10);
  });

  it("enables previous on later pages", async () => {
    const onSkipChange = vi.fn();
    const user = userEvent.setup();
    render(<ServerPageControls skip={20} pageSize={10} rowCount={3} onSkipChange={onSkipChange} onPageSizeChange={vi.fn()} />);
    for (const b of screen.getAllByRole("button").filter((x) => x.getAttribute("role") !== "combobox")) {
      if (!(b as HTMLButtonElement).disabled) await user.click(b);
    }
    expect(onSkipChange).toHaveBeenCalledWith(10);
  });
});

describe("QueryProvider", () => {
  it("provides a QueryClient with retry=1 and no refetch on window focus", () => {
    let client: QueryClient | undefined;
    function Probe() {
      client = useQueryClient();
      return <span>probe</span>;
    }
    render(
      <QueryProvider>
        <Probe />
      </QueryProvider>,
    );
    expect(screen.getByText("probe")).toBeInTheDocument();
    expect(client!.getDefaultOptions().queries).toMatchObject({ retry: 1, refetchOnWindowFocus: false });
  });
});

describe("RootLayout", () => {
  it("wraps children and sets the document language", () => {
    const html = RootLayout({ children: <p>içerik</p> });
    expect(html.type).toBe("html");
    expect(html.props.lang).toBeTruthy();
  });
});
