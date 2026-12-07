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
  const [notice, setNotice] = useState<string | null>(null);
  const createReport = useCreateReport(scanId);

  async function handleGenerate() {
    setError(null);
    setNotice(null);
    const result = await createReport.mutateAsync(format);
    if (!result.ok) {
      setError(result.message ?? "Rapor oluşturulamadı.");
      return;
    }
    setNotice(`${FORMAT_OPTIONS.find((o) => o.value === format)?.label ?? format} rapor talebi alındı; aşağıdaki listede hazırlanıyor. İsterseniz başka bir talep daha verebilirsiniz.`);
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
      {notice && (
        <p role="status" className="text-xs text-success">
          ✓ {notice}
        </p>
      )}
      {error && (
        <Alert variant="destructive">
          <AlertDescription>{error}</AlertDescription>
        </Alert>
      )}
    </div>
  );
}
