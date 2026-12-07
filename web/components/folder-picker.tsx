"use client";

import { useCallback, useEffect, useState } from "react";
import { ArrowUpIcon, FolderIcon, FolderOpenIcon } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { browseFolders, type FolderListing } from "@/lib/api";

type Props = {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** Formda o an yazılı yol: geçerli ve tarama kökü altındaysa gezgin oradan açılır. */
  initialPath?: string;
  onSelect: (path: string) => void;
};

/**
 * Tarayıcılar güvenlik gereği gerçek klasör yolunu vermez; bu yüzden klasörler Api üzerinden,
 * yalnızca tarama kökü (QODRION_SCAN_ROOT) altında listelenir ve seçilen HOST yolu forma yazılır.
 */
export function FolderPicker({ open, onOpenChange, initialPath, onSelect }: Props) {
  const [listing, setListing] = useState<FolderListing | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async (path?: string) => {
    setLoading(true);
    setError(null);
    const result = await browseFolders(path);
    setLoading(false);
    if (result.ok && result.data) {
      setListing(result.data);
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

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="grid-cols-[minmax(0,1fr)] sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>Klasör seç</DialogTitle>
          <DialogDescription>
            Yalnızca tanımlı tarama kökleri altındaki klasörler gösterilir (ek kök için .env: QODRION_SCAN_ROOT_2..4). Bir klasöre girmek için üzerine tıklayın,
            taranacak klasörde &quot;Bu klasörü seç&quot;e basın.
          </DialogDescription>
        </DialogHeader>

        {error && (
          <Alert variant="destructive">
            <AlertDescription>{error}</AlertDescription>
          </Alert>
        )}

        {listing && (
          <div className="flex min-w-0 flex-col gap-2">
            <div className="flex min-w-0 items-center gap-2">
              <Button
                type="button"
                variant="outline"
                size="sm"
                disabled={loading || listing.parent === null}
                onClick={() => listing.parent !== null && void load(listing.parent || undefined)}
                aria-label="Üst klasör"
              >
                <ArrowUpIcon className="size-4" />
              </Button>
              <code
                className="bg-muted block min-w-0 flex-1 truncate rounded px-2 py-1 text-xs"
                title={listing.current}
              >
                {listing.isRootList ? "Tarama kökleri" : listing.current}
              </code>
            </div>

            <ul className="max-h-72 overflow-y-auto rounded-md border" aria-label="Alt klasörler">
              {listing.directories.length === 0 && (
                <li className="text-muted-foreground px-3 py-2 text-sm">Alt klasör yok.</li>
              )}
              {listing.directories.map((dir) => (
                <li key={dir.path}>
                  <button
                    type="button"
                    className="hover:bg-muted flex w-full items-center gap-2 px-3 py-1.5 text-left text-sm"
                    onClick={() => void load(dir.path)}
                    onDoubleClick={() => {
                      onSelect(dir.path);
                      onOpenChange(false);
                    }}
                    title="Girmek için tıklayın, doğrudan seçmek için çift tıklayın"
                  >
                    {dir.looksLikeProject ? (
                      <FolderOpenIcon className="size-4 shrink-0 text-blue-600" />
                    ) : (
                      <FolderIcon className="text-muted-foreground size-4 shrink-0" />
                    )}
                    <span className="min-w-0 flex-1 truncate">{dir.name}</span>
                    {dir.looksLikeProject && <span className="text-xs text-blue-600">proje</span>}
                  </button>
                </li>
              ))}
            </ul>
            {listing.truncated && (
              <p className="text-muted-foreground text-xs">İlk 500 klasör gösteriliyor.</p>
            )}
          </div>
        )}

        <div className="flex justify-end gap-2">
          <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
            Vazgeç
          </Button>
          <Button
            type="button"
            disabled={!listing || listing.isRootList}
            onClick={() => {
              if (!listing) return;
              onSelect(listing.current);
              onOpenChange(false);
            }}
          >
            Bu klasörü seç
          </Button>
        </div>
      </DialogContent>
    </Dialog>
  );
}
