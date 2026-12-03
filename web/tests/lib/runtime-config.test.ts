import { afterEach, describe, expect, it, vi } from "vitest";

import { GET } from "@/app/config.js/route";
import { getApiBaseUrl } from "@/lib/api";

afterEach(() => {
  delete (window as unknown as { __QODRION_CONFIG__?: unknown }).__QODRION_CONFIG__;
  vi.unstubAllEnvs();
});

describe("runtime config (QODR-0162)", () => {
  it("prefers the runtime window config over the build-time env and the default", () => {
    expect(getApiBaseUrl()).toBe("http://localhost:8080");
    vi.stubEnv("NEXT_PUBLIC_API_BASE_URL", "http://build-time:1");
    expect(getApiBaseUrl()).toBe("http://build-time:1");
    (window as unknown as { __QODRION_CONFIG__: { apiBaseUrl: string } }).__QODRION_CONFIG__ = { apiBaseUrl: "http://runtime:2" };
    expect(getApiBaseUrl()).toBe("http://runtime:2");
  });

  it("/config.js serves the server-side env at request time, uncached", async () => {
    vi.stubEnv("QODRION_API_BASE_URL", "http://api.example:18080");
    const response = GET();
    expect(response.headers.get("Content-Type")).toContain("application/javascript");
    expect(response.headers.get("Cache-Control")).toBe("no-store");
    expect(await response.text()).toBe('window.__QODRION_CONFIG__={"apiBaseUrl":"http://api.example:18080"};');
  });

  it("/config.js falls back to NEXT_PUBLIC_API_BASE_URL and then the default", async () => {
    vi.stubEnv("QODRION_API_BASE_URL", "");
    delete process.env.QODRION_API_BASE_URL;
    vi.stubEnv("NEXT_PUBLIC_API_BASE_URL", "http://fallback:3");
    expect(await GET().text()).toContain("http://fallback:3");
    delete process.env.NEXT_PUBLIC_API_BASE_URL;
    expect(await GET().text()).toContain("http://localhost:8080");
  });
});
