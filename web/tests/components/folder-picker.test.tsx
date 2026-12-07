import { act, fireEvent, render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";

import { FolderPicker } from "@/components/folder-picker";
import type { FolderListing } from "@/lib/api";

const browseFolders = vi.fn();
vi.mock("@/lib/api", () => ({ browseFolders: (...args: unknown[]) => browseFolders(...args) }));

const rootList: FolderListing = {
  current: "",
  parent: null,
  isRootList: true,
  truncated: false,
  directories: [
    { name: "D:\\", path: "D:\\", looksLikeProject: false },
    { name: "C:\\", path: "C:\\", looksLikeProject: false },
  ],
};
const inD: FolderListing = {
  current: "D:\\",
  parent: "",
  isRootList: false,
  truncated: false,
  directories: [{ name: "Proje1", path: "D:\\Proje1", looksLikeProject: true }],
};

async function openPicker(onSelect = vi.fn()) {
  await act(async () => {
    render(<FolderPicker open onOpenChange={() => {}} onSelect={onSelect} />);
  });
  return onSelect;
}

describe("QODR-0182: FolderPicker (dosya gezgini davranışı)", () => {
  beforeEach(() => {
    browseFolders.mockReset();
    browseFolders.mockImplementation(async (path?: string) => ({
      ok: true,
      status: 200,
      data: path === "D:\\" ? inD : rootList,
    }));
  });

  it("kök listesinde hiçbir şey seçilmeden 'Seç' kapalıdır", async () => {
    await openPicker();
    expect(screen.getByRole("button", { name: "Seç" })).toBeDisabled();
  });

  it("tek tık seçer (girmez), 'Seç' seçilen yolu verir", async () => {
    const onSelect = await openPicker();

    fireEvent.click(screen.getByRole("button", { name: /D:\\/ }));
    expect(browseFolders).toHaveBeenCalledTimes(1); // yalnızca ilk açılış; tek tık gezinmez
    expect(screen.getByText("Seçilecek: D:\\")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Seç" }));
    expect(onSelect).toHaveBeenCalledWith("D:\\");
  });

  it("çift tık klasöre girer; hiçbir şey vurgulanmamışken 'Seç' bulunulan klasörü verir", async () => {
    const onSelect = await openPicker();

    await act(async () => {
      fireEvent.doubleClick(screen.getByRole("button", { name: /D:\\/ }));
    });
    expect(browseFolders).toHaveBeenLastCalledWith("D:\\");
    expect(screen.getByRole("button", { name: /Proje1/ })).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Seç" }));
    expect(onSelect).toHaveBeenCalledWith("D:\\");
  });

  it("adres çubuğuna yazılan yola gider", async () => {
    await openPicker();

    await act(async () => {
      fireEvent.change(screen.getByLabelText("Adres"), { target: { value: "D:\\" } });
      fireEvent.submit(screen.getByLabelText("Adres").closest("form")!);
    });
    expect(browseFolders).toHaveBeenLastCalledWith("D:\\");
  });
});
