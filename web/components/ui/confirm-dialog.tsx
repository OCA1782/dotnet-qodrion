"use client";

import { AlertTriangle } from "lucide-react";
import { useCallback, useRef, useState } from "react";

import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogTitle } from "@/components/ui/dialog";

export type ConfirmOptions = {
  title: string;
  description: string;
  confirmLabel?: string;
  cancelLabel?: string;
  /** Geri alınamayan işlemler için kırmızı onay düğmesi ve uyarı simgesi. */
  destructive?: boolean;
};

/** Tarayıcının yerel `window.confirm` penceresi yerine geçen, uygulama tasarımına uygun onay penceresi. */
export function ConfirmDialog({
  open,
  options,
  onResult,
}: {
  open: boolean;
  options: ConfirmOptions | null;
  onResult: (confirmed: boolean) => void;
}) {
  const destructive = options?.destructive ?? true;
  return (
    <Dialog open={open} onOpenChange={(next) => !next && onResult(false)}>
      <DialogContent showCloseButton={false} className="sm:max-w-md">
        <div className="flex gap-4">
          <div
            className={`flex size-10 shrink-0 items-center justify-center rounded-full ${
              destructive ? "bg-destructive/10 text-destructive" : "bg-primary/10 text-primary"
            }`}
          >
            <AlertTriangle className="size-5" />
          </div>
          <div className="flex flex-col gap-1.5">
            <DialogTitle>{options?.title}</DialogTitle>
            <DialogDescription>{options?.description}</DialogDescription>
          </div>
        </div>
        <DialogFooter>
          <Button variant="outline" onClick={() => onResult(false)}>
            {options?.cancelLabel ?? "Vazgeç"}
          </Button>
          <Button variant={destructive ? "destructive" : "default"} onClick={() => onResult(true)}>
            {options?.confirmLabel ?? "Evet, devam et"}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

/**
 * `const { confirm, confirmDialog } = useConfirm();` — `if (!(await confirm({...}))) return;` şeklinde kullanılır;
 * dönen `confirmDialog` öğesi bileşenin çıktısında bir yere yerleştirilmelidir.
 */
export function useConfirm() {
  const [options, setOptions] = useState<ConfirmOptions | null>(null);
  const resolver = useRef<((value: boolean) => void) | null>(null);

  const confirm = useCallback(
    (next: ConfirmOptions) =>
      new Promise<boolean>((resolve) => {
        resolver.current = resolve;
        setOptions(next);
      }),
    [],
  );

  const onResult = useCallback((confirmed: boolean) => {
    resolver.current?.(confirmed);
    resolver.current = null;
    setOptions(null);
  }, []);

  const confirmDialog = <ConfirmDialog open={options !== null} options={options} onResult={onResult} />;
  return { confirm, confirmDialog };
}
