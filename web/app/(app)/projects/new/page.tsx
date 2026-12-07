"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";
import { FolderSearchIcon } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { BackLink } from "@/components/ui/back-link";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { FolderPicker } from "@/components/folder-picker";
import { Checkbox } from "@/components/ui/checkbox";
import { InfoHint } from "@/components/ui/info-hint";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { createProject } from "@/lib/api";
import { rememberProjectPath } from "@/lib/project-source";
import { getToken } from "@/lib/auth";
import { useGitCredentials } from "@/lib/queries/use-git-credentials";

const DOMAIN_OPTIONS: { value: string; label: string }[] = [
  { value: "ECommerce", label: "E-commerce" },
  { value: "Fintech", label: "Fintech" },
  { value: "InternalTool", label: "Internal Tool" },
  { value: "PublicApi", label: "Public API" },
  { value: "Backoffice", label: "Backoffice" },
  { value: "Other", label: "Other" },
];

const CRITICALITY_OPTIONS = ["Low", "Normal", "High", "Critical"];
const NO_CREDENTIAL = "none";

export default function NewProjectPage() {
  const router = useRouter();
  const gitCredentialsQuery = useGitCredentials();
  const [sourceMode, setSourceMode] = useState<"local" | "git">("local");
  const [name, setName] = useState("");
  const [path, setPath] = useState("");
  const [pickerOpen, setPickerOpen] = useState(false);
  const [gitUrl, setGitUrl] = useState("");
  const [gitRef, setGitRef] = useState("");
  const [gitCredentialId, setGitCredentialId] = useState(NO_CREDENTIAL);
  const [domain, setDomain] = useState(DOMAIN_OPTIONS[0].value);
  const [criticality, setCriticality] = useState("Normal");
  const [ignoreRulesText, setIgnoreRulesText] = useState("bin, obj, .git, node_modules, dist");
  const [privacyConsent, setPrivacyConsent] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  const gitCredentials = gitCredentialsQuery.data?.ok ? (gitCredentialsQuery.data.data ?? []) : [];

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    setError(null);

    if (!getToken()) {
      router.replace("/login");
      return;
    }

    if (!privacyConsent) {
      setError("Devam etmek için gizlilik bildirimini onaylamanız gerekir.");
      return;
    }

    setSubmitting(true);
    const ignoreRules = ignoreRulesText
      .split(",")
      .map((rule) => rule.trim())
      .filter((rule) => rule.length > 0);

    const result = await createProject(
      sourceMode === "local"
        ? { name, path, domain, criticality, ignoreRules }
        : {
            name,
            domain,
            criticality,
            ignoreRules,
            gitUrl,
            gitRef: gitRef.trim() || undefined,
            gitCredentialId: gitCredentialId === NO_CREDENTIAL ? undefined : gitCredentialId,
          },
    );
    setSubmitting(false);

    if (result.status === 401) {
      router.replace("/login");
      return;
    }

    if (result.status === 403) {
      setError("Bu işlem için yetkiniz yok (yalnızca Admin/Reviewer proje ekleyebilir).");
      return;
    }

    if (!result.ok) {
      setError(result.message ?? "Proje oluşturulamadı.");
      return;
    }

    if (sourceMode === "local" && result.data?.id) {
      // Sunucu yolu açık metin tutmaz; "Yeni Scan" formunu önceden doldurmak için bu tarayıcıda hatırlanır.
      rememberProjectPath(result.data.id, path);
    }

    // Kullanıcıyı listeye değil yeni projenin sayfasına götür: orada "sıradaki adım: taramayı başlat" yönlendirmesi var.
    router.push(result.data?.id ? `/projects/${result.data.id}` : "/");
  }

  return (
    <div className="mx-auto max-w-lg">
      <BackLink href="/" label="Projeler'e Dön" />
      <Card>
        <CardHeader>
          <CardTitle>Yeni Proje</CardTitle>
          <CardDescription>
            Local klasör/Git working copy yolu veya uzak bir Git repo URL&apos;si (GitHub/Bitbucket/Azure
            DevOps, public ya da kayıtlı bir token ile private) kullanabilirsiniz.
          </CardDescription>
        </CardHeader>
        <CardContent>
          <form onSubmit={handleSubmit} className="flex flex-col gap-4">
            <label className="flex flex-col gap-1 text-sm">
              Proje adı
              <Input value={name} onChange={(e) => setName(e.target.value)} required />
            </label>

            <Tabs value={sourceMode} onValueChange={(v) => setSourceMode(v as "local" | "git")}>
              <TabsList>
                <TabsTrigger value="local">Local Klasör</TabsTrigger>
                <TabsTrigger value="git">Git Repo</TabsTrigger>
              </TabsList>

              <TabsContent value="local" className="flex flex-col gap-4 pt-3">
                <div className="flex flex-col gap-1 text-sm">
                  <span className="inline-flex items-center gap-1">
                    Local klasör yolu
                    <InfoHint text="Taramanın gerçekten çalıştığı Worker servisinin erişebildiği bir klasör yolu olmalı. 'Gözat' ile tarama kökü altındaki klasörlerden seçebilir veya yolu elle yazabilirsiniz. Bu yol hiçbir zaman veritabanına açık metin olarak yazılmaz; yalnızca bir hash'i saklanır." />
                  </span>
                  <div className="flex gap-2">
                    <Input
                      value={path}
                      onChange={(e) => setPath(e.target.value)}
                      placeholder="C:\Projeler\OrnekProje"
                      required={sourceMode === "local"}
                      aria-label="Local klasör yolu"
                    />
                    <Button type="button" variant="outline" onClick={() => setPickerOpen(true)}>
                      <FolderSearchIcon className="size-4" />
                      Gözat
                    </Button>
                  </div>
                  <FolderPicker open={pickerOpen} onOpenChange={setPickerOpen} initialPath={path} onSelect={setPath} />
                </div>
              </TabsContent>

              <TabsContent value="git" className="flex flex-col gap-4 pt-3">
                <label className="flex flex-col gap-1 text-sm">
                  <span className="inline-flex items-center gap-1">
                    Repo URL
                    <InfoHint text="GitHub/Bitbucket/Azure DevOps HTTPS repo URL'si (ör. https://github.com/owner/repo.git). Worker servisi bu repoyu geçici bir klasöre klonlar, tarar ve klonu hemen siler." />
                  </span>
                  <Input
                    value={gitUrl}
                    onChange={(e) => setGitUrl(e.target.value)}
                    placeholder="https://github.com/owner/repo.git"
                    required={sourceMode === "git"}
                  />
                </label>

                <label className="flex flex-col gap-1 text-sm">
                  Branch/ref (opsiyonel)
                  <Input value={gitRef} onChange={(e) => setGitRef(e.target.value)} placeholder="main — boş bırakılırsa repo varsayılanı" />
                </label>

                <label className="flex flex-col gap-1 text-sm">
                  <span className="inline-flex items-center gap-1">
                    Kimlik bilgisi
                    <InfoHint text="Repo public ise 'Herkese açık repo'yu seçin — kimlik doğrulama gerekmez. Private bir repoysa, Settings → Git Kimlik Bilgileri'nde önceden kaydettiğiniz bir token'ı seçin." />
                  </span>
                  <Select value={gitCredentialId} onValueChange={setGitCredentialId}>
                    <SelectTrigger className="w-full">
                      <SelectValue />
                    </SelectTrigger>
                    <SelectContent>
                      <SelectItem value={NO_CREDENTIAL}>Herkese açık repo (token gerekmez)</SelectItem>
                      {gitCredentials.map((cred) => (
                        <SelectItem key={cred.id} value={cred.id}>
                          {cred.name} ({cred.provider} · {cred.host ?? "host yok"})
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                </label>
              </TabsContent>
            </Tabs>

            <label className="flex flex-col gap-1 text-sm">
              <span className="inline-flex items-center gap-1">
                Domain
                <InfoHint text="Projenin iş alanını sınıflandırır (raporlarda ve filtrelerde görünür). Risk skorunu doğrudan etkilemez — onu etkileyen alan aşağıdaki 'Kritiklik'tir." />
              </span>
              <Select value={domain} onValueChange={setDomain}>
                <SelectTrigger className="w-full">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {DOMAIN_OPTIONS.map((option) => (
                    <SelectItem key={option.value} value={option.value}>
                      {option.label}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </label>

            <label className="flex flex-col gap-1 text-sm">
              <span className="inline-flex items-center gap-1">
                Kritiklik
                <InfoHint text="Risk skorundaki 'Business Criticality' faktörünü doğrudan belirler (Low=25, Normal=50, High=75, Critical=100). Daha kritik bir proje, aynı bulgu için daha yüksek risk skoru alır." />
              </span>
              <Select value={criticality} onValueChange={setCriticality}>
                <SelectTrigger className="w-full">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {CRITICALITY_OPTIONS.map((option) => (
                    <SelectItem key={option} value={option}>
                      {option}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </label>

            <label className="flex flex-col gap-1 text-sm">
              <span className="inline-flex items-center gap-1">
                Ignore rules (virgülle ayrılmış)
                <InfoHint text="Tarama sırasında atlanacak klasör/dosya adı parçaları. Varsayılanlar (bin, obj, .git, node_modules, dist) derleme çıktısı ve bağımlılık klasörlerinin yanlışlıkla taranmasını önler." />
              </span>
              <Input value={ignoreRulesText} onChange={(e) => setIgnoreRulesText(e.target.value)} />
            </label>

            <label className="flex items-start gap-2 text-sm">
              <Checkbox
                checked={privacyConsent}
                onCheckedChange={(checked) => setPrivacyConsent(checked === true)}
                className="mt-0.5"
              />
              <span>
                {sourceMode === "local"
                  ? "Kaynak kodun yalnızca bu makinede işleneceğini ve dışarı çıkmayacağını okudum, kabul ediyorum."
                  : "Repo'nun Worker servisi tarafından geçici bir klasöre klonlanacağını, taranıp klonun hemen silineceğini ve içeriğin üçüncü bir tarafa/dış bir servise gönderilmeyeceğini okudum, kabul ediyorum."}
              </span>
            </label>

            {error && (
              <Alert variant="destructive">
                <AlertDescription>{error}</AlertDescription>
              </Alert>
            )}

            <Button type="submit" disabled={submitting || !privacyConsent}>
              {submitting ? "Oluşturuluyor..." : "Projeyi Oluştur"}
            </Button>
          </form>
        </CardContent>
      </Card>
    </div>
  );
}
