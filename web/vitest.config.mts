import path from "node:path";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";

// QODR-0159 — web birim/bileşen testleri (Vitest + React Testing Library).
// Coverage eşiği CI'da da uygulanır (bkz. .github/workflows/ci.yml).
export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: { "@": path.resolve(import.meta.dirname, ".") },
  },
  test: {
    environment: "jsdom",
    globals: true,
    setupFiles: ["./tests/setup.ts"],
    include: ["tests/**/*.test.{ts,tsx}"],
    css: false,
    // Etkileşim "duman" testleri çok sayıda tıklama yapar; kapsam enstrümantasyonuyla yavaşlar.
    testTimeout: 90000,
    hookTimeout: 30000,
    restoreMocks: true,
    coverage: {
      provider: "v8",
      reporter: ["text-summary", "text", "json-summary", "lcov"],
      include: ["app/**/*.{ts,tsx}", "components/**/*.{ts,tsx}", "lib/**/*.{ts,tsx}"],
      // Yalnızca üretilmiş/stil dosyaları hariç tutulur; elle yazılmış kod hariç tutulmaz.
      exclude: ["**/*.d.ts", "app/globals.css"],
      thresholds: { lines: 90, statements: 90, functions: 90, branches: 80 },
    },
  },
});
