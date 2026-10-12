"use client";

import { Clock, KeyRound, MonitorCog, Settings as SettingsIcon, Shield, Sparkles, Users } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { GuideBanner } from "@/components/ui/guide-banner";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { AiProviderSection } from "@/components/settings/ai-provider-section";
import { GitCredentialsSection } from "@/components/settings/git-credentials-section";
import { PolicyTab } from "@/components/settings/policy-tab";
import { RetentionTab } from "@/components/settings/retention-tab";
import { UsersTab } from "@/components/settings/users-tab";
import { WindowsAgentTab } from "@/components/settings/windows-agent-tab";
import { useCurrentUser } from "@/lib/queries/use-current-user";

export default function SettingsPage() {
  const currentUser = useCurrentUser();
  const role = currentUser.data?.ok ? currentUser.data.data?.role : undefined;
  const isAdmin = role === "Admin";
  // QODR-0076 — Reviewer/Approver, policy değişikliği önerme/onaylama akışına
  // erişebilmek için Settings'e girebilir, ama yalnızca Policy sekmesini görür;
  // Users/Retention/Windows Agent hâlâ Admin-only (bkz. QODR-0038/0060 kararı).
  const canAccessPolicyOnly = role === "Reviewer" || role === "Approver";

  if (currentUser.data && !isAdmin && !canAccessPolicyOnly) {
    return (
      <div className="mx-auto max-w-3xl">
        <Alert variant="destructive">
          <AlertDescription>Bu sayfayı görüntülemek için Admin, Reviewer veya Approver rolü gereklidir.</AlertDescription>
        </Alert>
      </div>
    );
  }

  if (canAccessPolicyOnly) {
    return (
      <div className="mx-auto max-w-5xl">
        <h1 className="mb-6 text-2xl font-semibold">Settings — Policy</h1>
        <GuideBanner>
          <p>
            Rolünüz (Reviewer/Approver) yalnızca Policy sekmesine erişebilir — hangi kuralların
            etkin olduğunu görür, yeni bir policy pack önerebilir veya bekleyen önerileri
            onaylayabilirsiniz.
          </p>
        </GuideBanner>
        <PolicyTab />
      </div>
    );
  }

  return (
    <div className="mx-auto max-w-5xl">
      <div className="mb-8 flex items-center gap-3.5">
        <div className="flex size-11 items-center justify-center rounded-xl bg-gradient-to-br from-primary/25 to-primary/5 text-primary shadow-sm">
          <SettingsIcon className="size-5" />
        </div>
        <h1 className="text-2xl font-semibold tracking-tight">Settings</h1>
      </div>

      <GuideBanner
        items={[
          { term: "Users", description: "Kullanıcı ekleme, rol ve durum yönetimi.", icon: Users },
          { term: "Policy", description: "Hangi kuralların çalışacağı ve N-of-M onaylı değişiklik akışı.", icon: Shield },
          { term: "Retention", description: "Verilerin ne kadar süre saklandığı.", icon: Clock },
          { term: "Windows Agent", description: "Yerel .NET Framework build-doğrulama bileşeninin durumu.", icon: MonitorCog },
          { term: "AI Sağlayıcı", description: "Hangi AI modelinin kullanılacağı.", icon: Sparkles },
          { term: "Git Kimlik Bilgileri", description: "Uzak repo (GitHub/Bitbucket/Azure DevOps) taraması için PAT/token yönetimi.", icon: KeyRound },
        ]}
      >
        <p>Tüm sekmeler yalnızca Admin rolüne açıktır.</p>
      </GuideBanner>

      <Tabs defaultValue="users">
        <TabsList>
          <TabsTrigger value="users">
            <Users className="size-3.5" /> Users
          </TabsTrigger>
          <TabsTrigger value="policy">
            <Shield className="size-3.5" /> Policy
          </TabsTrigger>
          <TabsTrigger value="retention">
            <Clock className="size-3.5" /> Retention
          </TabsTrigger>
          <TabsTrigger value="windows-agent">
            <MonitorCog className="size-3.5" /> Windows Agent
          </TabsTrigger>
          <TabsTrigger value="ai-provider">
            <Sparkles className="size-3.5" /> AI Sağlayıcı
          </TabsTrigger>
          <TabsTrigger value="git-credentials">
            <KeyRound className="size-3.5" /> Git Kimlik Bilgileri
          </TabsTrigger>
        </TabsList>
        <TabsContent value="users">
          <UsersTab />
        </TabsContent>
        <TabsContent value="policy">
          <PolicyTab />
        </TabsContent>
        <TabsContent value="retention">
          <RetentionTab isAdmin={isAdmin} />
        </TabsContent>
        <TabsContent value="windows-agent">
          <WindowsAgentTab />
        </TabsContent>
        <TabsContent value="ai-provider">
          <AiProviderSection isAdmin={isAdmin} />
        </TabsContent>
        <TabsContent value="git-credentials">
          <GitCredentialsSection isAdmin={isAdmin} />
        </TabsContent>
      </Tabs>
    </div>
  );
}
