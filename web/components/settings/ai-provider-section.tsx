"use client";

import { useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { InfoHint } from "@/components/ui/info-hint";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { AiModelPicker } from "@/components/settings/ai-model-picker";
import type { AiModelOption } from "@/lib/api";
import {
  useAiProviderConfig,
  useListAiProviderModels,
  useRemoveAiProviderConfig,
  useTestAiProviderConfig,
  useUpdateAiProviderConfig,
} from "@/lib/queries/use-ai-provider-config";

const PROVIDER_OPTIONS = ["Anthropic", "OpenAI"];

/**
 * QODR-0109/0110 — her tenant kendi AI sağlayıcı/API key'ini
 * girebilir; girmezse global varsayılan sağlayıcı (appsettings/env)
 * kullanılmaya devam eder. `GateThresholdSection` ile aynı desen
 * (Admin-only düzenleme, backend `PUT`/`DELETE /api/settings/ai-provider`
 * zaten Admin-only).
 */
export function AiProviderSection({ isAdmin }: { isAdmin: boolean }) {
  const query = useAiProviderConfig();
  const updateMutation = useUpdateAiProviderConfig();
  const removeMutation = useRemoveAiProviderConfig();

  const [provider, setProvider] = useState(PROVIDER_OPTIONS[0]);
  const [apiKey, setApiKey] = useState("");
  const [model, setModel] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const testMutation = useTestAiProviderConfig();
  const [testResult, setTestResult] = useState<{ ok: boolean; message: string } | null>(null);
  const listModelsMutation = useListAiProviderModels();
  const [models, setModels] = useState<AiModelOption[] | null>(null);
  const [modelsMessage, setModelsMessage] = useState<{ ok: boolean; message: string } | null>(null);

  if (query.isLoading) {
    return <Skeleton className="h-48 w-full" />;
  }

  if (!query.data?.ok || !query.data.data) {
    return (
      <Alert variant="destructive">
        <AlertDescription>{query.data?.message ?? "AI sağlayıcı ayarları yüklenemedi."}</AlertDescription>
      </Alert>
    );
  }

  const config = query.data.data;

  async function handleSave() {
    setError(null);
    setSaved(false);

    if (!apiKey.trim() || !model.trim()) {
      setError("API key ve model zorunludur.");
      return;
    }

    const result = await updateMutation.mutateAsync({ provider, apiKey: apiKey.trim(), model: model.trim() });
    if (!result.ok) {
      setError(result.message ?? "AI sağlayıcı ayarları kaydedilemedi.");
      return;
    }
    setApiKey("");
    setSaved(true);
  }

  async function handleListModels() {
    setError(null);
    setSaved(false);
    setModels(null);
    setModelsMessage(null);

    const result = await listModelsMutation.mutateAsync({ provider, apiKey: apiKey.trim() || undefined });
    if (!result.ok || !result.data) {
      setModelsMessage({ ok: false, message: result.message ?? "Model listesi alınamadı." });
      return;
    }
    setModelsMessage({ ok: result.data.ok, message: result.data.message });
    setModels(result.data.ok ? result.data.models : null);
  }

  function handleProviderChange(value: string) {
    setProvider(value);
    // Başka sağlayıcının modelleri yeni seçimde yanıltıcı olur.
    setModels(null);
    setModelsMessage(null);
  }

  async function handleTest() {
    setError(null);
    setSaved(false);
    setTestResult(null);

    const result = await testMutation.mutateAsync({
      provider,
      apiKey: apiKey.trim() || undefined,
      model: model.trim() || undefined,
    });
    if (!result.ok || !result.data) {
      setTestResult({ ok: false, message: result.message ?? "Bağlantı testi yapılamadı." });
      return;
    }
    const data = result.data;
    setTestResult({
      ok: data.ok,
      message: data.ok ? `${data.message} (${data.provider} / ${data.model}, ${data.latencyMs} ms)` : data.message,
    });
  }

  async function handleRemove() {
    setError(null);
    setSaved(false);

    const result = await removeMutation.mutateAsync();
    if (!result.ok) {
      setError(result.message ?? "AI sağlayıcı ayarları kaldırılamadı.");
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle className="text-base">AI Sağlayıcı</CardTitle>
      </CardHeader>
      <CardContent className="flex flex-col gap-4">
        <p className="text-sm text-muted-foreground">
          Bu tenant için kendi Anthropic veya OpenAI API key&apos;inizi girin. Girmezseniz sistemin genel varsayılan
          sağlayıcısı kullanılır. Kaydedilen bir key hiçbir zaman geri gösterilmez.
        </p>

        {config.hasApiKey ? (
          <p className="text-sm">
            Şu an kayıtlı: <span className="font-medium">{config.provider}</span> ({config.model})
          </p>
        ) : (
          <p className="text-sm text-muted-foreground">Şu an bu tenant için özel bir sağlayıcı yapılandırılmamış.</p>
        )}

        {isAdmin && (
          <div className="flex flex-col gap-3">
            <div className="flex flex-wrap items-end gap-3">
              <label className="flex flex-col gap-1 text-sm">
                Sağlayıcı
                <Select value={provider} onValueChange={handleProviderChange}>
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
                <span className="inline-flex items-center gap-1">
                  Model
                  <InfoHint text="Sağlayıcının API'sinde geçerli, tam model kimliğini yazın (ör. claude-sonnet-5, gpt-5). Hatalı/eski bir model adı, AI özelliklerinin (Modernization Roadmap, AI Narrative) çağrı anında hata vermesine yol açar." />
                </span>
                <Input
                  value={model}
                  onChange={(e) => setModel(e.target.value)}
                  placeholder="ör. claude-sonnet-5 / gpt-5"
                  autoComplete="off"
                  name="ai-model"
                  className="h-9 w-56"
                />
              </label>
              <label className="flex flex-col gap-1 text-sm">
                API Key
                <Input
                  type="password"
                  value={apiKey}
                  onChange={(e) => setApiKey(e.target.value)}
                  placeholder={config.hasApiKey ? "Değiştirmek için yeni key girin" : "sk-..."}
                  autoComplete="new-password"
                  name="ai-api-key"
                  className="h-9 w-56"
                />
              </label>
              <Button size="sm" variant="outline" onClick={handleListModels} disabled={listModelsMutation.isPending}>
                {listModelsMutation.isPending ? "Listeleniyor..." : "Modelleri Listele"}
              </Button>
              <Button size="sm" variant="outline" onClick={handleTest} disabled={testMutation.isPending}>
                {testMutation.isPending ? "Test ediliyor..." : "Bağlantıyı Test Et"}
              </Button>
              <Button size="sm" onClick={handleSave} disabled={updateMutation.isPending}>
                Kaydet
              </Button>
              {config.hasApiKey && (
                <Button size="sm" variant="outline" onClick={handleRemove} disabled={removeMutation.isPending}>
                  Kaldır
                </Button>
              )}
            </div>
          </div>
        )}

        {isAdmin && modelsMessage && !modelsMessage.ok && (
          <Alert variant="destructive">
            <AlertDescription>{modelsMessage.message}</AlertDescription>
          </Alert>
        )}
        {isAdmin && models && models.length > 0 && <AiModelPicker models={models} selected={model} onSelect={setModel} />}
        {isAdmin && modelsMessage?.ok && models && models.length === 0 && (
          <p className="text-sm text-muted-foreground">{modelsMessage.message}</p>
        )}

        {!isAdmin && <p className="text-xs text-muted-foreground">Bu değerleri yalnızca Admin düzenleyebilir.</p>}
        {error && (
          <Alert variant="destructive">
            <AlertDescription>{error}</AlertDescription>
          </Alert>
        )}
        {testResult && (
          <Alert variant={testResult.ok ? "default" : "destructive"} role="status">
            <AlertDescription>{testResult.message}</AlertDescription>
          </Alert>
        )}
        {saved && <p className="text-xs text-emerald-600 dark:text-emerald-400">AI sağlayıcı ayarları güncellendi.</p>}
      </CardContent>
    </Card>
  );
}
