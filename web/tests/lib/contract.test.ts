import { describe, expectTypeOf, it } from "vitest";

import type { FindingEvidenceResponse, LoginResponse, MeResponse, ProjectResponse, ScanRunResponse } from "@/lib/api";
import type { components } from "@/lib/generated/openapi";

/**
 * QODR-0163 — SÖZLEŞME KİLİDİ. `lib/generated/openapi.d.ts`, API'nin OpenAPI belgesinden üretilir
 * (`npm run gen:api`; belge de backend testiyle anlık görüntüye kilitli: web/lib/generated/openapi.json).
 * Elle yazılmış istemci tipleri sunucunun gerçek şeklinden saparsa `npm run typecheck` (CI) KIRILIR.
 * Opsiyonel/zorunlu farkı (`x?: T` vs `x: T | null`) OpenAPI varsayılan değer gösteriminden geldiği için yok sayılır.
 */
type Norm<T> = { [K in keyof T]-?: Exclude<T[K], undefined> };
type Schemas = components["schemas"];

describe("API contract (compile-time)", () => {
  it("LoginResponse matches the server schema", () => {
    expectTypeOf<Norm<Schemas["LoginResponse"]>>().toEqualTypeOf<Norm<LoginResponse>>();
  });
  it("MeResponse matches the server schema", () => {
    expectTypeOf<Norm<Schemas["MeResponse"]>>().toEqualTypeOf<Norm<MeResponse>>();
  });
  it("ProjectResponse matches the server schema", () => {
    expectTypeOf<Norm<Schemas["ProjectResponse"]>>().toEqualTypeOf<Norm<ProjectResponse>>();
  });
  it("ScanRunResponse matches the server schema", () => {
    expectTypeOf<Norm<Schemas["ScanRunResponse"]>>().toEqualTypeOf<Norm<ScanRunResponse>>();
  });
  it("FindingEvidenceResponse matches the server schema (QODR-0171)", () => {
    expectTypeOf<Norm<Schemas["FindingEvidenceResponse"]>>().toEqualTypeOf<Norm<FindingEvidenceResponse>>();
  });
});
