"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Checkbox } from "@/components/ui/checkbox";
import { InfoHint } from "@/components/ui/info-hint";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { createProject } from "@/lib/api";
import { getToken } from "@/lib/auth";

const DOMAIN_OPTIONS: { value: string; label: string }[] = [
  { value: "ECommerce", label: "E-commerce" },
  { value: "Fintech", label: "Fintech" },
  { value: "InternalTool", label: "Internal Tool" },
  { value: "PublicApi", label: "Public API" },
  { value: "Backoffice", label: "Backoffice" },
  { value: "Other", label: "Other" },
];

const CRITICALITY_OPTIONS = ["Low", "Normal", "High", "Critical"];

export default function NewProjectPage() {
  const router = useRouter();
  const [name, setName] = useState("");
  const [path, setPath] = useState("");
  const [domain, setDomain] = useState(DOMAIN_OPTIONS[0].value);
  const [criticality, setCriticality] = useState("Normal");
  const [ignoreRulesText, setIgnoreRulesText] = useState("bin, obj, .git, node_modules, dist");
  const [privacyConsent, setPrivacyConsent] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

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

    const result = await createProject({ name, path, domain, criticality, ignoreRules });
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

    router.push("/");
  }

  return (
    <div className="mx-auto max-w-lg">
      <Card>
        <CardHeader>
          <CardTitle>Yeni Proje</CardTitle>
          <CardDescription>
            Yalnızca local klasör veya local Git working copy yolu desteklenir. Kaynak kodunuz bu
            makineden dışarı çıkmaz.
          </CardDescription>
        </CardHeader>
        <CardContent>
          <form onSubmit={handleSubmit} className="flex flex-col gap-4">
            <label className="flex flex-col gap-1 text-sm">
              Proje adı
              <Input value={name} onChange={(e) => setName(e.target.value)} required />
            </label>

            <label className="flex flex-col gap-1 text-sm">
              <span className="inline-flex items-center gap-1">
                Local klasör yolu
                <InfoHint text="Taramanın gerçekten çalıştığı Worker servisinin erişebildiği bir klasör yolu olmalı. Bu yol hiçbir zaman veritabanına açık metin olarak yazılmaz; yalnızca bir hash'i saklanır." />
              </span>
              <Input
                value={path}
                onChange={(e) => setPath(e.target.value)}
                placeholder="C:\Projeler\OrnekProje"
                required
              />
            </label>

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
                Kaynak kodun yalnızca bu makinede işleneceğini ve dışarı çıkmayacağını okudum, kabul
                ediyorum.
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
