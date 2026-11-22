"use client";

import { useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { useCreateGitCredential, useDeleteGitCredential, useGitCredentials } from "@/lib/queries/use-git-credentials";

const PROVIDER_OPTIONS = ["GitHub", "Bitbucket", "AzureDevOps", "Generic"];

/**
 * QODR-0151 — `AiProviderSection` ile aynı desen, ama tenant başına TEK
 * bir satır değil, bir LİSTE yönetiyor (PUT yok, rotasyon = sil +
 * yeniden oluştur). Token hiçbir zaman geri gösterilmez/pre-fill
 * edilmez.
 */
export function GitCredentialsSection({ isAdmin }: { isAdmin: boolean }) {
  const query = useGitCredentials();
  const createMutation = useCreateGitCredential();
  const deleteMutation = useDeleteGitCredential();

  const [name, setName] = useState("");
  const [provider, setProvider] = useState(PROVIDER_OPTIONS[0]);
  const [host, setHost] = useState("");
  const [username, setUsername] = useState("");
  const [token, setToken] = useState("");
  const [error, setError] = useState<string | null>(null);

  if (query.isLoading) {
    return <Skeleton className="h-48 w-full" />;
  }

  if (!query.data?.ok) {
    return (
      <Alert variant="destructive">
        <AlertDescription>{query.data?.message ?? "Git kimlik bilgileri yüklenemedi."}</AlertDescription>
      </Alert>
    );
  }

  const credentials = query.data.data ?? [];

  async function handleCreate() {
    setError(null);
    if (!name.trim() || !host.trim() || !token.trim()) {
      setError("İsim, host ve token zorunludur.");
      return;
    }

    const result = await createMutation.mutateAsync({
      name: name.trim(),
      provider,
      host: host.trim(),
      username: username.trim() || undefined,
      token: token.trim(),
    });
    if (!result.ok) {
      setError(result.message ?? "Kaydedilemedi.");
      return;
    }

    setName("");
    setHost("");
    setUsername("");
    setToken("");
  }

  async function handleDelete(id: string) {
    setError(null);
    const result = await deleteMutation.mutateAsync(id);
    if (!result.ok) {
      setError(result.message ?? "Silinemedi.");
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle className="text-base">Git Kimlik Bilgileri</CardTitle>
      </CardHeader>
      <CardContent className="flex flex-col gap-4">
        <p className="text-sm text-muted-foreground">
          Uzak GitHub/Bitbucket/Azure DevOps repo taraması için PAT/token kaydedin. Kaydedilen bir token şifreli saklanır ve
          hiçbir zaman geri gösterilmez — rotasyon için sil + yeniden ekle. Her kimlik bilgisi yalnızca kaydedildiği host için
          kullanılabilir (ör. &quot;github.com&quot;) — başka bir host&apos;a tarama başlatılırsa bu credential kullanılamaz.
        </p>

        {credentials.length === 0 ? (
          <p className="text-sm text-muted-foreground">Henüz kayıtlı bir Git kimlik bilgisi yok.</p>
        ) : (
          <div className="flex flex-col gap-2">
            {credentials.map((cred) => (
              <div key={cred.id} className="flex items-center justify-between rounded-md border p-2.5 text-sm">
                <div className="flex items-center gap-2">
                  <span className="font-medium">{cred.name}</span>
                  <Badge variant="outline">{cred.provider}</Badge>
                  {cred.host ? (
                    <Badge variant="secondary">{cred.host}</Badge>
                  ) : (
                    <Badge variant="destructive" title="QODR-0155 öncesi oluşturulmuş; artık kullanılamaz, silip yeniden ekleyin.">
                      host yok
                    </Badge>
                  )}
                  {cred.username && <span className="text-xs text-muted-foreground">({cred.username})</span>}
                </div>
                {isAdmin && (
                  <Button
                    size="sm"
                    variant="outline"
                    onClick={() => handleDelete(cred.id)}
                    disabled={deleteMutation.isPending}
                  >
                    Sil
                  </Button>
                )}
              </div>
            ))}
          </div>
        )}

        {isAdmin && (
          <div className="flex flex-col gap-3 border-t pt-4">
            <div className="flex flex-wrap items-end gap-3">
              <label className="flex flex-col gap-1 text-sm">
                İsim
                <Input
                  value={name}
                  onChange={(e) => setName(e.target.value)}
                  placeholder="ör. GitHub - acme-org"
                  className="h-9 w-56"
                />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Sağlayıcı
                <Select value={provider} onValueChange={setProvider}>
                  <SelectTrigger className="w-40">
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    {PROVIDER_OPTIONS.map((option) => (
                      <SelectItem key={option} value={option}>
                        {option}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Host
                <Input
                  value={host}
                  onChange={(e) => setHost(e.target.value)}
                  placeholder="github.com"
                  className="h-9 w-40"
                />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Kullanıcı adı (opsiyonel)
                <Input
                  value={username}
                  onChange={(e) => setUsername(e.target.value)}
                  placeholder="Bitbucket app-password için"
                  className="h-9 w-56"
                />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                Token
                <Input
                  type="password"
                  value={token}
                  onChange={(e) => setToken(e.target.value)}
                  placeholder="ghp_... / pat_..."
                  className="h-9 w-56"
                />
              </label>
              <Button size="sm" onClick={handleCreate} disabled={createMutation.isPending}>
                Ekle
              </Button>
            </div>
          </div>
        )}

        {!isAdmin && <p className="text-xs text-muted-foreground">Bu değerleri yalnızca Admin düzenleyebilir.</p>}
        {error && (
          <Alert variant="destructive">
            <AlertDescription>{error}</AlertDescription>
          </Alert>
        )}
      </CardContent>
    </Card>
  );
}
