"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";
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
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    setError(null);

    if (!getToken()) {
      router.replace("/login");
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
    <main style={{ maxWidth: 480, margin: "3rem auto", padding: "0 1.5rem" }}>
      <h1>Yeni Proje</h1>
      <p style={{ fontSize: "0.9rem", color: "#666" }}>
        Yalnızca local klasör veya local Git working copy yolu desteklenir. Kaynak kodunuz bu
        makineden dışarı çıkmaz.
      </p>

      <form onSubmit={handleSubmit} style={{ display: "flex", flexDirection: "column", gap: "0.75rem" }}>
        <label style={{ display: "flex", flexDirection: "column", gap: "0.25rem" }}>
          Proje adı
          <input value={name} onChange={(e) => setName(e.target.value)} required style={{ padding: "0.5rem" }} />
        </label>

        <label style={{ display: "flex", flexDirection: "column", gap: "0.25rem" }}>
          Local klasör yolu
          <input
            value={path}
            onChange={(e) => setPath(e.target.value)}
            placeholder="C:\Projeler\OrnekProje"
            required
            style={{ padding: "0.5rem" }}
          />
        </label>

        <label style={{ display: "flex", flexDirection: "column", gap: "0.25rem" }}>
          Domain
          <select value={domain} onChange={(e) => setDomain(e.target.value)} style={{ padding: "0.5rem" }}>
            {DOMAIN_OPTIONS.map((option) => (
              <option key={option.value} value={option.value}>
                {option.label}
              </option>
            ))}
          </select>
        </label>

        <label style={{ display: "flex", flexDirection: "column", gap: "0.25rem" }}>
          Kritiklik
          <select value={criticality} onChange={(e) => setCriticality(e.target.value)} style={{ padding: "0.5rem" }}>
            {CRITICALITY_OPTIONS.map((option) => (
              <option key={option} value={option}>
                {option}
              </option>
            ))}
          </select>
        </label>

        <label style={{ display: "flex", flexDirection: "column", gap: "0.25rem" }}>
          Ignore rules (virgülle ayrılmış)
          <input
            value={ignoreRulesText}
            onChange={(e) => setIgnoreRulesText(e.target.value)}
            style={{ padding: "0.5rem" }}
          />
        </label>

        {error && <p style={{ color: "#b00020" }}>{error}</p>}

        <button type="submit" disabled={submitting} style={{ padding: "0.6rem", cursor: "pointer" }}>
          {submitting ? "Oluşturuluyor..." : "Projeyi Oluştur"}
        </button>
      </form>
    </main>
  );
}
