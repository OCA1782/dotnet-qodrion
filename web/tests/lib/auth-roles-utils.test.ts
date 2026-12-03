import { describe, expect, it } from "vitest";
import { clearToken, getToken, setToken } from "@/lib/auth";
import {
  canAccessSettings,
  canManageProjects,
  canReviewFindings,
  isAdmin,
  isAdminOrApprover,
  isApprover,
} from "@/lib/roles";
import { cn } from "@/lib/utils";

describe("auth token storage", () => {
  it("returns null when no token is stored", () => {
    expect(getToken()).toBeNull();
  });

  it("stores the token in sessionStorage by default and clears localStorage", () => {
    localStorage.setItem("qodrion_token", "old");
    setToken("abc");
    expect(sessionStorage.getItem("qodrion_token")).toBe("abc");
    expect(localStorage.getItem("qodrion_token")).toBeNull();
    expect(getToken()).toBe("abc");
  });

  it("stores the token in localStorage when rememberMe is set and clears sessionStorage", () => {
    sessionStorage.setItem("qodrion_token", "old");
    setToken("xyz", true);
    expect(localStorage.getItem("qodrion_token")).toBe("xyz");
    expect(sessionStorage.getItem("qodrion_token")).toBeNull();
    expect(getToken()).toBe("xyz");
  });

  it("clearToken removes the token from both storages", () => {
    setToken("a", true);
    sessionStorage.setItem("qodrion_token", "b");
    clearToken();
    expect(getToken()).toBeNull();
  });
});

describe("role helpers (UI visibility rules mirroring backend policies)", () => {
  it.each([
    ["Admin", true],
    ["Reviewer", true],
    ["Approver", false],
    ["Viewer", false],
    [undefined, false],
  ])("canManageProjects(%s) = %s", (role, expected) => {
    expect(canManageProjects(role)).toBe(expected);
  });

  it.each([
    ["Admin", true],
    ["Reviewer", true],
    ["Approver", true],
    ["Viewer", false],
    [undefined, false],
  ])("canReviewFindings(%s) = %s", (role, expected) => {
    expect(canReviewFindings(role)).toBe(expected);
  });

  it.each([
    ["Admin", true],
    ["Reviewer", true],
    ["Approver", true],
    ["Viewer", false],
    [undefined, false],
  ])("canAccessSettings(%s) = %s", (role, expected) => {
    expect(canAccessSettings(role)).toBe(expected);
  });

  it.each([
    ["Admin", true],
    ["Approver", true],
    ["Reviewer", false],
    ["Viewer", false],
    [undefined, false],
  ])("isAdminOrApprover(%s) = %s", (role, expected) => {
    expect(isAdminOrApprover(role)).toBe(expected);
  });

  it("isApprover is true ONLY for Approver (v6.1 section 4: Admin cannot approve)", () => {
    expect(isApprover("Approver")).toBe(true);
    expect(isApprover("Admin")).toBe(false);
    expect(isApprover("Reviewer")).toBe(false);
    expect(isApprover(undefined)).toBe(false);
  });

  it("isAdmin is true only for Admin", () => {
    expect(isAdmin("Admin")).toBe(true);
    expect(isAdmin("Approver")).toBe(false);
    expect(isAdmin(undefined)).toBe(false);
  });
});

describe("cn", () => {
  it("merges class names and resolves tailwind conflicts", () => {
    expect(cn("px-2", "px-4", false && "hidden", "text-sm")).toBe("px-4 text-sm");
  });
});
