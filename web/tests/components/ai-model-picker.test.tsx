import { screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { AiProviderSection } from "@/components/settings/ai-provider-section";
import { setToken } from "@/lib/auth";
import { fullApiRoutes } from "../helpers/fullApi";
import { installApi, renderWithClient, waitForCalls, type ApiRoute } from "../helpers/harness";

const MODELS = {
  ok: true,
  message: "3 model listelendi.",
  models: [
    { id: "gpt-5-nano", displayName: null, tier: "Economy", tierLabel: "En uygun fiyatlı", comment: "Ailenin en ucuz ve en hızlı modeli.", recommended: false },
    { id: "gpt-5", displayName: null, tier: "Balanced", tierLabel: "Dengeli (genel amaçlı)", comment: "Kalite ve maliyet dengesi iyi.", recommended: true },
    { id: "gpt-5-pro", displayName: null, tier: "Premium", tierLabel: "En pahalı / en yüksek performans", comment: "Ailenin en güçlü sürümü.", recommended: false },
  ],
};

function setup(extra: ApiRoute[] = []) {
  setToken("jwt");
  return installApi(fullApiRoutes(extra), { role: "Admin" });
}

async function chooseOpenAi(user: ReturnType<typeof renderWithClient>["user"]) {
  await screen.findAllByText(/Anthropic/);
  await user.click(screen.getAllByRole("combobox")[0]);
  await user.click(await screen.findByRole("option", { name: "OpenAI" }));
}

describe("AI model seçici", () => {
  it("lists the account's models with price/performance labels and comments, and selecting one fills the Model field", async () => {
    const api = setup([{ method: "POST", path: "/api/settings/ai-provider/models", body: MODELS }]);
    const { user } = renderWithClient(<AiProviderSection isAdmin />);
    await chooseOpenAi(user);
    await user.type(document.querySelector<HTMLInputElement>('input[type="password"]')!, "sk-test");

    await user.click(screen.getByRole("button", { name: "Modelleri Listele" }));

    await waitForCalls(api, "POST", "/api/settings/ai-provider/models");
    expect(api.callsTo("POST", "/ai-provider/models")[0].body).toMatchObject({ provider: "OpenAI", apiKey: "sk-test" });

    const list = await screen.findByRole("listbox", { name: "Model seçenekleri" });
    expect(within(list).getByText("En uygun fiyatlı")).toBeInTheDocument();
    expect(within(list).getByText("En pahalı / en yüksek performans")).toBeInTheDocument();
    expect(within(list).getByText("Ailenin en ucuz ve en hızlı modeli.")).toBeInTheDocument();
    expect(within(list).getByText("Önerilen")).toBeInTheDocument();
    expect(screen.getByText(/genel bir değerlendirmedir/)).toBeInTheDocument();

    await user.click(within(list).getByText("gpt-5-nano"));
    expect(screen.getByPlaceholderText(/ör\. claude-sonnet-5/)).toHaveValue("gpt-5-nano");
    expect(within(list).getByText("Seçili")).toBeInTheDocument();

    // Manuel giriş de sürer: Model alanına yazılan değer seçimi değiştirir.
    await user.clear(screen.getByPlaceholderText(/ör\. claude-sonnet-5/));
    await user.type(screen.getByPlaceholderText(/ör\. claude-sonnet-5/), "my-custom-model");
    expect(within(list).queryByText("Seçili")).not.toBeInTheDocument();
  });

  it("shows the server's reason when the list cannot be fetched", async () => {
    setup([{ method: "POST", path: "/api/settings/ai-provider/models", body: { ok: false, message: "Model listesi alınamadı: HTTP 401: Incorrect API key", models: [] } }]);
    const { user } = renderWithClient(<AiProviderSection isAdmin />);
    await screen.findAllByText(/Anthropic/);

    await user.click(screen.getByRole("button", { name: "Modelleri Listele" }));

    expect(await screen.findByText(/HTTP 401: Incorrect API key/)).toBeInTheDocument();
    expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
  });

  it("clears the list when another provider is selected", async () => {
    setup([{ method: "POST", path: "/api/settings/ai-provider/models", body: MODELS }]);
    const { user } = renderWithClient(<AiProviderSection isAdmin />);
    await screen.findAllByText(/Anthropic/);

    await user.click(screen.getByRole("button", { name: "Modelleri Listele" }));
    expect(await screen.findByRole("listbox")).toBeInTheDocument();

    await chooseOpenAi(user);
    expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
  });

  it("does not offer model listing to non-admins", async () => {
    setup();
    renderWithClient(<AiProviderSection isAdmin={false} />);
    await screen.findAllByText(/Anthropic/);
    expect(screen.queryByRole("button", { name: "Modelleri Listele" })).not.toBeInTheDocument();
  });
});
