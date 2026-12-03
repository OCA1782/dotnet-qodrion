import "@testing-library/jest-dom/vitest";
import { cleanup } from "@testing-library/react";
import { afterEach, vi } from "vitest";

vi.mock("next/navigation", async () => {
  const nav = await import("./helpers/nav");
  return {
    useRouter: () => nav.router,
    usePathname: () => nav.navState.pathname,
    useSearchParams: () => new URLSearchParams(nav.navState.search),
    useParams: () => ({}),
    redirect: vi.fn(),
    notFound: vi.fn(),
  };
});

vi.mock("next/link", async () => {
  const React = await import("react");
  return {
    default: (props: Record<string, unknown>) => {
      // next/link'e özgü prop'lar DOM'a sızmasın.
      const { href, children, ...rest } = props;
      for (const key of ["prefetch", "replace", "scroll"]) delete rest[key];
      return React.createElement(
        "a",
        { href: typeof href === "string" ? href : String((href as { pathname?: string })?.pathname ?? ""), ...rest },
        children as never,
      );
    },
  };
});

// Node 25+ kendi (bozuk) `localStorage` global'ini getirir ve jsdom'unkini gölgeler;
// Node 20'de sorun yoktur. Her iki durumda da tutarlı çalışması için bellek-içi bir Storage kullanılır.
class MemoryStorage implements Storage {
  private store = new Map<string, string>();
  get length() {
    return this.store.size;
  }
  clear() {
    this.store.clear();
  }
  getItem(key: string) {
    return this.store.has(key) ? this.store.get(key)! : null;
  }
  key(index: number) {
    return [...this.store.keys()][index] ?? null;
  }
  removeItem(key: string) {
    this.store.delete(key);
  }
  setItem(key: string, value: string) {
    this.store.set(key, String(value));
  }
  [name: string]: unknown;
}
for (const name of ["localStorage", "sessionStorage"] as const) {
  const storage = new MemoryStorage();
  Object.defineProperty(window, name, { value: storage, configurable: true });
  Object.defineProperty(globalThis, name, { value: storage, configurable: true });
}

afterEach(() => {
  cleanup();
  void import("./helpers/nav").then((nav) => nav.resetNav());
  localStorage.clear();
  sessionStorage.clear();
});

// jsdom'da bulunmayan tarayıcı API'leri (Radix UI bileşenleri kullanır).
class ResizeObserverStub {
  observe() {}
  unobserve() {}
  disconnect() {}
}
globalThis.ResizeObserver ??= ResizeObserverStub as unknown as typeof ResizeObserver;
window.HTMLElement.prototype.scrollIntoView ??= vi.fn();
window.HTMLElement.prototype.hasPointerCapture ??= vi.fn();
window.HTMLElement.prototype.releasePointerCapture ??= vi.fn();
window.matchMedia ??= ((query: string) => ({
  matches: false,
  media: query,
  onchange: null,
  addEventListener: vi.fn(),
  removeEventListener: vi.fn(),
  addListener: vi.fn(),
  removeListener: vi.fn(),
  dispatchEvent: vi.fn(),
})) as unknown as typeof window.matchMedia;
