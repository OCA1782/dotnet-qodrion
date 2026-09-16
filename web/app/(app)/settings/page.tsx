"use client";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { PolicyTab } from "@/components/settings/policy-tab";
import { RetentionTab } from "@/components/settings/retention-tab";
import { UsersTab } from "@/components/settings/users-tab";
import { WindowsAgentTab } from "@/components/settings/windows-agent-tab";
import { useCurrentUser } from "@/lib/queries/use-current-user";

export default function SettingsPage() {
  const currentUser = useCurrentUser();
  const role = currentUser.data?.ok ? currentUser.data.data?.role : undefined;

  if (currentUser.data && role !== "Admin") {
    return (
      <div className="mx-auto max-w-3xl">
        <Alert variant="destructive">
          <AlertDescription>Bu sayfayı görüntülemek için Admin rolü gereklidir.</AlertDescription>
        </Alert>
      </div>
    );
  }

  return (
    <div className="mx-auto max-w-5xl">
      <h1 className="mb-6 text-2xl font-semibold">Settings</h1>

      <Tabs defaultValue="users">
        <TabsList>
          <TabsTrigger value="users">Users</TabsTrigger>
          <TabsTrigger value="policy">Policy</TabsTrigger>
          <TabsTrigger value="retention">Retention</TabsTrigger>
          <TabsTrigger value="windows-agent">Windows Agent</TabsTrigger>
        </TabsList>
        <TabsContent value="users">
          <UsersTab />
        </TabsContent>
        <TabsContent value="policy">
          <PolicyTab />
        </TabsContent>
        <TabsContent value="retention">
          <RetentionTab />
        </TabsContent>
        <TabsContent value="windows-agent">
          <WindowsAgentTab />
        </TabsContent>
      </Tabs>
    </div>
  );
}
