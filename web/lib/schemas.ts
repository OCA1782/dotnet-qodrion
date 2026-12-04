import { z } from "zod";

/**
 * QODR-0163 — çekirdek API yanıtları için ÇALIŞMA ZAMANI doğrulaması. Sunucu beklenmeyen bir şekil
 * döndürürse (örn. dizi yerine hata gövdesi) bileşenler `TypeError` ile çökmek yerine anlaşılır bir hata alır.
 * Şekiller `lib/generated/openapi.d.ts` ile derleme zamanında da kilitlidir (tests/lib/contract.test.ts).
 */
export const loginResponseSchema = z.object({ token: z.string(), username: z.string(), role: z.string() });

export const meResponseSchema = z.object({
  id: z.string(),
  tenantId: z.string(),
  displayName: z.string(),
  username: z.string(),
  role: z.string(),
  status: z.string(),
});

export const projectResponseSchema = z.object({
  id: z.string(),
  name: z.string(),
  domain: z.string(),
  criticality: z.string(),
  techStackJson: z.string().nullable(),
  createdAtUtc: z.string(),
  gitProvider: z.string().nullable(),
  isGitSourced: z.boolean(),
  status: z.string(),
  ignoreRules: z.array(z.string()).nullable(),
});

export const scanRunResponseSchema = z.object({
  id: z.string(),
  projectId: z.string(),
  status: z.string(),
  profile: z.string(),
  scanMode: z.string(),
  buildTestEnabled: z.boolean(),
  startedAtUtc: z.string().nullable(),
  finishedAtUtc: z.string().nullable(),
  scoreSummaryJson: z.string().nullable(),
  createdAtUtc: z.string(),
  commitSha: z.string().nullable(),
  branch: z.string().nullable(),
});
