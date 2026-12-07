"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useEffect, useSyncExternalStore } from "react";
import {
  BookOpen,
  ChevronRight,
  FolderGit2,
  LogOut,
  ScrollText,
  Settings as SettingsIcon,
  ShieldCheck,
  Sparkles,
} from "lucide-react";

import { SessionExpiryGuard } from "@/components/session-expiry-guard";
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
// QODR-0157 — `getToken()` yalnızca client'ta (localStorage/sessionStorage)
// anlamlı; önceden bir `useEffect` içinde senkron `setChecked(true)`
// çağrılıyordu (react-hooks/set-state-in-effect). `useSyncExternalStore`,
// tam olarak bunun için var: server/ilk client render'da SSR-güvenli
// `false` döner (hydration mismatch yaratmaz), hydration'dan hemen sonra
// gerçek client değerine geçer — ayrı bir effect+state gerekmez.
function subscribeToNothing() {
  return () => {};
}

function hasTokenSnapshot() {
  return getToken() !== null;
}

function hasTokenServerSnapshot() {
  return false;
}

const NAV_ITEMS = [
  { href: "/", label: "Projeler", icon: FolderGit2, match: (p: string) => p === "/" || p.startsWith("/projects") || p.startsWith("/scans") || p.startsWith("/remediation-plans") },
  { href: "/audit-logs", label: "Audit Log", icon: ScrollText, requiresAuditAccess: true, match: (p: string) => p.startsWith("/audit-logs") },
  { href: "/prompt-runs", label: "AI Geçmişi", icon: Sparkles, requiresAuditAccess: true, match: (p: string) => p.startsWith("/prompt-runs") },
  { href: "/settings", label: "Settings", icon: SettingsIcon, requiresSettingsAccess: true, match: (p: string) => p.startsWith("/settings") },
];

export default function AppLayout({ children }: { children: React.ReactNode }) {
  const router = useRouter();
  const pathname = usePathname();
  const hasToken = useSyncExternalStore(subscribeToNothing, hasTokenSnapshot, hasTokenServerSnapshot);
  const currentUser = useCurrentUser();

  // QODR-0157 düzeltme/düzeltme — bu effect `hasToken`'a DEĞİL, doğrudan
  // `getToken()`'a bakmalı: `useSyncExternalStore`'un hydration sonrası
  // "gerçek" değere düzeltme re-render'ı ile bu effect'in İLK mount'ta
  // çalışması AYNI commit'te olabiliyor — `hasToken` o anda hâlâ SSR
  // snapshot'ı (`false`) olabileceğinden, buna bakan bir effect token
  // GERÇEKTEN VARKEN BİLE yanlışlıkla `/login`'e yönlendirebiliyordu
  // (canlı testte yakalandı). `getToken()` effect içinde senkron ve
  // doğru olduğundan bu yarış durumu oluşmaz.
  useEffect(() => {
    if (!getToken()) {
      router.replace("/login");
    }
  }, [router]);

  function handleLogout() {
    clearToken();
    router.push("/login");
  }

  if (!hasToken) {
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
      <SessionExpiryGuard />
      <aside className="relative flex w-64 shrink-0 flex-col overflow-hidden bg-gradient-to-b from-sidebar via-sidebar to-[oklch(0.1_0.025_265)] px-4 py-6 text-sidebar-foreground">
        <div
          aria-hidden
          className="pointer-events-none absolute -top-24 -left-20 size-64 rounded-full bg-sidebar-accent/20 blur-3xl"
        />

        <div className="relative mb-10 flex items-center gap-2.5 px-2">
          <div className="flex size-9 items-center justify-center rounded-xl bg-gradient-to-br from-sidebar-accent to-indigo-400 text-white shadow-lg shadow-sidebar-accent/30">
            <ShieldCheck className="size-5" />
          </div>
          <span className="text-lg font-semibold tracking-tight text-white">Qodrion</span>
        </div>

        <nav className="relative flex flex-1 flex-col gap-1">
          {visibleNavItems.map((item) => {
            const active = item.match(pathname);
            const Icon = item.icon;
            return (
              <Link
                key={item.href}
                href={item.href}
                className={cn(
                  "group flex items-center gap-2.5 rounded-lg px-3 py-2.5 text-sm font-medium transition-all duration-150",
                  active
                    ? "bg-gradient-to-r from-sidebar-accent to-sidebar-accent/80 text-white shadow-md shadow-sidebar-accent/25"
                    : "text-sidebar-muted hover:translate-x-0.5 hover:bg-white/[0.06] hover:text-sidebar-foreground",
                )}
              >
                <Icon className={cn("size-4 shrink-0 transition-transform", !active && "group-hover:scale-110")} />
                <span className="flex-1">{item.label}</span>
                {active && <ChevronRight className="size-3.5 shrink-0 opacity-80" />}
              </Link>
            );
          })}
        </nav>

        <div className="relative border-t border-white/10 pt-3 text-center text-xs text-sidebar-muted/70">
          {user?.displayName ?? ""}
        </div>
      </aside>

      <div className="flex min-h-screen flex-1 flex-col bg-muted/40">
        <header className="flex items-center justify-between border-b bg-card px-6 py-3.5 md:px-10">
          <span className="text-xs font-semibold tracking-wider text-muted-foreground uppercase">
            {pathname.startsWith("/guide") ? "Kılavuz" : (visibleNavItems.find((item) => item.match(pathname))?.label ?? "Qodrion")}
          </span>
          <div className="flex items-center gap-3">
            <Link
              href="/guide"
              className="flex items-center gap-1.5 rounded-full bg-primary/10 px-3.5 py-1.5 text-sm font-medium text-primary transition-colors hover:bg-primary/15"
            >
              <BookOpen className="size-3.5" />
              Kılavuz
            </Link>
            <div className="hidden text-right sm:block">
              {user ? (
                <>
                  <p className="text-sm leading-tight font-medium">{user.displayName}</p>
                  <p className="text-xs leading-tight text-muted-foreground">{user.role}</p>
                </>
              ) : (
                <Skeleton className="h-4 w-24" />
              )}
            </div>
            <div className="flex size-9 items-center justify-center rounded-full bg-gradient-to-br from-primary to-indigo-400 text-sm font-semibold text-primary-foreground shadow-sm">
              {user?.displayName?.slice(0, 1).toUpperCase() ?? "?"}
            </div>
            <button
              type="button"
              onClick={handleLogout}
              aria-label="Çıkış Yap"
              className="flex size-9 shrink-0 items-center justify-center rounded-lg text-muted-foreground transition-colors hover:bg-muted hover:text-foreground"
            >
              <LogOut className="size-4" />
            </button>
          </div>
        </header>

        <main className="flex-1 p-6 md:p-10 lg:p-12">
          <div className="animate-in fade-in slide-in-from-bottom-1 duration-300">{children}</div>
        </main>
      </div>
    </div>
  );
}
