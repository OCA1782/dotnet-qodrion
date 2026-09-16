"use client";

import { useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import type { PolicyRuleResponse } from "@/lib/api";
import { useActivePolicy, useUpdatePolicyRule } from "@/lib/queries/use-policy";

export function PolicyTab() {
  const policyQuery = useActivePolicy();

  if (policyQuery.isLoading) {
    return <Skeleton className="h-40 w-full" />;
  }

  if (!policyQuery.data?.ok || !policyQuery.data.data) {
    return (
      <Alert variant="destructive">
        <AlertDescription>{policyQuery.data?.message ?? "Policy yüklenemedi."}</AlertDescription>
      </Alert>
    );
  }

  const policy = policyQuery.data.data;

  return (
    <div className="flex flex-col gap-4">
      <p className="text-sm text-muted-foreground">
        Aktif pack: <span className="font-medium text-foreground">{policy.name}</span> (v{policy.version})
      </p>

      <Card>
        <CardContent className="px-0">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Rule ID</TableHead>
                <TableHead>Category</TableHead>
                <TableHead>Severity</TableHead>
                <TableHead>Title</TableHead>
                <TableHead>Durum</TableHead>
                <TableHead className="text-right">Aksiyon</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {policy.rules.map((rule) => (
                <RuleRow key={rule.id} rule={rule} />
              ))}
            </TableBody>
          </Table>
        </CardContent>
      </Card>
    </div>
  );
}

function RuleRow({ rule }: { rule: PolicyRuleResponse }) {
  const updateRule = useUpdatePolicyRule();
  const [disabling, setDisabling] = useState(false);
  const [reason, setReason] = useState("");
  const [error, setError] = useState<string | null>(null);

  async function handleEnable() {
    setError(null);
    const result = await updateRule.mutateAsync({ ruleId: rule.ruleId, isEnabled: true });
    if (!result.ok) {
      setError(result.message ?? "Kural etkinleştirilemedi.");
    }
  }

  async function handleConfirmDisable() {
    setError(null);
    if (!reason.trim()) {
      setError("Devre dışı bırakmak için bir gerekçe gereklidir.");
      return;
    }
    const result = await updateRule.mutateAsync({ ruleId: rule.ruleId, isEnabled: false, reason: reason.trim() });
    if (!result.ok) {
      setError(result.message ?? "Kural devre dışı bırakılamadı.");
      return;
    }
    setDisabling(false);
    setReason("");
  }

  return (
    <TableRow>
      <TableCell className="font-mono text-xs">{rule.ruleId}</TableCell>
      <TableCell>{rule.category}</TableCell>
      <TableCell>{rule.severity}</TableCell>
      <TableCell className="max-w-64 truncate">{rule.title}</TableCell>
      <TableCell>
        <Badge variant={rule.isEnabled ? "outline" : "secondary"}>
          {rule.isEnabled ? "Enabled" : "Disabled"}
        </Badge>
        {!rule.isEnabled && rule.disabledReason && (
          <p className="mt-1 text-xs text-muted-foreground">{rule.disabledReason}</p>
        )}
        {error && <p className="mt-1 text-xs text-destructive">{error}</p>}
      </TableCell>
      <TableCell className="text-right">
        {!disabling ? (
          rule.isEnabled ? (
            <Button size="sm" variant="outline" onClick={() => setDisabling(true)}>
              Disable
            </Button>
          ) : (
            <Button size="sm" variant="outline" onClick={handleEnable} disabled={updateRule.isPending}>
              Enable
            </Button>
          )
        ) : (
          <div className="flex items-center justify-end gap-2">
            <Input
              value={reason}
              onChange={(e) => setReason(e.target.value)}
              placeholder="Gerekçe"
              className="h-8 w-48"
            />
            <Button size="sm" variant="outline" onClick={() => setDisabling(false)}>
              Vazgeç
            </Button>
            <Button size="sm" variant="destructive" onClick={handleConfirmDisable} disabled={updateRule.isPending}>
              Onayla
            </Button>
          </div>
        )}
      </TableCell>
    </TableRow>
  );
}
