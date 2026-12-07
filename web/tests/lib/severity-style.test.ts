import { describe, expect, it } from "vitest";

import { SEVERITY_BADGE_CLASS, SEVERITY_CELL_CLASS, SEVERITY_CHIP_CLASS } from "@/lib/severity-style";

describe("önem/kritiklik renkleri", () => {
  const LEVELS = ["Critical", "High", "Medium", "Low"];

  it("her seviyenin rozet ve çip sınıfı farklıdır; Critical bordo, High kırmızıdır", () => {
    expect(new Set(LEVELS.map((l) => SEVERITY_BADGE_CLASS[l])).size).toBe(4);
    expect(new Set(LEVELS.map((l) => SEVERITY_CHIP_CLASS[l])).size).toBe(4);
    expect(SEVERITY_BADGE_CLASS.Critical).toContain("#6b0f2a");
    expect(SEVERITY_BADGE_CLASS.High).toContain("red-");
    expect(SEVERITY_BADGE_CLASS.High).not.toContain("#6b0f2a");
  });

  it("ısı haritası hücreleri seviyeler arasında farklıdır ve sayı arttıkça koyulaşır", () => {
    expect(new Set(LEVELS.map((l) => SEVERITY_CELL_CLASS[l](5))).size).toBe(4);
    expect(SEVERITY_CELL_CLASS.Critical(1)).not.toBe(SEVERITY_CELL_CLASS.Critical(5));
  });
});
