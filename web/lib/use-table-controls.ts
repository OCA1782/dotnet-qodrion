import { useMemo, useState } from "react";

export type SortDirection = "asc" | "desc";

/**
 * Küçük/orta boy, zaten tamamen client'a yüklenmiş listeler (Users,
 * Policy Rules, Policy Packs, Retention vb.) için genel amaçlı arama +
 * sütun sıralama + sayfalama hook'u. Sunucu tarafında zaten
 * skip/take + filtre uygulanan büyük listeler (Findings, Audit Log, AI
 * Geçmişi) için bu hook yalnızca o anda yüklü sayfanın SIRALANMASI için
 * kullanılır — arama/sayfalama kısmı devre dışı bırakılabilir.
 */
export function useTableControls<T>(
  data: T[],
  options: {
    searchFields?: (item: T) => string[];
    defaultSortKey?: string;
    defaultSortDirection?: SortDirection;
    pageSize?: number;
    getSortValue?: (item: T, key: string) => string | number | null | undefined;
  } = {},
) {
  const { searchFields, defaultSortKey, defaultSortDirection = "asc", pageSize: initialPageSize = 10, getSortValue } = options;

  const [search, setSearch] = useState("");
  const [sortKey, setSortKey] = useState<string | undefined>(defaultSortKey);
  const [sortDirection, setSortDirection] = useState<SortDirection>(defaultSortDirection);
  const [page, setPage] = useState(0);
  const [pageSize, setPageSize] = useState(initialPageSize);

  function toggleSort(key: string) {
    if (sortKey === key) {
      setSortDirection((prev) => (prev === "asc" ? "desc" : "asc"));
    } else {
      setSortKey(key);
      setSortDirection("asc");
    }
    setPage(0);
  }

  function updateSearch(value: string) {
    setSearch(value);
    setPage(0);
  }

  const filtered = useMemo(() => {
    if (!searchFields || !search.trim()) return data;
    const term = search.trim().toLowerCase();
    return data.filter((item) => searchFields(item).some((field) => field?.toLowerCase().includes(term)));
  }, [data, search, searchFields]);

  const sorted = useMemo(() => {
    if (!sortKey || !getSortValue) return filtered;
    const copy = [...filtered];
    copy.sort((a, b) => {
      const va = getSortValue(a, sortKey);
      const vb = getSortValue(b, sortKey);
      if (va == null && vb == null) return 0;
      if (va == null) return 1;
      if (vb == null) return -1;
      const cmp = typeof va === "number" && typeof vb === "number" ? va - vb : String(va).localeCompare(String(vb), "tr");
      return sortDirection === "asc" ? cmp : -cmp;
    });
    return copy;
  }, [filtered, sortKey, sortDirection, getSortValue]);

  const totalPages = Math.max(1, Math.ceil(sorted.length / pageSize));
  const clampedPage = Math.min(page, totalPages - 1);
  const paged = useMemo(
    () => sorted.slice(clampedPage * pageSize, clampedPage * pageSize + pageSize),
    [sorted, clampedPage, pageSize],
  );

  return {
    search,
    setSearch: updateSearch,
    sortKey,
    sortDirection,
    toggleSort,
    page: clampedPage,
    setPage,
    pageSize,
    setPageSize: (size: number) => {
      setPageSize(size);
      setPage(0);
    },
    totalPages,
    totalCount: sorted.length,
    rows: paged,
  };
}
