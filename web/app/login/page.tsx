"use client";

import { useEffect, useState } from "react";
import type { CSSProperties, FormEvent } from "react";
import { useRouter } from "next/navigation";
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
    return <main style={styles.main}>Yükleniyor...</main>;
  }

  return (
    <main style={styles.main}>
      <h1 style={styles.title}>Qodrion</h1>

      {setupRequired ? (
        <form onSubmit={handleSetupSubmit} style={styles.form}>
          <h2 style={styles.subtitle}>İlk Admin Kurulumu</h2>
          <label style={styles.label}>
            Kurulum adı
            <input
              style={styles.input}
              value={tenantName}
              onChange={(e) => setTenantName(e.target.value)}
              required
            />
          </label>
          <label style={styles.label}>
            Ad Soyad
            <input
              style={styles.input}
              value={displayName}
              onChange={(e) => setDisplayName(e.target.value)}
              required
            />
          </label>
          <label style={styles.label}>
            Kullanıcı adı
            <input style={styles.input} value={username} onChange={(e) => setUsername(e.target.value)} required />
          </label>
          <label style={styles.label}>
            Şifre
            <input
              style={styles.input}
              type="password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              required
            />
          </label>
          {error && <p style={styles.error}>{error}</p>}
          <button style={styles.button} type="submit" disabled={submitting}>
            {submitting ? "Oluşturuluyor..." : "Admin Oluştur ve Giriş Yap"}
          </button>
        </form>
      ) : (
        <form onSubmit={handleLoginSubmit} style={styles.form}>
          <h2 style={styles.subtitle}>Giriş Yap</h2>
          <label style={styles.label}>
            Kullanıcı adı
            <input style={styles.input} value={username} onChange={(e) => setUsername(e.target.value)} required />
          </label>
          <label style={styles.label}>
            Şifre
            <input
              style={styles.input}
              type="password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              required
            />
          </label>
          {error && <p style={styles.error}>{error}</p>}
          <button style={styles.button} type="submit" disabled={submitting}>
            {submitting ? "Giriş yapılıyor..." : "Giriş Yap"}
          </button>
        </form>
      )}
    </main>
  );
}

const styles: Record<string, CSSProperties> = {
  main: { maxWidth: 420, margin: "4rem auto", padding: "0 1.5rem" },
  title: { marginBottom: "0.5rem" },
  subtitle: { marginBottom: "1rem" },
  form: { display: "flex", flexDirection: "column", gap: "0.75rem" },
  label: { display: "flex", flexDirection: "column", gap: "0.25rem", fontSize: "0.9rem" },
  input: { padding: "0.5rem", fontSize: "1rem" },
  button: { padding: "0.6rem", fontSize: "1rem", cursor: "pointer" },
  error: { color: "#b00020" },
};
