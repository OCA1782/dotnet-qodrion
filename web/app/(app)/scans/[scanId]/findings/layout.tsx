"use client";

import { use, type ReactNode } from "react";

import { WorkflowGate } from "@/components/workflow-gate";

/** Adım 4 (Bulgular) — Adım 3 (Risk skorunu oku) onaylanmadan açılmaz. */
export default function FindingsLayout({ children, params }: { children: ReactNode; params: Promise<{ scanId: string }> }) {
  const { scanId } = use(params);
  return (
    <WorkflowGate scanId={scanId} step={4} requires={[3]}>
      {children}
    </WorkflowGate>
  );
}
