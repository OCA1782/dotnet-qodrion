"use client";

import { use, useState } from "react";
import { useSearchParams } from "next/navigation";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { FindingDetailDialog } from "@/components/findings/finding-detail-dialog";
import { LifecycleStatusBadge, SeverityBadge } from "@/components/findings/severity-badge";
import { useScanFindings } from "@/lib/queries/use-findings";

const SEVERITY_OPTIONS = ["Low", "Medium", "High", "Critical"];
const CATEGORY_OPTIONS = [
  "Architecture",
  "Security",
  "ConfigDependency",
  "Maintainability",
  "Test",
  "DockerCi",
  "Legacy",
];
const STATUS_OPTIONS = [
  "Open",
  "InReview",
  "AcceptedRisk",
  "Suppressed",
  "Fixed",
  "Reopened",
  "FalsePositive",
];

const PAGE_SIZE = 50;
const ALL = "all";

export default function FindingListPage({ params }: { params: Promise<{ scanId: string }> }) {
  const { scanId } = use(params);
  const searchParams = useSearchParams();

  const [severity, setSeverity] = useState(searchParams.get("severity") ?? ALL);
  const [category, setCategory] = useState(ALL);
  const [status, setStatus] = useState(ALL);
  const [skip, setSkip] = useState(0);
  const [selectedFindingId, setSelectedFindingId] = useState<string | null>(null);

  const findingsQuery = useScanFindings(scanId, {
    severity: severity === ALL ? undefined : severity,
    category: category === ALL ? undefined : category,
    status: status === ALL ? undefined : status,
    skip,
    take: PAGE_SIZE,
  });

  function handleFilterChange(setter: (value: string) => void, value: string) {
    setter(value);
    setSkip(0);
  }

  const findings = findingsQuery.data?.ok ? (findingsQuery.data.data ?? []) : [];

  return (
    <div className="mx-auto max-w-5xl">
      <h1 className="mb-6 text-2xl font-semibold">Bulgular</h1>

      <div className="mb-4 flex flex-wrap gap-3">
        <FilterSelect
          label="Severity"
          value={severity}
          onChange={(v) => handleFilterChange(setSeverity, v)}
          options={SEVERITY_OPTIONS}
        />
        <FilterSelect
          label="Category"
          value={category}
          onChange={(v) => handleFilterChange(setCategory, v)}
          options={CATEGORY_OPTIONS}
        />
        <FilterSelect
          label="Status"
          value={status}
          onChange={(v) => handleFilterChange(setStatus, v)}
          options={STATUS_OPTIONS}
        />
      </div>

      {findingsQuery.isLoading && (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
        </div>
      )}

      {findingsQuery.data && !findingsQuery.data.ok && (
        <Alert variant="destructive">
          <AlertDescription>{findingsQuery.data.message ?? "Bulgular yüklenemedi."}</AlertDescription>
        </Alert>
      )}

      {!findingsQuery.isLoading && findingsQuery.data?.ok && findings.length === 0 && (
        <Card>
          <CardContent className="py-10 text-center text-sm text-muted-foreground">
            Filtreyle eşleşen bulgu yok.
          </CardContent>
        </Card>
      )}

      {!findingsQuery.isLoading && findingsQuery.data?.ok && findings.length > 0 && (
        <Card>
          <CardContent className="px-0">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Rule</TableHead>
                  <TableHead>Title</TableHead>
                  <TableHead>Category</TableHead>
                  <TableHead>Severity</TableHead>
                  <TableHead>Confidence</TableHead>
                  <TableHead>Status</TableHead>
                  <TableHead>File</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {findings.map((finding) => (
                  <TableRow
                    key={finding.id}
                    className="cursor-pointer"
                    onClick={() => setSelectedFindingId(finding.id)}
                  >
                    <TableCell className="font-mono text-xs">{finding.ruleId}</TableCell>
                    <TableCell className="font-medium">{finding.title}</TableCell>
                    <TableCell>{finding.category}</TableCell>
                    <TableCell>
                      <SeverityBadge severity={finding.severity} />
                    </TableCell>
                    <TableCell>{finding.confidence}</TableCell>
                    <TableCell>
                      <LifecycleStatusBadge status={finding.lifecycleStatus} />
                    </TableCell>
                    <TableCell className="max-w-64 truncate text-xs text-muted-foreground">
                      {finding.filePath}
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      )}

      <div className="mt-4 flex justify-end gap-2">
        <Button variant="outline" size="sm" disabled={skip === 0} onClick={() => setSkip(Math.max(0, skip - PAGE_SIZE))}>
          Önceki
        </Button>
        <Button
          variant="outline"
          size="sm"
          disabled={findings.length < PAGE_SIZE}
          onClick={() => setSkip(skip + PAGE_SIZE)}
        >
          Sonraki
        </Button>
      </div>

      <FindingDetailDialog
        findingId={selectedFindingId}
        scanId={scanId}
        onOpenChange={(open) => !open && setSelectedFindingId(null)}
      />
    </div>
  );
}

function FilterSelect({
  label,
  value,
  onChange,
  options,
}: {
  label: string;
  value: string;
  onChange: (value: string) => void;
  options: string[];
}) {
  return (
    <Select value={value} onValueChange={onChange}>
      <SelectTrigger className="w-40">
        <SelectValue placeholder={label} />
      </SelectTrigger>
      <SelectContent>
        <SelectItem value={ALL}>Tümü ({label})</SelectItem>
        {options.map((option) => (
          <SelectItem key={option} value={option}>
            {option}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  );
}
