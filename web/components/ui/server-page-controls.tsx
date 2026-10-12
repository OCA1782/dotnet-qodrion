"use client";

import { Button } from "@/components/ui/button";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";

const PAGE_SIZE_OPTIONS = [10, 25, 50, 100];

/**
 * Sunucu tarafında skip/take ile sayfalanan, toplam kayıt sayısını
 * DÖNDÜRMEYEN listeler (Audit Log, AI Geçmişi) için sayfa boyutu
 * seçici + Önceki/Sonraki. `TablePagination`'dan farkı: totalCount
 * bilinmediği için "Sayfa X/Y" yerine yalnızca mevcut sayfa numarası
 * ve bu sayfadaki kayıt sayısı gösterilir.
 */
export function ServerPageControls({
  skip,
  pageSize,
  rowCount,
  onSkipChange,
  onPageSizeChange,
  itemLabel = "kayıt",
}: {
  skip: number;
  pageSize: number;
  rowCount: number;
  onSkipChange: (skip: number) => void;
  onPageSizeChange: (size: number) => void;
  itemLabel?: string;
}) {
  const page = Math.floor(skip / pageSize);

  return (
    <div className="mt-4 flex flex-wrap items-center justify-between gap-3 text-sm text-muted-foreground">
      <div className="flex items-center gap-2">
        <span>Sayfa başı</span>
        <Select
          value={String(pageSize)}
          onValueChange={(v) => {
            onPageSizeChange(Number(v));
            onSkipChange(0);
          }}
        >
          <SelectTrigger className="h-8 w-[76px]" size="sm">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {PAGE_SIZE_OPTIONS.map((size) => (
              <SelectItem key={size} value={String(size)}>
                {size}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <span>
          · Bu sayfada {rowCount} {itemLabel}
        </span>
      </div>

      <div className="flex items-center gap-2">
        <span>Sayfa {page + 1}</span>
        <Button
          type="button"
          variant="outline"
          size="sm"
          disabled={skip === 0}
          onClick={() => onSkipChange(Math.max(0, skip - pageSize))}
        >
          Önceki
        </Button>
        <Button
          type="button"
          variant="outline"
          size="sm"
          disabled={rowCount < pageSize}
          onClick={() => onSkipChange(skip + pageSize)}
        >
          Sonraki
        </Button>
      </div>
    </div>
  );
}
