"use client";

import type { AiModelOption } from "@/lib/api";

/** Fiyat/performans sınıfı → rozet rengi (hepsi ayrışık; Premium bordo). Tailwind sınıfları sabit yazılmalıdır. */
const TIER_BADGE_CLASS: Record<string, string> = {
  Economy: "bg-emerald-100 text-emerald-900 dark:bg-emerald-950 dark:text-emerald-200",
  Balanced: "bg-sky-100 text-sky-900 dark:bg-sky-950 dark:text-sky-200",
  Performance: "bg-amber-100 text-amber-900 dark:bg-amber-950 dark:text-amber-200",
  Premium: "bg-[#6b0f2a] text-white",
  Unknown: "bg-muted text-muted-foreground",
};

const PRICING_LINKS = [
  { label: "OpenAI fiyatları", href: "https://openai.com/api/pricing/" },
  { label: "Anthropic fiyatları", href: "https://www.anthropic.com/pricing" },
];

/**
 * Sağlayıcının "hesabınızdaki modeller" listesi: her satırda fiyat/performans etiketi ve kısa yorum vardır.
 * Satıra tıklamak Model alanını doldurur (manuel giriş de her zaman mümkündür).
 */
export function AiModelPicker({
  models,
  selected,
  onSelect,
}: {
  models: AiModelOption[];
  selected: string;
  onSelect: (id: string) => void;
}) {
  return (
    <div className="flex flex-col gap-2 rounded-lg border bg-muted/20 p-3" aria-label="Hesabınızdaki modeller">
      <p className="text-xs text-muted-foreground">
        Bir modele tıklayarak seçin. Etiket ve yorumlar model adı ailesine göre <strong>genel bir değerlendirmedir</strong>;
        sağlayıcı API&apos;leri fiyat döndürmediği için güncel fiyatlara kendi sayfalarından bakın:{" "}
        {PRICING_LINKS.map((link, index) => (
          <span key={link.href}>
            {index > 0 && " · "}
            <a href={link.href} target="_blank" rel="noopener noreferrer" className="underline">
              {link.label}
            </a>
          </span>
        ))}
        . Liste ucuzdan pahalıya sıralıdır.
      </p>
      <ul className="flex max-h-80 flex-col gap-1.5 overflow-y-auto" role="listbox" aria-label="Model seçenekleri">
        {models.map((model) => {
          const isSelected = model.id === selected;
          return (
            <li key={model.id} role="option" aria-selected={isSelected}>
              <button
                type="button"
                onClick={() => onSelect(model.id)}
                className={`flex w-full flex-col gap-1 rounded-md border p-2.5 text-left text-sm transition-colors hover:bg-accent ${
                  isSelected ? "border-primary bg-accent ring-1 ring-primary" : "bg-background"
                }`}
              >
                <span className="flex flex-wrap items-center gap-2">
                  <span className="font-mono text-xs font-semibold">{model.id}</span>
                  <span
                    className={`rounded-full px-2 py-0.5 text-[11px] font-medium ${TIER_BADGE_CLASS[model.tier] ?? TIER_BADGE_CLASS.Unknown}`}
                  >
                    {model.tierLabel}
                  </span>
                  {model.recommended && (
                    <span className="rounded-full bg-primary px-2 py-0.5 text-[11px] font-medium text-primary-foreground">
                      Önerilen
                    </span>
                  )}
                  {isSelected && <span className="text-[11px] text-primary">Seçili</span>}
                </span>
                {model.displayName && <span className="text-xs text-muted-foreground">{model.displayName}</span>}
                <span className="text-xs text-muted-foreground">{model.comment}</span>
              </button>
            </li>
          );
        })}
      </ul>
    </div>
  );
}
