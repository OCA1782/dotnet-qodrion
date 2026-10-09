"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import {
  FolderGit2,
  LogOut,
  ScrollText,
  Settings as SettingsIcon,
  ShieldCheck,
  Sparkles,
} from "lucide-react";

import { Skeleton } from "@/components/ui/skeleton";
import { clearToken, getToken } from "@/lib/auth";
import { cn } from "@/lib/utils";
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
const NAV_ITEMS = [
  { href: "/", label: "Projeler", icon: FolderGit2, match: (p: string) => p === "/" || p.startsWith("/projects") || p.startsWith("/scans") || p.startsWith("/remediation-plans") },
  { href: "/audit-logs", label: "Audit Log", icon: ScrollText, requiresAuditAccess: true, match: (p: string) => p.startsWith("/audit-logs") },
  { href: "/prompt-runs", label: "AI Geçmişi", icon: Sparkles, requiresAuditAccess: true, match: (p: string) => p.startsWith("/prompt-runs") },
  { href: "/settings", label: "Settings", icon: SettingsIcon, requiresSettingsAccess: true, match: (p: string) => p.startsWith("/settings") },
];

export default function AppLayout({ children }: { children: React.ReactNode }) {
  const router = useRouter();
  const pathname = usePathname();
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
      <div className="flex min-h-screen items-center justify-center bg-background">
        <Skeleton className="h-8 w-32" />
      </div>
    );
  }

  const user = currentUser.data?.ok ? currentUser.data.data : null;
  const canViewAuditLogs = isAdminOrApprover(user?.role);
  const canViewSettings = canAccessSettings(user?.role);

  const visibleNavItems = NAV_ITEMS.filter((item) => {
    if (item.requiresAuditAccess) return canViewAuditLogs;
    if (item.requiresSettingsAccess) return canViewSettings;
    return true;
  });

  return (
    <div className="flex min-h-screen">
      <aside className="flex w-60 shrink-0 flex-col bg-sidebar px-4 py-5 text-sidebar-foreground">
        <div className="mb-8 flex items-center gap-2 px-2">
          <div className="flex size-8 items-center justify-center rounded-lg bg-sidebar-accent text-white shadow-sm">
            <ShieldCheck className="size-4.5" />
          </div>
          <span className="text-base font-semibold tracking-tight text-white">Qodrion</span>
        </div>

        <nav className="flex flex-1 flex-col gap-1">
          {visibleNavItems.map((item) => {
            const active = item.match(pathname);
            const Icon = item.icon;
            return (
              <Link
                key={item.href}
                href={item.href}
                className={cn(
                  "flex items-center gap-2.5 rounded-lg px-3 py-2 text-sm font-medium transition-colors",
                  active
                    ? "bg-sidebar-accent text-white shadow-sm"
                    : "text-sidebar-muted hover:bg-white/5 hover:text-sidebar-foreground",
                )}
              >
                <Icon className="size-4 shrink-0" />
                {item.label}
              </Link>
            );
          })}
        </nav>

        <div className="mt-auto border-t border-white/10 pt-4">
          <div className="flex items-center justify-between px-2">
            <div className="min-w-0">
              {user ? (
                <>
                  <p className="truncate text-sm font-medium text-white">{user.displayName}</p>
                  <p className="text-xs text-sidebar-muted">{user.role}</p>
                </>
              ) : (
                <Skeleton className="h-4 w-20 bg-white/10" />
              )}
            </div>
            <button
              type="button"
              onClick={handleLogout}
              aria-label="Çıkış Yap"
              className="flex size-8 shrink-0 items-center justify-center rounded-lg text-sidebar-muted transition-colors hover:bg-white/10 hover:text-white"
            >
              <LogOut className="size-4" />
            </button>
          </div>
        </div>
      </aside>

      <div className="flex min-h-screen flex-1 flex-col bg-muted/40">
        <main className="flex-1 p-6 md:p-8">
          <div className="animate-in fade-in slide-in-from-bottom-1 duration-300">{children}</div>
        </main>
      </div>
    </div>
  );
}
