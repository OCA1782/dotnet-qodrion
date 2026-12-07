import { expect, test, type Page } from "@playwright/test";

const API = process.env.E2E_API_URL ?? "http://localhost:8080";
const PROJECT_PATH = process.env.E2E_PROJECT_PATH ?? "/host-projects/SampleApp";
const ADMIN = { username: "e2eadmin", password: "Str0ngP@ssw0rd!" };

// Testler sırayla çalışır ve aynı kurulum üzerinde ilerler (ilk test kurulumu yapar).
test.describe.configure({ mode: "serial" });

// Giriş uç noktası IP başına dakikada 5 deneme ile sınırlı (brute-force koruması). Bu yüzden başarılı
// girişte (beklenen) arayüz "/" adresine geçer; geçmezse (429) bekleyip tekrar denenir.
async function loginViaUi(page: Page, username: string, password: string, { expectSuccess = true } = {}) {
  for (let attempt = 0; attempt < 8; attempt++) {
    await page.goto("/login");
    await page.getByLabel("Kullanıcı adı").fill(username);
    await page.getByLabel("Şifre").fill(password);
    await page.getByRole("button", { name: "Giriş Yap", exact: true }).click();
    if (!expectSuccess) return;
    try {
      await page.waitForURL(/\/$/, { timeout: 5_000 });
      return;
    } catch {
      await page.waitForTimeout(15_000);
    }
  }
}

test("ilk kurulum: ilk admin oluşturulur ve dashboard açılır", async ({ page }) => {
  await page.goto("/login");
  await expect(page.getByText("İlk Admin Kurulumu")).toBeVisible();

  await page.getByLabel("Kurulum adı").fill("E2E Kurulum");
  await page.getByLabel("Ad Soyad").fill("E2E Admin");
  await page.getByLabel("Kullanıcı adı").fill(ADMIN.username);
  await page.getByLabel("Şifre").fill(ADMIN.password);
  await page.getByRole("button", { name: "Admin Oluştur ve Giriş Yap" }).click();

  await expect(page).toHaveURL(/\/$/);
  await expect(page.getByText("Projeler").first()).toBeVisible();
});

test("kurulumdan sonra giriş ekranı gelir; yanlış şifre hata gösterir, doğru şifre girer", async ({ page }) => {
  await page.goto("/login");
  await expect(page.getByText("İlk Admin Kurulumu")).toHaveCount(0);

  await loginViaUi(page, ADMIN.username, "yanlis-sifre", { expectSuccess: false });
  await expect(page.getByRole("alert")).toBeVisible();
  await expect(page).toHaveURL(/\/login/);

  await loginViaUi(page, ADMIN.username, ADMIN.password);
  await expect(page).toHaveURL(/\/$/);
});

test("giriş yapılmadan korumalı sayfa login'e yönlendirir", async ({ page }) => {
  await page.goto("/projects/new");
  await expect(page).toHaveURL(/\/login/);
});

const PROJECT_NAME = `E2E SampleApp ${Date.now()}`;

test("arayüzden proje oluşturulur, listede görünür; tarama bulguları proje sayfasında listelenir", async ({ page, request }) => {
  await loginViaUi(page, ADMIN.username, ADMIN.password);
  await expect(page).toHaveURL(/\/$/);

  await page.goto("/projects/new");
  await page.getByLabel("Proje adı").fill(PROJECT_NAME);
  await page.locator('input[placeholder*="OrnekProje"]').fill(PROJECT_PATH);
  await page.getByRole("checkbox").click();
  await page.getByRole("button", { name: "Projeyi Oluştur" }).click();

  // Proje oluşturulunca yeni projenin sayfasına gidilir ve "sıradaki adım" yönlendirmesi görünür.
  await expect(page).toHaveURL(/\/projects\/[0-9a-f-]{36}$/);
  await expect(page.getByRole("heading", { name: PROJECT_NAME })).toBeVisible();
  await expect(page.getByText("Sıradaki adım: taramayı başlatın")).toBeVisible();
  await page.goto("/");
  await expect(page.getByText(PROJECT_NAME)).toBeVisible();

  // Tarama, API üzerinden başlatılır (tarayıcı yalnızca sonucu gösterir).
  // Giriş uç noktası IP başına dakikada 5 deneme ile sınırlı (brute-force koruması): 429'da bekleyip tekrar dene.
  let token = "";
  for (let attempt = 0; attempt < 8 && !token; attempt++) {
    const login = await request.post(`${API}/api/auth/login`, { data: ADMIN });
    if (login.status() === 429) {
      await page.waitForTimeout(15_000);
      continue;
    }
    expect(login.status()).toBe(200);
    token = (await login.json()).token;
  }
  expect(token).not.toBe("");
  const headers = { Authorization: `Bearer ${token}` };
  const projects = await (await request.get(`${API}/api/projects`, { headers })).json();
  const project = projects.find((p: { name: string }) => p.name === PROJECT_NAME);
  expect(project).toBeTruthy();
  const scan = await request.post(`${API}/api/projects/${project.id}/scans`, { headers, data: { path: PROJECT_PATH } });
  expect(scan.status()).toBe(201);

  await page.getByText(PROJECT_NAME).click();
  await expect(page).toHaveURL(new RegExp(`/projects/${project.id}`));
  // Worker taramayı bitirip sonucu yazana kadar sayfayı yenileyerek bekle: gate sonucu rozetle görünür.
  await expect(async () => {
    await page.reload();
    await expect(page.getByText(/Block|Warn|Pass/).first()).toBeVisible({ timeout: 3_000 });
  }).toPass({ timeout: 90_000, intervals: [3_000] });
  await expect(page.getByText(/Block/).first()).toBeVisible(); // SampleApp'te hardcoded secret var → Block

  // Taramanın satırına tıkla → tarama sayfası; oradan bulgu listesine geç.
  await page.getByRole("row", { name: /Block/ }).getByRole("link").first().click();
  await expect(page).toHaveURL(/\/scans\/[0-9a-f-]{36}/);
  const scanId = page.url().match(/\/scans\/([0-9a-f-]{36})/)![1];
  await page.goto(`/scans/${scanId}/findings`);
  await expect(page.getByText(/Hardcoded|secret/i).first()).toBeVisible();
});

test("çıkış yapılır ve oturum kapanır", async ({ page }) => {
  await loginViaUi(page, ADMIN.username, ADMIN.password);
  await expect(page).toHaveURL(/\/$/);
  await page.getByRole("button", { name: /Çıkış/i }).first().click();
  await expect(page).toHaveURL(/\/login/);
  await page.goto("/");
  await expect(page).toHaveURL(/\/login/);
});
