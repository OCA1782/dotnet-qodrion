"use client";

import { useCallback, useEffect, useState } from "react";
import { useRouter } from "next/navigation";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { refreshSession } from "@/lib/api";
import { clearToken, getToken, getTokenExpiryMs, isTokenRemembered, setToken } from "@/lib/auth";

/** Süre dolmadan bu kadar önce "oturumu uzat" penceresi açılır; cevap gelmezse süre dolunca çıkış yapılır. */
export const SESSION_WARNING_MS = 2 * 60 * 1000;

export type SessionPhase = "ok" | "warning" | "expired";

export function getSessionPhase(expiryMs: number | null, nowMs: number, warningMs = SESSION_WARNING_MS): {
  phase: SessionPhase;
  remainingMs: number;
} {
  if (expiryMs === null) return { phase: "ok", remainingMs: Number.POSITIVE_INFINITY };
  const remainingMs = expiryMs - nowMs;
  if (remainingMs <= 0) return { phase: "expired", remainingMs: 0 };
  return { phase: remainingMs <= warningMs ? "warning" : "ok", remainingMs };
}

export function formatRemaining(ms: number): string {
  const total = Math.max(0, Math.ceil(ms / 1000));
  const minutes = Math.floor(total / 60);
  const seconds = total % 60;
  return `${minutes}:${seconds.toString().padStart(2, "0")}`;
}

/**
 * Oturum süresi dolmadan kullanıcıya "uzatılsın mı?" diye sorar. Süresi dolmuş bir JWT yenilenemeyeceğinden
 * pencere sürenin dolmasına <see cref="SESSION_WARNING_MS"/> kala açılır; kullanıcı yanıt vermezse süre
 * dolduğunda oturum sıfırlanır ve giriş ekranına yönlendirilir. Sekme uykudan dönünce de kontrol edilir.
 */
export function SessionExpiryGuard() {
  const router = useRouter();
  const [remainingMs, setRemainingMs] = useState<number | null>(null);
  const [extending, setExtending] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const logout = useCallback(() => {
    clearToken();
    router.replace("/login");
  }, [router]);

  useEffect(() => {
    function tick() {
      const { phase, remainingMs: remaining } = getSessionPhase(getTokenExpiryMs(getToken()), Date.now());
      if (phase === "expired" && getToken()) {
        logout();
        return;
      }
      setRemainingMs(phase === "warning" ? remaining : null);
    }

    tick();
    const timer = window.setInterval(tick, 1000);
    document.addEventListener("visibilitychange", tick);
    return () => {
      window.clearInterval(timer);
      document.removeEventListener("visibilitychange", tick);
    };
  }, [logout]);

  async function handleExtend() {
    setExtending(true);
    setError(null);
    const remembered = isTokenRemembered();
    const result = await refreshSession(remembered);
    setExtending(false);
    if (result.ok && result.data) {
      setToken(result.data.token, remembered);
      setRemainingMs(null);
      return;
    }
    if (result.status === 401) {
      logout();
      return;
    }
    setError(result.message ?? "Oturum uzatılamadı, tekrar deneyin.");
  }

  const open = remainingMs !== null;

  return (
    <Dialog open={open} onOpenChange={() => {}}>
      <DialogContent
        showCloseButton={false}
        onInteractOutside={(e) => e.preventDefault()}
        onEscapeKeyDown={(e) => e.preventDefault()}
      >
        <DialogHeader>
          <DialogTitle>Oturumunuz sona eriyor</DialogTitle>
          <DialogDescription>
            Oturum süreniz dolmak üzere. Devam etmek istiyorsanız oturumu uzatın; aksi halde kalan süre
            bitince otomatik olarak çıkış yapılır ve giriş ekranına yönlendirilirsiniz.
          </DialogDescription>
        </DialogHeader>

        <p className="text-center text-3xl font-semibold tabular-nums" role="timer" aria-live="off">
          {formatRemaining(remainingMs ?? 0)}
        </p>

        {error && (
          <Alert variant="destructive">
            <AlertDescription>{error}</AlertDescription>
          </Alert>
        )}

        <div className="flex justify-end gap-2">
          <Button type="button" variant="outline" onClick={logout}>
            Çıkış yap
          </Button>
          <Button type="button" onClick={() => void handleExtend()} disabled={extending}>
            {extending ? "Uzatılıyor..." : "Oturumu uzat"}
          </Button>
        </div>
      </DialogContent>
    </Dialog>
  );
}
