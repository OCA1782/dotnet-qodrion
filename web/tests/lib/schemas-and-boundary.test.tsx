import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";

import RootError from "@/app/error";
import AppError from "@/app/(app)/error";
import { getMe, listProjects, listProjectScans, login } from "@/lib/api";
import { installApi } from "../helpers/harness";
import { project, scan } from "../helpers/fixtures";

describe("apiFetch response validation (QODR-0163)", () => {
  it("passes contract-conformant bodies through unchanged", async () => {
    installApi([
      { method: "GET", path: "/api/projects", body: [project()] },
      { method: "GET", path: /\/scans$/, body: [scan()] },
    ]);
    const projects = await listProjects();
    expect(projects.ok).toBe(true);
    expect(projects.data).toHaveLength(1);
    expect((await listProjectScans("p")).ok).toBe(true);
    expect((await getMe()).ok).toBe(true);
  });

  it("turns a non-array body on a list endpoint into a clean error instead of a crash", async () => {
    const consoleError = vi.spyOn(console, "error").mockImplementation(() => {});
    installApi([{ method: "GET", path: "/api/projects", body: { unexpected: true } }]);
    const result = await listProjects();
    expect(result.ok).toBe(false);
    expect(result.data).toBeNull();
    expect(result.message).toMatch(/beklenen biçimde değil/);
    expect(consoleError).toHaveBeenCalled();
    consoleError.mockRestore();
  });

  it("rejects a login body without a token", async () => {
    const consoleError = vi.spyOn(console, "error").mockImplementation(() => {});
    installApi([{ method: "POST", path: "/api/auth/login", body: { username: "a", role: "Admin" } }]);
    expect((await login("a", "b")).ok).toBe(false);
    consoleError.mockRestore();
  });

  it("does not validate error responses (their message is still surfaced)", async () => {
    installApi([{ method: "GET", path: "/api/projects", status: 400, body: { message: "kötü istek" } }]);
    const result = await listProjects();
    expect(result.ok).toBe(false);
    expect(result.message).toBe("kötü istek");
  });
});

describe.each([
  ["root", RootError],
  ["app", AppError],
])("error boundary (%s)", (_name, Boundary) => {
  it("shows a friendly message, logs the error and lets the user retry", async () => {
    const consoleError = vi.spyOn(console, "error").mockImplementation(() => {});
    const reset = vi.fn();
    render(<Boundary error={Object.assign(new Error("patladı"), { digest: "abc123" })} reset={reset} />);

    expect(screen.getByRole("alert")).toHaveTextContent("Beklenmeyen bir hata oluştu");
    expect(screen.getByRole("alert")).toHaveTextContent("abc123");
    expect(consoleError).toHaveBeenCalled();
    await userEvent.click(screen.getByRole("button", { name: "Tekrar dene" }));
    expect(reset).toHaveBeenCalledTimes(1);
    consoleError.mockRestore();
  });
});
