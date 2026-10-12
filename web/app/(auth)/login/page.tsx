"use client";

import { useEffect, useState } from "react";
import type { FormEvent } from "react";
import { useRouter } from "next/navigation";
import { ShieldCheck } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Checkbox } from "@/components/ui/checkbox";
import { GuideBanner } from "@/components/ui/guide-banner";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { createTenant, firstAdminSetup, getAuthStatus, login } from "@/lib/api";
import { setToken } from "@/lib/auth";

type Mode = "login" | "setup" | "signup";

export default function LoginPage() {
  const router = useRouter();
  const [checkingStatus, setCheckingStatus] = useState(true);
  const [mode, setMode] = useState<Mode>("login");
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [rememberMe, setRememberMe] = useState(false);
  const [tenantName, setTenantName] = useState("Qodrion Local");
  const [displayName, setDisplayName] = useState("");

  useEffect(() => {
    let cancelled = false;
    getAuthStatus().then((result) => {
      if (cancelled) return;
      if (result.ok && result.data) {
        setMode(result.data.setupRequired ? "setup" : "login");
      } else {
        setError("Qodrion API'ye ulaşılamadı. Servisin çalıştığından emin olun.");
      }
      setCheckingStatus(false);
    });
    return () => {
      cancelled = true;
    };
  }, []);

  async function handleLoginSubmit(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setSubmitting(true);

    const result = await login(username, password, rememberMe);
    setSubmitting(false);

    if (result.ok && result.data) {
      setToken(result.data.token, rememberMe);
      router.push("/");
      return;
    }

    setError(result.status === 401 ? "Kullanıcı adı veya şifre hatalı." : (result.message ?? "Giriş başarısız oldu."));
  }

  async function handleSetupSubmit(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setSubmitting(true);

    const setupResult = await firstAdminSetup({ tenantName, displayName, username, password });
    if (!setupResult.ok) {
      setSubmitting(false);
      setError(setupResult.message ?? "Kurulum başarısız oldu.");
      return;
    }

    const loginResult = await login(username, password);
    setSubmitting(false);

    if (loginResult.ok && loginResult.data) {
      setToken(loginResult.data.token);
      router.push("/");
      return;
    }

    setMode("login");
    setError("Admin oluşturuldu; lütfen giriş yapın.");
  }

  async function handleSignupSubmit(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setSubmitting(true);

    const signupResult = await createTenant({ tenantName, displayName, username, password });
    if (!signupResult.ok) {
      setSubmitting(false);
      setError(signupResult.message ?? "Organizasyon oluşturulamadı.");
      return;
    }

    const loginResult = await login(username, password);
    setSubmitting(false);

    if (loginResult.ok && loginResult.data) {
      setToken(loginResult.data.token);
      router.push("/");
      return;
    }

    setMode("login");
    setError("Organizasyon oluşturuldu; lütfen giriş yapın.");
  }

  if (checkingStatus) {
    return (
      <main className="flex min-h-screen items-center justify-center bg-gradient-to-br from-background via-background to-primary/5 px-6">
        <Skeleton className="h-8 w-32" />
      </main>
    );
  }

  return (
    <main className="flex min-h-screen items-center justify-center bg-gradient-to-br from-background via-background to-primary/5 px-6">
      <div className="w-full max-w-sm animate-in fade-in zoom-in-95 duration-300">
        <div className="mb-6 flex flex-col items-center gap-3">
          <div className="flex size-12 items-center justify-center rounded-2xl bg-primary text-primary-foreground shadow-elevated">
            <ShieldCheck className="size-6" />
          </div>
          <h1 className="text-2xl font-semibold tracking-tight">Qodrion</h1>
          <p className="text-sm text-muted-foreground">Software governance for AI-era engineering</p>
        </div>

        <Card>
        <CardHeader>
          <CardTitle>
            {mode === "setup" ? "İlk Admin Kurulumu" : mode === "signup" ? "Yeni Organizasyon Oluştur" : "Giriş Yap"}
          </CardTitle>
        </CardHeader>
        <CardContent>
          {mode === "setup" && (
            <>
              <GuideBanner>
                <p>
                  Bu makinede henüz hiç kullanıcı yok. Burada girdiğiniz bilgiler, bu Qodrion
                  kurulumunun <strong>ilk organizasyonunu</strong> ve <strong>ilk admin kullanıcısını</strong>{" "}
                  oluşturur — sonradan Settings → Users üzerinden başka kullanıcı ekleyebilirsiniz.
                </p>
              </GuideBanner>
              <form onSubmit={handleSetupSubmit} className="flex flex-col gap-3">
              <label className="flex flex-col gap-1 text-sm">
                Kurulum adı
                <Input value={tenantName} onChange={(e) => setTenantName(e.target.value)} required />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Ad Soyad
                <Input value={displayName} onChange={(e) => setDisplayName(e.target.value)} required />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Kullanıcı adı
                <Input value={username} onChange={(e) => setUsername(e.target.value)} required />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Şifre
                <Input type="password" value={password} onChange={(e) => setPassword(e.target.value)} required />
              </label>
              {error && (
                <Alert variant="destructive">
                  <AlertDescription>{error}</AlertDescription>
                </Alert>
              )}
              <Button type="submit" disabled={submitting}>
                {submitting ? "Oluşturuluyor..." : "Admin Oluştur ve Giriş Yap"}
              </Button>
              </form>
            </>
          )}

          {mode === "signup" && (
            <>
              <GuideBanner>
                <p>
                  Her organizasyon (tenant) kendi kullanıcılarına, projelerine ve policy
                  ayarlarına sahip, birbirinden tamamen izole bir alandır. Burayı yalnızca{" "}
                  <strong>yeni ve ayrı bir organizasyon</strong> kurmak için kullanın — mevcut bir
                  hesaba kullanıcı eklemek için organizasyon admin&apos;inin Settings → Users
                  ekranını kullanması gerekir.
                </p>
              </GuideBanner>
              <form onSubmit={handleSignupSubmit} className="flex flex-col gap-3">
              <label className="flex flex-col gap-1 text-sm">
                Organizasyon adı
                <Input value={tenantName} onChange={(e) => setTenantName(e.target.value)} required />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Ad Soyad
                <Input value={displayName} onChange={(e) => setDisplayName(e.target.value)} required />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Kullanıcı adı
                <Input value={username} onChange={(e) => setUsername(e.target.value)} required />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Şifre
                <Input type="password" value={password} onChange={(e) => setPassword(e.target.value)} required />
              </label>
              {error && (
                <Alert variant="destructive">
                  <AlertDescription>{error}</AlertDescription>
                </Alert>
              )}
              <Button type="submit" disabled={submitting}>
                {submitting ? "Oluşturuluyor..." : "Organizasyon Oluştur ve Giriş Yap"}
              </Button>
              <button
                type="button"
                className="text-xs text-muted-foreground underline"
                onClick={() => {
                  setError(null);
                  setMode("login");
                }}
              >
                Zaten bir hesabın var mı? Giriş yap
              </button>
              </form>
            </>
          )}

          {mode === "login" && (
            <form onSubmit={handleLoginSubmit} className="flex flex-col gap-3">
              <label className="flex flex-col gap-1 text-sm">
                Kullanıcı adı
                <Input value={username} onChange={(e) => setUsername(e.target.value)} required />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Şifre
                <Input type="password" value={password} onChange={(e) => setPassword(e.target.value)} required />
              </label>
              <label className="flex items-center gap-2 text-sm">
                <Checkbox checked={rememberMe} onCheckedChange={(checked) => setRememberMe(checked === true)} />
                Beni hatırla
              </label>
              {error && (
                <Alert variant="destructive">
                  <AlertDescription>{error}</AlertDescription>
                </Alert>
              )}
              <Button type="submit" disabled={submitting}>
                {submitting ? "Giriş yapılıyor..." : "Giriş Yap"}
              </Button>
              <button
                type="button"
                className="text-xs text-muted-foreground underline"
                onClick={() => {
                  setError(null);
                  setMode("signup");
                }}
              >
                Yeni bir organizasyon mu kuruyorsunuz? Oluştur
              </button>
            </form>
          )}
        </CardContent>
        </Card>
      </div>
    </main>
  );
}
