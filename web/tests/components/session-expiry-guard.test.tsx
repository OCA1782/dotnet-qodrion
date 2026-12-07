import { act, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { formatRemaining, getSessionPhase, SessionExpiryGuard } from "@/components/session-expiry-guard";
import { getToken, setToken } from "@/lib/auth";

const replace = vi.fn();
vi.mock("next/navigation", () => ({ useRouter: () => ({ replace, push: vi.fn() }) }));

const refreshSession = vi.fn();
vi.mock("@/lib/api", () => ({ refreshSession: (...args: unknown[]) => refreshSession(...args) }));

function jwtExpiringIn(seconds: number): string {
  const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + seconds }))
    .replace(/\+/g, "-")
    .replace(/\//g, "_")
    .replace(/=+$/, "");
  return `h.${payload}.s`;
}

describe("QODR-0181: oturum süresi uyarısı", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    window.sessionStorage.clear();
    window.localStorage.clear();
    replace.mockClear();
    refreshSession.mockReset();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("getSessionPhase: ok / warning / expired / bilinmiyor", () => {
    expect(getSessionPhase(10 * 60_000, 0).phase).toBe("ok");
    expect(getSessionPhase(90_000, 0).phase).toBe("warning");
    expect(getSessionPhase(1_000, 1_000).phase).toBe("expired");
    expect(getSessionPhase(null, 0).phase).toBe("ok");
    expect(formatRemaining(65_000)).toBe("1:05");
  });

  it("süre bitmeye 2 dakika kala pencere açılır; süre çok varsa açılmaz", () => {
    setToken(jwtExpiringIn(30 * 60));
    render(<SessionExpiryGuard />);
    expect(screen.queryByText("Oturumunuz sona eriyor")).not.toBeInTheDocument();
  });

  it("'Oturumu uzat' yeni token'ı kaydeder ve pencereyi kapatır", async () => {
    setToken(jwtExpiringIn(90));
    const fresh = jwtExpiringIn(3600);
    refreshSession.mockResolvedValue({ ok: true, status: 200, data: { token: fresh, username: "a", role: "Admin" } });

    render(<SessionExpiryGuard />);
    expect(screen.getByText("Oturumunuz sona eriyor")).toBeInTheDocument();

    await act(async () => {
      screen.getByRole("button", { name: "Oturumu uzat" }).click();
    });

    expect(refreshSession).toHaveBeenCalledWith(false);
    expect(getToken()).toBe(fresh);
    expect(screen.queryByText("Oturumunuz sona eriyor")).not.toBeInTheDocument();
    expect(replace).not.toHaveBeenCalled();
  });

  it("yanıt verilmezse süre dolunca oturum sıfırlanır ve login'e yönlendirilir", () => {
    setToken(jwtExpiringIn(90));
    render(<SessionExpiryGuard />);
    expect(screen.getByText("Oturumunuz sona eriyor")).toBeInTheDocument();

    act(() => {
      vi.advanceTimersByTime(91_000);
    });

    expect(getToken()).toBeNull();
    expect(replace).toHaveBeenCalledWith("/login");
  });

  it("uzatma 401 dönerse (token geçersiz) çıkış yapar", async () => {
    setToken(jwtExpiringIn(60));
    refreshSession.mockResolvedValue({ ok: false, status: 401, data: null });
    render(<SessionExpiryGuard />);

    await act(async () => {
      screen.getByRole("button", { name: "Oturumu uzat" }).click();
    });

    expect(getToken()).toBeNull();
    expect(replace).toHaveBeenCalledWith("/login");
  });
});
