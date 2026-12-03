import { screen, waitFor } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import LoginPage from "@/app/(auth)/login/page";
import { getToken } from "@/lib/auth";
import { installApi, renderWithClient } from "../helpers/harness";
import { router } from "../helpers/nav";

const loginOk = { token: "jwt-token", username: "admin", role: "Admin" };

describe("LoginPage", () => {
  it("shows an error when the API is unreachable", async () => {
    installApi([{ method: "GET", path: "/api/auth/status", status: 500, body: { message: "x" } }]);
    renderWithClient(<LoginPage />);
    expect(await screen.findByText(/API'ye ulaşılamadı/)).toBeInTheDocument();
  });

  it("logs in, stores the token in sessionStorage by default and redirects home", async () => {
    const api = installApi([
      { method: "GET", path: "/api/auth/status", body: { setupRequired: false } },
      { method: "POST", path: "/api/auth/login", body: loginOk },
    ]);
    const { user } = renderWithClient(<LoginPage />);

    await user.type(await screen.findByLabelText(/Kullanıcı adı/), "admin");
    await user.type(screen.getByLabelText(/Şifre/), "secret-pass");
    await user.click(screen.getByRole("button", { name: /Giriş Yap/ }));

    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/"));
    expect(getToken()).toBe("jwt-token");
    expect(sessionStorage.getItem("qodrion_token")).toBe("jwt-token");
    expect(api.callsTo("POST", "/api/auth/login")[0].body).toMatchObject({ username: "admin", password: "secret-pass", rememberMe: false });
  });

  it("stores the token in localStorage when 'remember me' is checked", async () => {
    installApi([
      { method: "GET", path: "/api/auth/status", body: { setupRequired: false } },
      { method: "POST", path: "/api/auth/login", body: loginOk },
    ]);
    const { user } = renderWithClient(<LoginPage />);

    await user.type(await screen.findByLabelText(/Kullanıcı adı/), "admin");
    await user.type(screen.getByLabelText(/Şifre/), "secret-pass");
    await user.click(screen.getByRole("checkbox"));
    await user.click(screen.getByRole("button", { name: /Giriş Yap/ }));

    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/"));
    expect(localStorage.getItem("qodrion_token")).toBe("jwt-token");
  });

  it("shows a specific message for 401 and the server message for other failures", async () => {
    installApi([
      { method: "GET", path: "/api/auth/status", body: { setupRequired: false } },
      { method: "POST", path: "/api/auth/login", status: 401, body: {} },
    ]);
    const { user } = renderWithClient(<LoginPage />);
    await user.type(await screen.findByLabelText(/Kullanıcı adı/), "admin");
    await user.type(screen.getByLabelText(/Şifre/), "wrong");
    await user.click(screen.getByRole("button", { name: /Giriş Yap/ }));
    expect(await screen.findByText("Kullanıcı adı veya şifre hatalı.")).toBeInTheDocument();
    expect(router.push).not.toHaveBeenCalled();
  });

  it("shows the server message when login fails with another status", async () => {
    installApi([
      { method: "GET", path: "/api/auth/status", body: { setupRequired: false } },
      { method: "POST", path: "/api/auth/login", status: 429, body: { message: "Çok fazla deneme." } },
    ]);
    const { user } = renderWithClient(<LoginPage />);
    await user.type(await screen.findByLabelText(/Kullanıcı adı/), "admin");
    await user.type(screen.getByLabelText(/Şifre/), "x");
    await user.click(screen.getByRole("button", { name: /Giriş Yap/ }));
    expect(await screen.findByText("Çok fazla deneme.")).toBeInTheDocument();
  });

  it("runs first-admin setup when no user exists, then logs in", async () => {
    const api = installApi([
      { method: "GET", path: "/api/auth/status", body: { setupRequired: true } },
      { method: "POST", path: "/api/setup/first-admin", body: {} },
      { method: "POST", path: "/api/auth/login", body: loginOk },
    ]);
    const { user } = renderWithClient(<LoginPage />);

    expect(await screen.findByText("İlk Admin Kurulumu")).toBeInTheDocument();
    await user.type(screen.getByLabelText(/Ad Soyad/), "Ayşe Admin");
    await user.type(screen.getByLabelText(/Kullanıcı adı/), "ayse");
    await user.type(screen.getByLabelText(/Şifre/), "Str0ngP@ss!");
    await user.click(screen.getByRole("button", { name: /Admin Oluştur ve Giriş Yap/ }));

    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/"));
    expect(api.callsTo("POST", "/api/setup/first-admin")[0].body).toMatchObject({ displayName: "Ayşe Admin", username: "ayse" });
  });

  it("falls back to the login form when setup succeeds but auto-login fails", async () => {
    installApi([
      { method: "GET", path: "/api/auth/status", body: { setupRequired: true } },
      { method: "POST", path: "/api/setup/first-admin", body: {} },
      { method: "POST", path: "/api/auth/login", status: 500, body: {} },
    ]);
    const { user } = renderWithClient(<LoginPage />);
    await user.type(await screen.findByLabelText(/Ad Soyad/), "Ayşe");
    await user.type(screen.getByLabelText(/Kullanıcı adı/), "ayse");
    await user.type(screen.getByLabelText(/Şifre/), "pw");
    await user.click(screen.getByRole("button", { name: /Admin Oluştur ve Giriş Yap/ }));
    expect(await screen.findByText("Admin oluşturuldu; lütfen giriş yapın.")).toBeInTheDocument();
  });

  it("shows the server message when setup fails", async () => {
    installApi([
      { method: "GET", path: "/api/auth/status", body: { setupRequired: true } },
      { method: "POST", path: "/api/setup/first-admin", status: 409, body: { message: "Zaten kurulu." } },
    ]);
    const { user } = renderWithClient(<LoginPage />);
    await user.type(await screen.findByLabelText(/Ad Soyad/), "Ayşe");
    await user.type(screen.getByLabelText(/Kullanıcı adı/), "ayse");
    await user.type(screen.getByLabelText(/Şifre/), "pw");
    await user.click(screen.getByRole("button", { name: /Admin Oluştur ve Giriş Yap/ }));
    expect(await screen.findByText("Zaten kurulu.")).toBeInTheDocument();
  });

  it("creates a new organisation from the sign-up form, then logs in", async () => {
    const api = installApi([
      { method: "GET", path: "/api/auth/status", body: { setupRequired: false } },
      { method: "POST", path: "/api/tenants", body: {} },
      { method: "POST", path: "/api/auth/login", body: loginOk },
    ]);
    const { user } = renderWithClient(<LoginPage />);

    await screen.findByLabelText(/Kullanıcı adı/);
    await user.click(screen.getByRole("button", { name: /Yeni bir organizasyon mu kuruyorsunuz/ }));
    expect(await screen.findByText("Yeni Organizasyon Oluştur")).toBeInTheDocument();

    await user.clear(screen.getByLabelText(/Organizasyon adı/));
    await user.type(screen.getByLabelText(/Organizasyon adı/), "Acme");
    await user.type(screen.getByLabelText(/Ad Soyad/), "Can");
    await user.type(screen.getByLabelText(/Kullanıcı adı/), "can");
    await user.type(screen.getByLabelText(/Şifre/), "pw");
    await user.click(screen.getByRole("button", { name: /Organizasyon Oluştur ve Giriş Yap/ }));

    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/"));
    expect(api.callsTo("POST", "/api/tenants")[0].body).toMatchObject({ tenantName: "Acme" });
  });

  it("shows the sign-up error and the post-signup login fallback", async () => {
    installApi([
      { method: "GET", path: "/api/auth/status", body: { setupRequired: false } },
      { method: "POST", path: "/api/tenants", status: 429, body: { message: "Saatte 3 sınırı." } },
    ]);
    const { user } = renderWithClient(<LoginPage />);
    await screen.findByLabelText(/Kullanıcı adı/);
    await user.click(screen.getByRole("button", { name: /Yeni bir organizasyon mu kuruyorsunuz/ }));
    await user.type(await screen.findByLabelText(/Ad Soyad/), "Can");
    await user.type(screen.getByLabelText(/Kullanıcı adı/), "can");
    await user.type(screen.getByLabelText(/Şifre/), "pw");
    await user.click(screen.getByRole("button", { name: /Organizasyon Oluştur ve Giriş Yap/ }));
    expect(await screen.findByText("Saatte 3 sınırı.")).toBeInTheDocument();
  });

  it("falls back to the login form when sign-up succeeds but auto-login fails", async () => {
    installApi([
      { method: "GET", path: "/api/auth/status", body: { setupRequired: false } },
      { method: "POST", path: "/api/tenants", body: {} },
      { method: "POST", path: "/api/auth/login", status: 500, body: {} },
    ]);
    const { user } = renderWithClient(<LoginPage />);
    await screen.findByLabelText(/Kullanıcı adı/);
    await user.click(screen.getByRole("button", { name: /Yeni bir organizasyon mu kuruyorsunuz/ }));
    await user.type(await screen.findByLabelText(/Ad Soyad/), "Can");
    await user.type(screen.getByLabelText(/Kullanıcı adı/), "can");
    await user.type(screen.getByLabelText(/Şifre/), "pw");
    await user.click(screen.getByRole("button", { name: /Organizasyon Oluştur ve Giriş Yap/ }));
    expect(await screen.findByText("Organizasyon oluşturuldu; lütfen giriş yapın.")).toBeInTheDocument();
  });
});
