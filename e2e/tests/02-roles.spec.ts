import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// QODR-0164 — ROL MATRİSİ (gerçek tarayıcı): her rol için menü görünürlüğü ve yetkisiz sayfa erişimi.
// 01-ui.spec.ts kurulumu yapıp "e2eadmin" kullanıcısını oluşturmuş olmalı (dosyalar sırayla çalışır).
const API = process.env.E2E_API_URL ?? "http://localhost:8080";
const PASSWORD = "Str0ngP@ssw0rd!";

test.describe.configure({ mode: "serial" });

// Giriş uç noktası dakikada 5 deneme ile sınırlı: 429'da bekleyip yeniden dene.
async function apiLogin(request: APIRequestContext, username: string): Promise<string> {
  for (let attempt = 0; attempt < 10; attempt++) {
    const response = await request.post(`${API}/api/auth/login`, { data: { username, password: PASSWORD } });
    if (response.status() === 429) {
      await new Promise((resolve) => setTimeout(resolve, 15_000));
      continue;
    }
    expect(response.status(), `${username} girişi`).toBe(200);
    return (await response.json()).token as string;
  }
  throw new Error(`${username}: giriş sürekli 429 döndü`);
}

async function openAs(page: Page, token: string, path = "/") {
  await page.addInitScript((t) => window.sessionStorage.setItem("qodrion_token", t), token);
  await page.goto(path);
}

const MATRIX = [
  { role: "Admin", audit: true, aiHistory: true, settings: true },
  { role: "Approver", audit: true, aiHistory: true, settings: true },
  { role: "Reviewer", audit: false, aiHistory: false, settings: true },
  { role: "Viewer", audit: false, aiHistory: false, settings: false },
] as const;

test("her rol için kullanıcı oluşturulur", async ({ request }) => {
  const adminToken = await apiLogin(request, "e2eadmin");
  for (const { role } of MATRIX.filter((m) => m.role !== "Admin")) {
    const response = await request.post(`${API}/api/users`, {
      headers: { Authorization: `Bearer ${adminToken}` },
      data: { displayName: `E2E ${role}`, username: `e2e${role.toLowerCase()}`, password: PASSWORD, role },
    });
    expect([201, 409]).toContain(response.status());
  }
});

for (const { role, audit, aiHistory, settings } of MATRIX) {
  test(`${role}: menü görünürlüğü rol matrisine uyar`, async ({ page, request }) => {
    const username = role === "Admin" ? "e2eadmin" : `e2e${role.toLowerCase()}`;
    await openAs(page, await apiLogin(request, username));

    await expect(page.getByRole("link", { name: "Projeler" }).first()).toBeVisible();
    await expect(page.getByRole("link", { name: "Audit Log" })).toHaveCount(audit ? 1 : 0);
    await expect(page.getByRole("link", { name: "AI Geçmişi" })).toHaveCount(aiHistory ? 1 : 0);
    await expect(page.getByRole("link", { name: "Settings" })).toHaveCount(settings ? 1 : 0);
    await expect(page.getByText(role, { exact: true }).first()).toBeVisible(); // üst çubukta rol etiketi
  });
}

test("yetkisiz rol audit log sayfasında veri görmez", async ({ page, request }) => {
  await openAs(page, await apiLogin(request, "e2eviewer"), "/audit-logs");
  await expect(page.getByRole("table")).toHaveCount(0);
  await expect(page.getByText("UserCreated")).toHaveCount(0);
});

test("Admin audit log sayfasında kurulum olaylarını görür", async ({ page, request }) => {
  await openAs(page, await apiLogin(request, "e2eadmin"), "/audit-logs");
  await expect(page.getByRole("table")).toBeVisible();
  await expect(page.getByText("UserCreated").first()).toBeVisible();
});
