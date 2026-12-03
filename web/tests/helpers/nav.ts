import { vi } from "vitest";

/** next/navigation sahte durumu; testler `setLocation` ile konum/arama parametresini ayarlar. */
export const router = {
  push: vi.fn(),
  replace: vi.fn(),
  back: vi.fn(),
  forward: vi.fn(),
  refresh: vi.fn(),
  prefetch: vi.fn(),
};

export const navState = { pathname: "/", search: "" };

export function setLocation(pathname: string, search = "") {
  navState.pathname = pathname;
  navState.search = search;
}

export function resetNav() {
  Object.values(router).forEach((fn) => fn.mockReset());
  setLocation("/");
}
