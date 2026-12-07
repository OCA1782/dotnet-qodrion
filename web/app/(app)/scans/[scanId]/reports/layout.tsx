"use client";

import { use, type ReactNode } from "react";

import { WorkflowGate } from "@/components/workflow-gate";

/** Adım 6 (Rapor) — Adım 3 ve 4 onaylanmadan açılmaz. */
export default function ReportsLayout({ children, params }: { children: ReactNode; params: Promise<{ scanId: string }> }) {
  const { scanId } = use(params);
  return (
    <WorkflowGate scanId={scanId} step={6} requires={[3, 4]}>
      {children}
    </WorkflowGate>
  );
}
