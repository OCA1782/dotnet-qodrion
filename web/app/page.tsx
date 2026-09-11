"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { listProjects, type ProjectResponse } from "@/lib/api";
import { clearToken, getToken } from "@/lib/auth";

export default function ProjectListPage() {
  const router = useRouter();
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [projects, setProjects] = useState<ProjectResponse[]>([]);

  useEffect(() => {
    if (!getToken()) {
      router.replace("/login");
      return;
    }

    let cancelled = false;
    listProjects().then((result) => {
      if (cancelled) return;

      if (result.status === 401) {
        clearToken();
        router.replace("/login");
        return;
      }

      if (result.ok && result.data) {
        setProjects(result.data);
      } else {
        setError(result.message ?? "Projeler yüklenemedi.");
      }
      setLoading(false);
    });

    return () => {
      cancelled = true;
    };
  }, [router]);

  function handleLogout() {
    clearToken();
    router.push("/login");
  }

  return (
    <main style={{ maxWidth: 800, margin: "3rem auto", padding: "0 1.5rem" }}>
      <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", marginBottom: "1.5rem" }}>
        <h1>Qodrion — Projeler</h1>
        <div>
          <Link href="/projects/new" style={{ marginRight: "1rem" }}>
            + Yeni Proje
          </Link>
          <button onClick={handleLogout}>Çıkış Yap</button>
        </div>
      </div>

      {loading && <p>Yükleniyor...</p>}
      {error && <p style={{ color: "#b00020" }}>{error}</p>}

      {!loading && !error && projects.length === 0 && (
        <div style={{ border: "1px solid #ccc", borderRadius: 8, padding: "2rem", textAlign: "center" }}>
          <p>Henüz proje eklenmedi.</p>
          <p style={{ fontSize: "0.9rem", color: "#666" }}>
            Qodrion local-first çalışır: kaynak kodunuz bu makineden dışarı çıkmaz.
          </p>
          <Link href="/projects/new">İlk projenizi ekleyin →</Link>
        </div>
      )}

      {!loading && !error && projects.length > 0 && (
        <table style={{ width: "100%", borderCollapse: "collapse" }}>
          <thead>
            <tr style={{ textAlign: "left", borderBottom: "2px solid #333" }}>
              <th style={{ padding: "0.5rem" }}>Ad</th>
              <th style={{ padding: "0.5rem" }}>Domain</th>
              <th style={{ padding: "0.5rem" }}>Kritiklik</th>
              <th style={{ padding: "0.5rem" }}>Tech Stack</th>
            </tr>
          </thead>
          <tbody>
            {projects.map((project) => (
              <tr key={project.id} style={{ borderBottom: "1px solid #eee" }}>
                <td style={{ padding: "0.5rem" }}>{project.name}</td>
                <td style={{ padding: "0.5rem" }}>{project.domain}</td>
                <td style={{ padding: "0.5rem" }}>{project.criticality}</td>
                <td style={{ padding: "0.5rem" }}>
                  {project.techStackJson ? "Hazır" : "İşleniyor..."}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </main>
  );
}
