"use client";

import { useEffect, useState } from "react";
import type { FormEvent } from "react";
import { useRouter } from "next/navigation";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { firstAdminSetup, getAuthStatus, login } from "@/lib/api";
import { setToken } from "@/lib/auth";

export default function LoginPage() {
  const router = useRouter();
  const [checkingStatus, setCheckingStatus] = useState(true);
  const [setupRequired, setSetupRequired] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [tenantName, setTenantName] = useState("Qodrion Local");
  const [displayName, setDisplayName] = useState("");

  useEffect(() => {
    let cancelled = false;
    getAuthStatus().then((result) => {
      if (cancelled) return;
      if (result.ok && result.data) {
        setSetupRequired(result.data.setupRequired);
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

    const result = await login(username, password);
    setSubmitting(false);

    if (result.ok && result.data) {
      setToken(result.data.token);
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

    setSetupRequired(false);
    setError("Admin oluşturuldu; lütfen giriş yapın.");
  }

  if (checkingStatus) {
    return (
      <main className="mx-auto mt-24 max-w-sm px-6">
        <Skeleton className="h-8 w-32" />
      </main>
    );
  }

  return (
    <main className="mx-auto mt-24 max-w-sm px-6">
      <h1 className="mb-4 text-center text-2xl font-semibold">Qodrion</h1>

      <Card>
        <CardHeader>
          <CardTitle>{setupRequired ? "İlk Admin Kurulumu" : "Giriş Yap"}</CardTitle>
        </CardHeader>
        <CardContent>
          {setupRequired ? (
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
          ) : (
            <form onSubmit={handleLoginSubmit} className="flex flex-col gap-3">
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
                {submitting ? "Giriş yapılıyor..." : "Giriş Yap"}
              </Button>
            </form>
          )}
        </CardContent>
      </Card>
    </main>
  );
}
