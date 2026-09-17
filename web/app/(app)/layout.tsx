"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";

import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { clearToken, getToken } from "@/lib/auth";
import { useCurrentUser } from "@/lib/queries/use-current-user";
import { canAccessSettings, isAdminOrApprover } from "@/lib/roles";

/**
 * QODR-0061 — auth guard: JWT `localStorage`'da tutulduğundan (bkz.
 * `lib/auth.ts`), sunucu tarafı bir Next.js `middleware.ts` bunu
 * kontrol edemez (middleware `localStorage`'a erişemez). Bu yüzden
 * guard client-side'dır: mount'ta token kontrolü, yoksa `/login`'e
 * yönlendirme. Bu, yalnızca korumalı route group'u (`(app)`) kapsar —
 * `(auth)/login` guard'sızdır.
 */
export default function AppLayout({ children }: { children: React.ReactNode }) {
  const router = useRouter();
  const [checked, setChecked] = useState(false);
  const currentUser = useCurrentUser();

  useEffect(() => {
    if (!getToken()) {
      router.replace("/login");
      return;
    }
    setChecked(true);
  }, [router]);

  function handleLogout() {
    clearToken();
    router.push("/login");
  }

  if (!checked) {
    return (
      <div className="flex min-h-screen items-center justify-center">
        <Skeleton className="h-8 w-32" />
      </div>
    );
  }

  const user = currentUser.data?.ok ? currentUser.data.data : null;
  const canViewAuditLogs = isAdminOrApprover(user?.role);
  const canViewSettings = canAccessSettings(user?.role);

  return (
    <div className="flex min-h-screen">
      <aside className="w-56 shrink-0 border-r bg-muted/30 p-4">
        <div className="mb-6 text-lg font-semibold">Qodrion</div>
        <nav className="flex flex-col gap-1">
          <Link
            href="/"
            className="rounded-md px-3 py-2 text-sm font-medium hover:bg-accent hover:text-accent-foreground"
          >
            Projeler
          </Link>
          {canViewAuditLogs && (
            <Link
              href="/audit-logs"
              className="rounded-md px-3 py-2 text-sm font-medium hover:bg-accent hover:text-accent-foreground"
            >
              Audit Log
            </Link>
          )}
          {canViewAuditLogs && (
            <Link
              href="/prompt-runs"
              className="rounded-md px-3 py-2 text-sm font-medium hover:bg-accent hover:text-accent-foreground"
            >
              AI Geçmişi
            </Link>
          )}
          {canViewSettings && (
            <Link
              href="/settings"
              className="rounded-md px-3 py-2 text-sm font-medium hover:bg-accent hover:text-accent-foreground"
            >
              Settings
            </Link>
          )}
        </nav>
      </aside>

      <div className="flex min-h-screen flex-1 flex-col">
        <header className="flex items-center justify-between border-b px-6 py-3">
          <div className="text-sm text-muted-foreground">
            {user ? (
              <span>
                {user.displayName} <span className="text-xs">({user.role})</span>
              </span>
            ) : (
              <Skeleton className="h-4 w-24" />
            )}
          </div>
          <Button variant="outline" size="sm" onClick={handleLogout}>
            Çıkış Yap
          </Button>
        </header>

        <main className="flex-1 p-6">{children}</main>
      </div>
    </div>
  );
}
