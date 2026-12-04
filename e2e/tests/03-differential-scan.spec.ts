import { execFileSync } from "node:child_process";
import { mkdirSync, rmSync, writeFileSync, appendFileSync } from "node:fs";
import path from "node:path";

import { expect, test } from "@playwright/test";

// QODR-0167 — Differential Scan Lite (v6.1 §6) uçtan uca: gerçek Git deposu, gerçek Worker, gerçek tarayıcı.
// Test, Worker/API'nin salt-okunur bağladığı fixtures klasörüne bir Git deposu yazar (E2E_FIXTURES_DIR; varsayılan e2e/fixtures).
const API = process.env.E2E_API_URL ?? "http://localhost:8080";
const FIXTURES_DIR = process.env.E2E_FIXTURES_DIR ?? path.resolve(__dirname, "..", "fixtures");
const REPO_NAME = "DiffApp";
const REPO_DIR = path.join(FIXTURES_DIR, REPO_NAME);
const CONTAINER_PATH = `/host-projects/${REPO_NAME}`;
const PASSWORD = "Str0ngP@ssw0rd!";
const SECRET = 'var key = "AKIAABCDEFGHIJKLMNOP";\n';

test.describe.configure({ mode: "serial" });

function git(...args: string[]) {
  execFileSync("git", ["-c", "user.email=e2e@example.com", "-c", "user.name=e2e", "-c", "commit.gpgsign=false", ...args], { cwd: REPO_DIR, stdio: "pipe" });
}

test.beforeAll(() => {
  rmSync(REPO_DIR, { recursive: true, force: true });
  mkdirSync(REPO_DIR, { recursive: true });
  writeFileSync(path.join(REPO_DIR, "App.csproj"), '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>');
  writeFileSync(path.join(REPO_DIR, "Committed.cs"), SECRET); // HEAD'de sır içeren dosya (DEĞİŞMEYECEK)
  writeFileSync(path.join(REPO_DIR, "Edited.cs"), "class Edited {}\n"); // HEAD'de temiz; sonra sır eklenecek
  git("init", "-b", "main");
  git("add", ".");
  git("commit", "-m", "init");
  appendFileSync(path.join(REPO_DIR, "Edited.cs"), SECRET); // çalışma kopyasında değişiklik: sır eklendi
  writeFileSync(path.join(REPO_DIR, "Brand.cs"), SECRET); // izlenmeyen yeni dosya
});

test.afterAll(() => {
  rmSync(REPO_DIR, { recursive: true, force: true });
});

async function apiToken(request: import("@playwright/test").APIRequestContext): Promise<string> {
  for (let attempt = 0; attempt < 10; attempt++) {
    const response = await request.post(`${API}/api/auth/login`, { data: { username: "e2eadmin", password: PASSWORD } });
    if (response.status() === 429) {
      await new Promise((resolve) => setTimeout(resolve, 15_000));
      continue;
    }
    expect(response.status()).toBe(200);
    return (await response.json()).token as string;
  }
  throw new Error("giriş sürekli 429");
}

test("arayüzden Differential tarama seçilir; yalnızca değişen/yeni dosyalar taranır", async ({ page, request }) => {
  const token = await apiToken(request);
  const headers = { Authorization: `Bearer ${token}` };

  const created = await request.post(`${API}/api/projects`, {
    headers,
    data: { name: `E2E Diff ${Date.now()}`, path: CONTAINER_PATH, domain: "Other", criticality: "Normal", ignoreRules: [".git"] },
  });
  expect(created.status()).toBe(201);
  const project = await created.json();

  await page.addInitScript((t) => window.sessionStorage.setItem("qodrion_token", t), token);
  await page.goto(`/projects/${project.id}/scan/new`);

  // Roadmap seçenekleri görünür ama pasif; Differential seçilebilir.
  await page.getByRole("combobox", { name: "Tarama türü" }).click();
  await expect(page.getByRole("option", { name: /İki commit arası fark \(Faz 2/ })).toHaveAttribute("aria-disabled", "true");
  await expect(page.getByRole("option", { name: /Uzak PR analizi \(Faz 3/ })).toHaveAttribute("aria-disabled", "true");
  await page.getByRole("option", { name: /Differential Lite/ }).click();

  await page.locator('input[placeholder*="OrnekProje"]').fill(CONTAINER_PATH);
  await page.getByRole("button", { name: "Differential Scan Başlat" }).click();
  await expect(page).toHaveURL(/\/scans\/[0-9a-f-]{36}/);
  const scanId = page.url().match(/\/scans\/([0-9a-f-]{36})/)![1];

  // Worker bitirene kadar bekle ve bulguları API'den doğrula.
  let findings: { filePath: string; ruleId: string }[] = [];
  await expect(async () => {
    const scan = await (await request.get(`${API}/api/scans/${scanId}`, { headers })).json();
    expect(["Completed", "PartialCompleted"]).toContain(scan.status);
    expect(scan.scanMode).toBe("Differential");
    const response = await request.get(`${API}/api/scans/${scanId}/findings`, { headers });
    findings = await response.json();
  }).toPass({ timeout: 90_000, intervals: [3_000] });

  const files = findings.filter((f) => f.ruleId === "QD-DOTNET-SEC-001").map((f) => path.basename(f.filePath));
  expect(files.sort()).toEqual(["Brand.cs", "Edited.cs"]);   // değişen + izlenmeyen
  expect(files).not.toContain("Committed.cs");               // HEAD ile aynı: Differential'da taranmaz
});

test("Git olmayan klasörde Differential reddedilir (Git yoksa pasif)", async ({ request }) => {
  const token = await apiToken(request);
  const headers = { Authorization: `Bearer ${token}` };
  const created = await request.post(`${API}/api/projects`, {
    headers,
    data: { name: `E2E NoGit ${Date.now()}`, path: "/host-projects/SampleApp", domain: "Other", criticality: "Normal", ignoreRules: [] },
  });
  const project = await created.json();

  const response = await request.post(`${API}/api/projects/${project.id}/scans`, {
    headers,
    data: { path: "/host-projects/SampleApp", scanMode: "Differential" },
  });

  expect(response.status()).toBe(400);
  expect((await response.json()).message).toContain(".git bulunamadı");
});
