"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { listProjects, type ProjectResponse } from "@/lib/api";
import { clearToken } from "@/lib/auth";

export default function ProjectListPage() {
  const router = useRouter();
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [projects, setProjects] = useState<ProjectResponse[]>([]);

  useEffect(() => {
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

  return (
    <div className="mx-auto max-w-4xl">
      <div className="mb-6 flex items-center justify-between">
        <h1 className="text-2xl font-semibold">Projeler</h1>
        <Button asChild>
          <Link href="/projects/new">+ Yeni Proje</Link>
        </Button>
      </div>

      {loading && (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
        </div>
      )}

      {error && (
        <Alert variant="destructive">
          <AlertDescription>{error}</AlertDescription>
        </Alert>
      )}

      {!loading && !error && projects.length === 0 && (
        <Card>
          <CardContent className="flex flex-col items-center gap-2 py-10 text-center">
            <p>Henüz proje eklenmedi.</p>
            <p className="text-sm text-muted-foreground">
              Qodrion local-first çalışır: kaynak kodunuz bu makineden dışarı çıkmaz.
            </p>
            <Button asChild variant="link">
              <Link href="/projects/new">İlk projenizi ekleyin →</Link>
            </Button>
          </CardContent>
        </Card>
      )}

      {!loading && !error && projects.length > 0 && (
        <Card>
          <CardContent className="px-0">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Ad</TableHead>
                  <TableHead>Domain</TableHead>
                  <TableHead>Kritiklik</TableHead>
                  <TableHead>Tech Stack</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {projects.map((project) => (
                  <TableRow key={project.id}>
                    <TableCell className="font-medium">{project.name}</TableCell>
                    <TableCell>{project.domain}</TableCell>
                    <TableCell>{project.criticality}</TableCell>
                    <TableCell>{project.techStackJson ? "Hazır" : "İşleniyor..."}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      )}
    </div>
  );
}
