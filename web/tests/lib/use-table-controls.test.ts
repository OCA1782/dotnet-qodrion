import { act, renderHook } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { useTableControls } from "@/lib/use-table-controls";

type Row = { name: string; age: number | null };
const rows: Row[] = [
  { name: "Charlie", age: 30 },
  { name: "alice", age: 25 },
  { name: "Bob", age: 35 },
  { name: "dave", age: null },
];
const getSortValue = (r: Row, key: string) => (key === "age" ? r.age : r.name);

describe("useTableControls", () => {
  it("returns all rows by default and paginates by pageSize", () => {
    const { result } = renderHook(() => useTableControls(rows, { pageSize: 3 }));
    expect(result.current.totalCount).toBe(4);
    expect(result.current.rows).toHaveLength(3);
    expect(result.current.totalPages).toBe(2);

    act(() => result.current.setPage(1));
    expect(result.current.rows).toHaveLength(1);
    expect(result.current.page).toBe(1);
  });

  it("clamps an out-of-range page to the last page", () => {
    const { result } = renderHook(() => useTableControls(rows, { pageSize: 3 }));
    act(() => result.current.setPage(99));
    expect(result.current.page).toBe(1);
  });

  it("filters by search fields (case-insensitive), ignores blank search, and resets to first page", () => {
    const { result } = renderHook(() =>
      useTableControls(rows, { searchFields: (r) => [r.name], pageSize: 2 }),
    );
    act(() => result.current.setPage(1));
    act(() => result.current.setSearch("AL"));
    expect(result.current.rows.map((r) => r.name)).toEqual(["alice"]);
    expect(result.current.page).toBe(0);

    act(() => result.current.setSearch("   "));
    expect(result.current.totalCount).toBe(4);
  });

  it("sorts ascending, toggles to descending, and switches to a new key ascending", () => {
    const { result } = renderHook(() => useTableControls(rows, { pageSize: 10, getSortValue }));
    act(() => result.current.toggleSort("age"));
    expect(result.current.sortKey).toBe("age");
    expect(result.current.sortDirection).toBe("asc");
    expect(result.current.rows.map((r) => r.age)).toEqual([25, 30, 35, null]);

    act(() => result.current.toggleSort("age"));
    expect(result.current.sortDirection).toBe("desc");
    expect(result.current.rows.map((r) => r.age)).toEqual([35, 30, 25, null]);

    act(() => result.current.toggleSort("name"));
    expect(result.current.sortKey).toBe("name");
    expect(result.current.sortDirection).toBe("asc");
    expect(result.current.rows[0].name).toBe("alice");
  });

  it("keeps null values last and tolerates all-null columns", () => {
    const data = [{ v: null as number | null }, { v: null as number | null }];
    const { result } = renderHook(() =>
      useTableControls(data, { defaultSortKey: "v", getSortValue: (item) => item.v }),
    );
    expect(result.current.rows).toHaveLength(2);
  });

  it("changing the page size resets to the first page", () => {
    const { result } = renderHook(() => useTableControls(rows, { pageSize: 1 }));
    act(() => result.current.setPage(2));
    act(() => result.current.setPageSize(2));
    expect(result.current.page).toBe(0);
    expect(result.current.rows).toHaveLength(2);
  });

  it("does not sort when no getSortValue is given", () => {
    const { result } = renderHook(() => useTableControls(rows, { defaultSortKey: "name" }));
    expect(result.current.rows.map((r) => r.name)).toEqual(["Charlie", "alice", "Bob", "dave"]);
  });
});
