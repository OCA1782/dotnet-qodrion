"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { ChevronLeft } from "lucide-react";

/**
 * İlgili üst ekrana dönüş bağlantısı. `href` verilirse doğrudan o
 * rotaya gider (ilişki net olduğunda, ör. Bulgular → Scan Sonucu);
 * verilmezse `router.back()` ile tarayıcı geçmişinde geri gider
 * (ör. Kılavuz — birden fazla ekrandan erişilebildiği için tek bir
 * sabit üst ekranı yok).
 */
export function BackLink({ href, label }: { href?: string; label: string }) {
  const router = useRouter();
  const className =
    "mb-4 inline-flex w-fit items-center gap-1 text-sm text-muted-foreground transition-colors hover:text-foreground";

  if (!href) {
    return (
      <button type="button" onClick={() => router.back()} className={className}>
        <ChevronLeft className="size-4" />
        {label}
      </button>
    );
  }

  return (
    <Link href={href} className={className}>
      <ChevronLeft className="size-4" />
      {label}
    </Link>
  );
}
