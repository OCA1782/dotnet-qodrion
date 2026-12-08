import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { AiProviderSection } from "@/components/settings/ai-provider-section";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { installApi, renderWithClient, waitForCalls, type ApiRoute } from "../helpers/harness";

function setup(extra: ApiRoute[] = []) {
  setToken("jwt");
  return installApi(fullApiRoutes(extra), { role: "Admin" });
}

describe("AI sağlayıcı bağlantı testi", () => {
  it("tests with the typed (unsaved) values and reports success without saving", async () => {
    const api = setup([
      {
        method: "POST",
        path: "/api/settings/ai-provider/test",
        body: { ok: true, message: "Bağlantı başarılı; sağlayıcı yanıt verdi.", provider: "OpenAI", model: "gpt-x", latencyMs: 412 },
      },
    ]);
    const { user } = renderWithClient(<AiProviderSection isAdmin />);
    await screen.findAllByText(/Anthropic/);

    await user.click(screen.getAllByRole("combobox")[0]);
    await user.click(await screen.findByRole("option", { name: "OpenAI" }));
    await user.type(screen.getByPlaceholderText(/ör\. claude-sonnet-5/), "gpt-x");
    await user.type(document.querySelector<HTMLInputElement>('input[type="password"]')!, "sk-test");
    await user.click(screen.getByRole("button", { name: "Bağlantıyı Test Et" }));

    await waitForCalls(api, "POST", "/api/settings/ai-provider/test");
    expect(api.callsTo("POST", "/ai-provider/test")[0].body).toMatchObject({ provider: "OpenAI", apiKey: "sk-test", model: "gpt-x" });
    expect(await screen.findByText(/Bağlantı başarılı/)).toBeInTheDocument();
    expect(screen.getByText(/412 ms/)).toBeInTheDocument();
    expect(api.callsTo("PUT", "/api/settings/ai-provider")).toHaveLength(0); // test kaydetmez
  });

  it("uses the saved configuration when the key field is empty (no apiKey sent)", async () => {
    const api = setup([
      { method: "POST", path: "/api/settings/ai-provider/test", body: { ok: false, message: "Bağlantı kurulamadı: 401", provider: "Anthropic", model: "m", latencyMs: 90 } },
    ]);
    const { user } = renderWithClient(<AiProviderSection isAdmin />);
    await screen.findAllByText(/Anthropic/);

    await user.click(screen.getByRole("button", { name: "Bağlantıyı Test Et" }));

    await waitForCalls(api, "POST", "/api/settings/ai-provider/test");
    expect(api.callsTo("POST", "/ai-provider/test")[0].body).not.toHaveProperty("apiKey");
    expect(await screen.findByText("Bağlantı kurulamadı: 401")).toBeInTheDocument();
  });

  it("disables browser autofill on the model and key fields", async () => {
    setup();
    renderWithClient(<AiProviderSection isAdmin />);
    await screen.findAllByText(/Anthropic/);

    expect(screen.getByPlaceholderText(/ör\. claude-sonnet-5/)).toHaveAttribute("autocomplete", "off");
    expect(document.querySelector<HTMLInputElement>('input[type="password"]')).toHaveAttribute("autocomplete", "new-password");
  });
});
