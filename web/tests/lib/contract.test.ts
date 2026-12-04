import { describe, expectTypeOf, it } from "vitest";

import type { BuildTestResultResponse, FindingEvidenceResponse, LoginResponse, MeResponse, ProjectResponse, ScanRunResponse } from "@/lib/api";
import type { components } from "@/lib/generated/openapi";

/**
 * QODR-0163 — SÖZLEŞME KİLİDİ. `lib/generated/openapi.d.ts`, API'nin OpenAPI belgesinden üretilir
 * (`npm run gen:api`; belge de backend testiyle anlık görüntüye kilitli: web/lib/generated/openapi.json).
 * Elle yazılmış istemci tipleri sunucunun gerçek şeklinden saparsa `npm run typecheck` (CI) KIRILIR.
 * Opsiyonel/zorunlu farkı (`x?: T` vs `x: T | null`) OpenAPI varsayılan değer gösteriminden geldiği için yok sayılır.
 */
type Norm<T> = { [K in keyof T]-?: Exclude<T[K], undefined> };
type Schemas = components["schemas"];
/** OpenAPI tamsayıları `number | string` üretir (JSON Schema "integer" gösterimi); istemcide `number`. */
type FixInt<V> = [number] extends [V] ? (null extends V ? number | null : number) : V;
type NormInt<T> = { [K in keyof T]-?: FixInt<Exclude<T[K], undefined>> };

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
    // `buildTest` iç içe ve tamsayı alanlı: aşağıda ayrıca (NormInt ile) kilitlenir.
    expectTypeOf<Omit<Norm<Schemas["ScanRunResponse"]>, "buildTest">>().toEqualTypeOf<Omit<Norm<ScanRunResponse>, "buildTest">>();
    expectTypeOf<Norm<Schemas["ScanRunResponse"]>["buildTest"]>().toEqualTypeOf<Schemas["BuildTestResultResponse"] | null>();
    expectTypeOf<ScanRunResponse["buildTest"]>().toEqualTypeOf<BuildTestResultResponse | null>();
  });
  it("BuildTestResultResponse matches the server schema (QODR-0173)", () => {
    expectTypeOf<NormInt<Schemas["BuildTestResultResponse"]>>().toEqualTypeOf<NormInt<BuildTestResultResponse>>();
  });
  it("FindingEvidenceResponse matches the server schema (QODR-0171)", () => {
    expectTypeOf<Norm<Schemas["FindingEvidenceResponse"]>>().toEqualTypeOf<Norm<FindingEvidenceResponse>>();
  });
});
