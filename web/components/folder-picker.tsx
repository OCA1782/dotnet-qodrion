"use client";

import { useCallback, useEffect, useState } from "react";
import { ArrowUpIcon, CornerDownLeftIcon, FolderIcon, FolderOpenIcon, HardDriveIcon } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { browseFolders, type FolderListing } from "@/lib/api";
import { cn } from "@/lib/utils";

type Props = {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** Formda o an yazılı yol: geçerli ve tarama kökleri altındaysa gezgin oradan açılır. */
  initialPath?: string;
  onSelect: (path: string) => void;
};

/**
 * Dosya gezgini benzeri klasör seçici. Tarayıcılar gerçek klasör yolunu vermez; bu yüzden klasörler Api
 * üzerinden, yalnızca tanımlı tarama kökleri (QODRION_SCAN_ROOT, _2.._4) altında listelenir ve seçilen HOST
 * yolu forma yazılır. Tek tık = seç (vurgula), çift tık/Enter = klasöre gir, adres çubuğuna yol yazılabilir.
 */
export function FolderPicker({ open, onOpenChange, initialPath, onSelect }: Props) {
  const [listing, setListing] = useState<FolderListing | null>(null);
  const [selected, setSelected] = useState<string | null>(null);
  const [address, setAddress] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async (path?: string) => {
    setLoading(true);
    setError(null);
    const result = await browseFolders(path);
    setLoading(false);
    if (result.ok && result.data) {
      setListing(result.data);
      setSelected(null);
      setAddress(result.data.isRootList ? "" : result.data.current);
      return true;
    }
    if (result.status === 401) {
      setError("Oturumunuzun süresi dolmuş. Lütfen yeniden giriş yapın (sayfayı yenileyince giriş ekranına yönlendirilirsiniz).");
    } else {
      setError(result.message ?? `Klasörler listelenemedi (HTTP ${result.status}).`);
    }
    return false;
  }, []);

  useEffect(() => {
    if (!open) return;
    void (async () => {
      // Yazılı yol geçersiz/kök dışıysa sessizce kökten başla.
      if (initialPath?.trim() && (await load(initialPath.trim()))) return;
      await load();
    })();
    // eslint-disable-next-line react-hooks/exhaustive-deps -- yalnızca pencere açılırken
  }, [open]);

  // Seçilecek yol: vurgulanan klasör, yoksa içinde bulunulan klasör (kök listesinde seçim yok).
  const target = selected ?? (listing && !listing.isRootList ? listing.current : null);

  function choose(path: string) {
    onSelect(path);
    onOpenChange(false);
  }

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="grid-cols-[minmax(0,1fr)] sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>Klasör seç</DialogTitle>
          <DialogDescription>
            Bir klasöre tıklayarak seçin, içine girmek için çift tıklayın. Yalnızca tanımlı tarama kökleri
            gösterilir (ek kök için .env: QODRION_SCAN_ROOT_2..4).
          </DialogDescription>
        </DialogHeader>

        <form
          className="flex min-w-0 items-center gap-2"
          onSubmit={(e) => {
            e.preventDefault();
            void load(address.trim() || undefined);
          }}
        >
          <Button
            type="button"
            variant="outline"
            size="sm"
            disabled={loading || !listing || listing.parent === null}
            onClick={() => listing && listing.parent !== null && void load(listing.parent || undefined)}
            aria-label="Üst klasör"
          >
            <ArrowUpIcon className="size-4" />
          </Button>
          <Input
            value={address}
            onChange={(e) => setAddress(e.target.value)}
            placeholder="Tarama kökleri — bir yol yazıp Enter'a basın"
            aria-label="Adres"
            className="min-w-0 flex-1 font-mono text-xs"
          />
          <Button type="submit" variant="outline" size="sm" disabled={loading} aria-label="Git">
            <CornerDownLeftIcon className="size-4" />
          </Button>
        </form>

        {error && (
          <Alert variant="destructive">
            <AlertDescription>{error}</AlertDescription>
          </Alert>
        )}

        {listing && (
          <div className="flex min-w-0 flex-col gap-1">
            <ul
              className="max-h-80 min-h-40 overflow-y-auto rounded-md border"
              role="listbox"
              aria-label={listing.isRootList ? "Tarama kökleri" : "Alt klasörler"}
            >
              {listing.directories.length === 0 && (
                <li className="text-muted-foreground px-3 py-2 text-sm">Alt klasör yok.</li>
              )}
              {listing.directories.map((dir) => {
                const isSelected = selected === dir.path;
                const Icon = listing.isRootList ? HardDriveIcon : dir.looksLikeProject ? FolderOpenIcon : FolderIcon;
                return (
                  <li key={dir.path} role="option" aria-selected={isSelected}>
                    <button
                      type="button"
                      className={cn(
                        "flex w-full items-center gap-2 px-3 py-1.5 text-left text-sm outline-none",
                        isSelected ? "bg-primary/15 text-foreground" : "hover:bg-muted focus-visible:bg-muted",
                      )}
                      onClick={() => setSelected(dir.path)}
                      onDoubleClick={() => void load(dir.path)}
                      onKeyDown={(e) => {
                        if (e.key === "Enter") {
                          e.preventDefault();
                          void load(dir.path);
                        }
                      }}
                      title={dir.path}
                    >
                      <Icon
                        className={cn("size-4 shrink-0", dir.looksLikeProject ? "text-blue-600" : "text-muted-foreground")}
                      />
                      <span className="min-w-0 flex-1 truncate">{dir.name}</span>
                      {dir.looksLikeProject && <span className="text-xs text-blue-600">proje</span>}
                    </button>
                  </li>
                );
              })}
            </ul>
            {listing.truncated && <p className="text-muted-foreground text-xs">İlk 500 klasör gösteriliyor.</p>}
          </div>
        )}

        <div className="flex min-w-0 items-center justify-between gap-3">
          <p className="text-muted-foreground min-w-0 flex-1 truncate text-xs" title={target ?? undefined}>
            {target ? `Seçilecek: ${target}` : "Bir klasör seçin"}
          </p>
          <div className="flex shrink-0 gap-2">
            <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
              Vazgeç
            </Button>
            <Button type="button" disabled={!target} onClick={() => target && choose(target)}>
              Seç
            </Button>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
