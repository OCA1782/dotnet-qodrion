import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Suspense, type ReactElement } from "react";
import { expect, vi } from "vitest";

import { me } from "./fixtures";

export type ApiCall = { method: string; path: string; body: unknown };

export type ApiRoute = {
  /** HTTP yöntemi; verilmezse tüm yöntemler eşleşir. */
  method?: string;
  /** Tam yol (sorgu dizesi hariç) ya da RegExp (sorgu dizesi dahil tam URL yoluna uygulanır). */
  path: string | RegExp;
  status?: number;
  body?: unknown | ((call: ApiCall) => unknown);
};

export type ApiStub = {
  calls: ApiCall[];
  /** Belirtilen yöntem+yol için yapılan çağrılar. */
  callsTo: (method: string, pathPart: string | RegExp) => ApiCall[];
};

function matches(route: ApiRoute, method: string, pathname: string, pathWithQuery: string) {
  if (route.method && route.method.toUpperCase() !== method) return false;
  return typeof route.path === "string" ? route.path === pathname : route.path.test(pathWithQuery);
}

/**
 * `fetch`'i ağ düzeyinde yönlendirir: rota listesi sırayla denenir (ilk eşleşen kazanır).
 * Eşleşmeyen GET istekleri 404, eşleşmeyen yazma istekleri 200 `{}` döner.
 * `/api/me` her zaman bir varsayılan rota ile (Admin) tanımlıdır; `role` ile değiştirilebilir.
 */
export function installApi(routes: ApiRoute[] = [], options: { role?: string } = {}): ApiStub {
  const calls: ApiCall[] = [];
  const all: ApiRoute[] = [{ method: "GET", path: "/api/me", body: me(options.role ?? "Admin") }, ...routes];

  const fetchStub = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input));
    const method = (init?.method ?? "GET").toUpperCase();
    let body: unknown = init?.body ?? null;
    if (typeof body === "string") {
      try {
        body = JSON.parse(body);
      } catch {
        // YAML vb. ham gövde
      }
    }
    const call: ApiCall = { method, path: url.pathname + url.search, body };
    calls.push(call);

    const route = all.find((r) => matches(r, method, url.pathname, url.pathname + url.search));
    if (!route) {
      return method === "GET"
        ? new Response(JSON.stringify({ message: "route yok" }), { status: 404, headers: { "Content-Type": "application/json" } })
        : new Response("{}", { status: 200, headers: { "Content-Type": "application/json" } });
    }

    const payload = typeof route.body === "function" ? (route.body as (c: ApiCall) => unknown)(call) : route.body;
    if (typeof payload === "string") {
      return new Response(payload, { status: route.status ?? 200 });
    }
    return new Response(JSON.stringify(payload ?? {}), {
      status: route.status ?? 200,
      headers: { "Content-Type": "application/json" },
    });
  });

  vi.stubGlobal("fetch", fetchStub);

  return {
    calls,
    callsTo: (method, pathPart) =>
      calls.filter((c) => c.method === method.toUpperCase() && (typeof pathPart === "string" ? c.path.includes(pathPart) : pathPart.test(c.path))),
  };
}

/** `use(params)` için senkron çözülmüş Promise. */
export function asParams<T>(value: T): Promise<T> {
  return Object.assign(Promise.resolve(value), { status: "fulfilled", value }) as Promise<T>;
}

export function newQueryClient() {
  return new QueryClient({
    defaultOptions: { queries: { retry: false, gcTime: 0, refetchOnWindowFocus: false }, mutations: { retry: false } },
  });
}

export function renderWithClient(ui: ReactElement) {
  const client = newQueryClient();
  const result = render(
    <QueryClientProvider client={client}>
      <Suspense fallback={<div>yükleniyor-suspense</div>}>{ui}</Suspense>
    </QueryClientProvider>,
  );
  return { ...result, client, user: userEvent.setup({ delay: null }) };
}

/** Bir metnin/elementin ekranda görünmesini bekler (varsayılan 3 sn). */
export async function findText(text: string | RegExp, timeout = 3000) {
  return await screen.findByText(text, undefined, { timeout });
}

export async function waitForCalls(stub: ApiStub, method: string, pathPart: string | RegExp, count = 1) {
  await waitFor(() => expect(stub.callsTo(method, pathPart).length).toBeGreaterThanOrEqual(count), { timeout: 3000 });
}

/**
 * Sayfadaki tüm etkin butonlara sırayla tıklar, metin kutularını doldurur, seçim/onay kutularını
 * değiştirir ve açılan iletişim kutularının içinde de aynısını yapar. Amaç: sayfanın tüm
 * etkileşim yollarının (hata atmadan) çalıştığını doğrulamak — "duman" testi; belirli bir
 * davranışı doğrulamak için ayrıca açık assert içeren testler yazılır.
 */
export async function exerciseUi(user: ReturnType<typeof userEvent.setup>, rounds = 2) {
  vi.stubGlobal("confirm", vi.fn(() => true));
  vi.stubGlobal("alert", vi.fn());
  for (let round = 0; round < rounds; round++) {
    for (const combo of screen.queryAllByRole("combobox")) {
      if (!combo.isConnected || (combo as HTMLButtonElement).disabled) continue;
      try {
        await user.click(combo);
        const options = screen.queryAllByRole("option");
        if (options.length > 0) {
          await user.click(options[(round + 1) % options.length]);
        } else {
          await user.keyboard("{Escape}");
        }
      } catch {
        // yut
      }
    }
    for (const input of screen.queryAllByRole("textbox")) {
      if (!input.isConnected || (input as HTMLInputElement).disabled || (input as HTMLInputElement).readOnly) continue;
      try {
        await user.clear(input);
        await user.type(input, "test değeri 12");
      } catch {
        // devre dışı/gizlenmiş alan
      }
    }
    // Şifre / sayı / tarih alanları `textbox` rolünde değildir; doldurulmazsa zorunlu alan nedeniyle form gönderilemez.
    for (const field of Array.from(document.querySelectorAll<HTMLInputElement>("input"))) {
      if (!field.isConnected || field.disabled || field.readOnly) continue;
      try {
        if (field.type === "password") {
          await user.clear(field);
          await user.type(field, "Str0ngP@ssw0rd!");
        } else if (field.type === "number") {
          await user.clear(field);
          await user.type(field, "3");
        } else if (field.type === "date") {
          fireEvent.change(field, { target: { value: "2030-01-15" } });
        } else if (field.type === "datetime-local") {
          fireEvent.change(field, { target: { value: "2030-01-15T10:00" } });
        } else if (field.type === "email") {
          await user.clear(field);
          await user.type(field, "kisi@example.com");
        }
      } catch {
        // yut
      }
    }
    for (const box of screen.queryAllByRole("checkbox")) {
      if (!box.isConnected || (box as HTMLInputElement).disabled) continue;
      try {
        await user.click(box);
      } catch {
        // yut
      }
    }
    for (const button of screen.queryAllByRole("button")) {
      if (!button.isConnected || (button as HTMLButtonElement).disabled) continue;
      try {
        await user.click(button);
      } catch {
        // yut
      }
      await act(async () => {
        await Promise.resolve();
      });
    }
  }
}

/** exerciseUi'ye ek olarak sekmeleri de gezer (Radix Tabs `tab` rolü kullanır). */
export async function clickAllTabs(user: ReturnType<typeof userEvent.setup>) {
  for (const tab of screen.queryAllByRole("tab")) {
    if (!tab.isConnected) continue;
    try {
      await user.click(tab);
    } catch {
      // yut
    }
    await act(async () => {
      await Promise.resolve();
    });
  }
}
