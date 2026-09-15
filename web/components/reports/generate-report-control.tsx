"use client";

import { useState } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useCreateReport } from "@/lib/queries/use-reports";

const FORMAT_OPTIONS = [
  { value: "Markdown", label: "Markdown" },
  { value: "Docx", label: "DOCX" },
  { value: "Pdf", label: "PDF" },
];

export function GenerateReportControl({ scanId }: { scanId: string }) {
  const [format, setFormat] = useState("Markdown");
  const [error, setError] = useState<string | null>(null);
  const createReport = useCreateReport(scanId);

  async function handleGenerate() {
    setError(null);
    const result = await createReport.mutateAsync(format);
    if (!result.ok) {
      setError(result.message ?? "Rapor oluşturulamadı.");
    }
  }

  return (
    <div className="flex flex-col gap-2">
      <div className="flex items-center gap-2">
        <Select value={format} onValueChange={setFormat}>
          <SelectTrigger className="w-32">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {FORMAT_OPTIONS.map((option) => (
              <SelectItem key={option.value} value={option.value}>
                {option.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <Button size="sm" onClick={handleGenerate} disabled={createReport.isPending}>
          {createReport.isPending ? "Oluşturuluyor..." : "Rapor Oluştur"}
        </Button>
      </div>
      {error && (
        <Alert variant="destructive">
          <AlertDescription>{error}</AlertDescription>
        </Alert>
      )}
    </div>
  );
}
