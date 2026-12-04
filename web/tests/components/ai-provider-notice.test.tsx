import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { AiProviderNotice } from "@/components/ai-provider-notice";

describe("QODR-0170: AiProviderNotice", () => {
  it("warns explicitly that a Stub response is NOT a real AI answer", () => {
    render(<AiProviderNotice model="stub-v1" isStub />);

    const note = screen.getByRole("note");
    expect(note).toHaveTextContent("gerçek bir yapay zekâ tarafından üretilmedi");
    expect(note).toHaveTextContent("stub-v1");
  });

  it("shows only the model name for a real provider", () => {
    render(<AiProviderNotice model="claude-sonnet-5-5" isStub={false} />);

    expect(screen.queryByRole("note")).not.toBeInTheDocument();
    expect(screen.getByText("Model: claude-sonnet-5-5")).toBeInTheDocument();
  });

  it("renders nothing when the provider is unknown (older responses)", () => {
    const { container } = render(<AiProviderNotice />);

    expect(container).toBeEmptyDOMElement();
  });
});
