"use client";

import { use, useState } from "react";
import type { FormEvent } from "react";
import { useRouter } from "next/navigation";
import { FolderSearchIcon } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { WorkflowPageHeader } from "@/components/workflow-page-header";
import { FolderPicker } from "@/components/folder-picker";
import { Checkbox } from "@/components/ui/checkbox";
import { InfoHint } from "@/components/ui/info-hint";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { getRememberedProjectPath, rememberProjectPath } from "@/lib/project-source";
import { useGitCredentials } from "@/lib/queries/use-git-credentials";
import { useProjectScans } from "@/lib/queries/use-project-scans";
import { useProject } from "@/lib/queries/use-projects";
import type { ScanMode } from "@/lib/api";
import { useAvailableAnalyzers, useStartScan } from "@/lib/queries/use-scan";

const NO_CREDENTIAL = "none";

export default function NewScanPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params);
  const router = useRouter();
  const gitCredentialsQuery = useGitCredentials();
  const projectScansQuery = useProjectScans(id);
  const latestScanId = projectScansQuery.data?.ok ? projectScansQuery.data.data?.[0]?.id : undefined;
  // Proje Git kaynaklıysa Git sekmesi, değilse yerel klasör sekmesi açılır (kullanıcı değiştirebilir).
  const projectQuery = useProject(id);
  const [modeOverride, setModeOverride] = useState<"local" | "git" | null>(null);
  const sourceMode = modeOverride ?? (projectQuery.data?.data?.isGitSourced ? "git" : "local");
  // Yerel yol sunucuda açık metin tutulmaz (yalnızca hash); bu tarayıcıda son kullanılan yol hatırlanır.
  const [rememberedPath] = useState(() => getRememberedProjectPath(id));
  const [path, setPath] = useState(rememberedPath);
  const [pickerOpen, setPickerOpen] = useState(false);
  const [gitUrl, setGitUrl] = useState("");
  const [gitRef, setGitRef] = useState("");
  const [gitCredentialId, setGitCredentialId] = useState(NO_CREDENTIAL);
  const [selectedAnalyzers, setSelectedAnalyzers] = useState<string[]>([]);
  const [timeoutSeconds, setTimeoutSeconds] = useState("");
  const [scanMode, setScanMode] = useState<ScanMode>("Full");
  const [buildTestEnabled, setBuildTestEnabled] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const startScan = useStartScan(id);
  const availableAnalyzers = useAvailableAnalyzers();

  const gitCredentials = gitCredentialsQuery.data?.ok ? (gitCredentialsQuery.data.data ?? []) : [];

  function toggleAnalyzer(name: string, checked: boolean) {
    setSelectedAnalyzers((prev) => (checked ? [...prev, name] : prev.filter((n) => n !== name)));
  }

  async function handleSubmit(e: FormEvent) {
    e.preventDefault();
    setError(null);

    const parsedTimeout = timeoutSeconds.trim() === "" ? undefined : Number(timeoutSeconds);
    const result = await startScan.mutateAsync({
      ...(sourceMode === "local"
        ? { path }
        : {
            gitUrl,
            gitRef: gitRef.trim() || undefined,
            gitCredentialId: gitCredentialId === NO_CREDENTIAL ? undefined : gitCredentialId,
          }),
      enabledAnalyzers: selectedAnalyzers.length > 0 ? selectedAnalyzers : undefined,
      timeoutSeconds: parsedTimeout,
      scanMode,
      buildTestEnabled,
    });

    if (result.status === 401) {
      router.replace("/login");
      return;
    }

    if (!result.ok || !result.data) {
      setError(result.message ?? "Scan başlatılamadı.");
      return;
    }

    if (sourceMode === "local") {
      rememberProjectPath(id, path);
    }

    router.push(`/scans/${result.data.id}`);
  }

  return (
    <div className="mx-auto max-w-4xl">
      <WorkflowPageHeader
        backHref={`/projects/${id}`}
        backLabel="Proje Detayına Dön"
        title="Yeni Scan"
        here={2}
        next={2}
        nextLabel="Başlatılmayı bekliyor"
        projectId={id}
        scanId={latestScanId}
        message="Taranacak kaynağı seçip taramayı başlatın; tarama bitince sonuç sayfası otomatik açılır."
      />
      <div className="mx-auto max-w-2xl">
      <Card>
        <CardHeader>
          <CardTitle>Yeni Scan</CardTitle>
          <CardDescription>
            Local klasör/Git working copy yolu veya uzak bir Git repo URL&apos;si kullanabilirsiniz. Şu an
            yalnızca &quot;Full Scan&quot; profili desteklenir.
          </CardDescription>
        </CardHeader>
        <CardContent>
          <form onSubmit={handleSubmit} className="flex flex-col gap-4">
            <Tabs value={sourceMode} onValueChange={(v) => setModeOverride(v as "local" | "git")}>
              <TabsList>
                <TabsTrigger value="local">Local Klasör</TabsTrigger>
                <TabsTrigger value="git">Git Repo</TabsTrigger>
              </TabsList>

              <TabsContent value="local" className="flex flex-col gap-4 pt-3">
                <div className="flex flex-col gap-1 text-sm">
                  Local klasör yolu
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
                  <p className="text-xs text-muted-foreground">
                    {rememberedPath && path === rememberedPath
                      ? "Bu projenin son kullanılan klasörü getirildi; farklı bir klasör için Gözat'ı kullanabilir veya yolu değiştirebilirsiniz."
                      : rememberedPath
                        ? "Yol değiştirildi; tarama başarıyla başlarsa bu projenin yolu olarak hatırlanır."
                        : "Bu tarayıcıda bu proje için kayıtlı yol yok. Bir kez seçtiğinizde sonraki taramalarda otomatik gelir."}
                  </p>
                </div>
              </TabsContent>

              <TabsContent value="git" className="flex flex-col gap-4 pt-3">
                <label className="flex flex-col gap-1 text-sm">
                  <span className="inline-flex items-center gap-1">
                    Repo URL
                    <InfoHint text="GitHub/Bitbucket/Azure DevOps HTTPS repo URL'si. Worker servisi bu repoyu geçici bir klasöre klonlar, tarar ve klonu hemen siler." />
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
                  Kimlik bilgisi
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

            <div className="flex flex-col gap-2 text-sm">
              <span className="inline-flex items-center gap-1">
                Analyzer seçimi (boş bırakılırsa tümü çalışır)
                <InfoHint text="Her analyzer belirli bir konuya odaklanır: ör. GitleaksSecretScanner gizli bilgi/şifre arar, LegacyDotNetAnalyzer eski .NET sürümlerini tespit eder, RoslynArchitectureAnalyzer katman ihlallerini bulur. Belirli bir konuya odaklanmak için burada seçim yapabilirsiniz; aksi halde hepsi çalışır." />
              </span>
              <div className="flex flex-col gap-2 rounded-md border p-3">
                {availableAnalyzers.isLoading && (
                  <span className="text-muted-foreground text-xs">Yükleniyor...</span>
                )}
                {/* QODR-0159 — hata yanıtında `data` bir dizi değildir; ok kontrolü olmadan .map() çöküyordu. */}
                {(availableAnalyzers.data?.ok && Array.isArray(availableAnalyzers.data.data) ? availableAnalyzers.data.data : []).map((name) => (
                  <label key={name} className="flex items-center gap-2">
                    <Checkbox
                      checked={selectedAnalyzers.includes(name)}
                      onCheckedChange={(checked) => toggleAnalyzer(name, checked === true)}
                    />
                    {name}
                  </label>
                ))}
              </div>
            </div>

            <label className="flex flex-col gap-1 text-sm">
              <span className="inline-flex items-center gap-1">
                Zaman aşımı (saniye, opsiyonel — 10-3600 arası)
                <InfoHint text="Tarama bu süreyi aşarsa durdurulur. Boş bırakılırsa varsayılan zaman aşımı kullanılır. Çok büyük repolarda yetersiz kalırsa artırabilirsiniz." />
              </span>
              <Input
                type="number"
                min={10}
                max={3600}
                value={timeoutSeconds}
                onChange={(e) => setTimeoutSeconds(e.target.value)}
                placeholder="Örn. 300"
              />
            </label>

            <div className="flex flex-col gap-1 text-sm">
              <span className="inline-flex items-center gap-1">
                Tarama türü
                <InfoHint text="Full: seçilen klasörün/Git working copy'nin tamamı (varsayılan). Incremental: daha önce tamamlanmış bir tarama varsa yalnızca değişen dosyalar yeniden analiz edilir (referans yoksa tam taramaya döner). Differential (Lite): Git çalışma kopyası ile HEAD arasındaki fark — yalnızca değişen ve yeni (izlenmeyen) dosyalar taranır; sonuç yalnızca değişen kod alanını kapsar. Differential yalnızca yerel Git klasörü için kullanılabilir." />
              </span>
              <Select value={scanMode} onValueChange={(value) => setScanMode(value as ScanMode)}>
                <SelectTrigger className="w-full" aria-label="Tarama türü">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value="Full">Full — tüm klasör (varsayılan)</SelectItem>
                  <SelectItem value="Incremental">Incremental — değişmemiş dosyaları atla</SelectItem>
                  <SelectItem value="Differential" disabled={sourceMode === "git"}>
                    Differential Lite — çalışma kopyası ↔ HEAD{sourceMode === "git" ? " (yalnızca yerel Git klasörü)" : ""}
                  </SelectItem>
                  <SelectItem value="commit-diff" disabled>
                    İki commit arası fark (Faz 2 — yol haritası)
                  </SelectItem>
                  <SelectItem value="remote-pr" disabled>
                    Uzak PR analizi (Faz 3 — yol haritası)
                  </SelectItem>
                </SelectContent>
              </Select>
              {scanMode === "Differential" && (
                <span className="text-muted-foreground text-xs">
                  Not: Differential tarama yalnızca değişen kod alanını kapsar; tüm proje için Full tarama kullanın.
                </span>
              )}
            </div>

            <label className="flex items-center gap-2 text-sm">
              <Checkbox
                checked={buildTestEnabled}
                onCheckedChange={(checked) => setBuildTestEnabled(checked === true)}
                aria-label="Build/Test doğrulaması"
              />
              <span className="inline-flex items-center gap-1">
                Build/Test doğrulaması
                <InfoHint text="Kod derlenir ve testler çalıştırılır (kapsam ölçülür). Build ya da test başarısızsa gate Block olur. DİKKAT: bu, taranan kodu ÇALIŞTIRIR; Worker'da operatör tarafından etkinleştirilmemişse (BuildTest:Enabled) doğrulama yapılmaz ve sonuç 'Çalıştırılamadı' olarak görünür." />
              </span>
            </label>

            {error && (
              <Alert variant="destructive">
                <AlertDescription>{error}</AlertDescription>
              </Alert>
            )}

            <Button type="submit" disabled={startScan.isPending}>
              {startScan.isPending ? "Başlatılıyor..." : `${scanMode} Scan Başlat`}
            </Button>
          </form>
        </CardContent>
      </Card>
      </div>
    </div>
  );
}
