"use client";

import { useEffect, useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { useGateThresholds, useUpdateGateThresholds } from "@/lib/queries/use-gate-thresholds";

/**
 * QODR-0082 — v6.1 bölüm 8.4 gate eşiklerinin (Pass/Warn/Block) tenant
 * başına düzenlenebilir hâli. Admin dışındaki roller salt okunur görür
 * (backend `PATCH /api/risk/gate-thresholds` zaten Admin-only).
 */
export function GateThresholdSection({ isAdmin }: { isAdmin: boolean }) {
  const query = useGateThresholds();
  const updateMutation = useUpdateGateThresholds();

  const [warnThreshold, setWarnThreshold] = useState("");
  const [blockThreshold, setBlockThreshold] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    if (query.data?.ok && query.data.data) {
      setWarnThreshold(String(query.data.data.warnThreshold));
      setBlockThreshold(String(query.data.data.blockThreshold));
    }
  }, [query.data]);

  if (query.isLoading) {
    return <Skeleton className="h-32 w-full" />;
  }

  if (!query.data?.ok || !query.data.data) {
    return (
      <Alert variant="destructive">
        <AlertDescription>{query.data?.message ?? "Gate eşikleri yüklenemedi."}</AlertDescription>
      </Alert>
    );
  }

  async function handleSave() {
    setError(null);
    setSaved(false);

    const warn = Number(warnThreshold);
    const block = Number(blockThreshold);
    if (!Number.isInteger(warn) || !Number.isInteger(block)) {
      setError("Eşikler tam sayı olmalıdır.");
      return;
    }

    const result = await updateMutation.mutateAsync({ warnThreshold: warn, blockThreshold: block });
    if (!result.ok) {
      setError(result.message ?? "Eşikler güncellenemedi.");
      return;
    }
    setSaved(true);
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle className="text-base">Gate Eşikleri</CardTitle>
      </CardHeader>
      <CardContent className="flex flex-col gap-4">
        <p className="text-sm text-muted-foreground">
          Risk skoru bu eşiklerin üzerine çıktığında scan sonucu Warn/Block olarak işaretlenir. Critical + Security
          bulgusu varsa, eşiklerden bağımsız olarak her zaman Block uygulanır.
        </p>

        <div className="flex flex-wrap items-end gap-4">
          <div className="flex flex-col gap-1">
            <label htmlFor="warn-threshold" className="text-xs font-medium text-muted-foreground">
              Warn eşiği
            </label>
            <Input
              id="warn-threshold"
              type="number"
              min={0}
              max={100}
              value={warnThreshold}
              onChange={(e) => setWarnThreshold(e.target.value)}
              disabled={!isAdmin}
              className="h-9 w-24"
            />
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor="block-threshold" className="text-xs font-medium text-muted-foreground">
              Block eşiği
            </label>
            <Input
              id="block-threshold"
              type="number"
              min={0}
              max={100}
              value={blockThreshold}
              onChange={(e) => setBlockThreshold(e.target.value)}
              disabled={!isAdmin}
              className="h-9 w-24"
            />
          </div>
          {isAdmin && (
            <Button size="sm" onClick={handleSave} disabled={updateMutation.isPending}>
              Kaydet
            </Button>
          )}
        </div>

        {!isAdmin && <p className="text-xs text-muted-foreground">Bu değerleri yalnızca Admin düzenleyebilir.</p>}
        {error && (
          <Alert variant="destructive">
            <AlertDescription>{error}</AlertDescription>
          </Alert>
        )}
        {saved && <p className="text-xs text-emerald-600 dark:text-emerald-400">Eşikler güncellendi.</p>}
      </CardContent>
    </Card>
  );
}
