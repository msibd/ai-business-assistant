import { describe, expect, it } from "vitest";
import { ApiError, parseProblem } from "@/lib/api";
import { safeNextPath } from "@/lib/auth";
import { describeError, format, messagesFor } from "@/lib/i18n";
import { bn, en } from "@/lib/i18n/messages";
import { hasRole } from "@/lib/org";

describe("describeError", () => {
  const t = messagesFor("bn");

  it("uses the localized message for a known API error code", () => {
    const error = new ApiError(401, { code: "invalid_credentials", title: "Email or password is incorrect." });
    expect(describeError(t, error)).toBe(bn.errors.invalid_credentials);
    expect(describeError(messagesFor("en"), error)).toBe(en.errors.invalid_credentials);
  });

  it("maps 429 to the rate-limit message", () => {
    expect(describeError(t, new ApiError(429, {}))).toBe(bn.errors.rate_limited);
  });

  it("falls back to forbidden for unknown 403 codes and to validation for field errors", () => {
    expect(describeError(t, new ApiError(403, { code: "something_new" }))).toBe(bn.errors.forbidden);
    expect(describeError(t, new ApiError(400, { errors: { Email: ["bad"] } }))).toBe(bn.errors.validation_failed);
  });

  it("treats fetch TypeErrors as network problems and anything else as generic", () => {
    expect(describeError(t, new TypeError("Failed to fetch"))).toBe(bn.errors.network);
    expect(describeError(t, new Error("boom"))).toBe(bn.common.somethingWrong);
  });

  it("never shows raw server text for unknown errors", () => {
    const error = new ApiError(500, { title: "NullReferenceException at Foo.Bar" });
    expect(describeError(t, error)).toBe(bn.common.somethingWrong);
  });
});

describe("ApiError.fieldError", () => {
  it("matches the API's PascalCase field names case-insensitively", () => {
    const error = new ApiError(400, { errors: { NewPassword: ["Too short"] } });
    expect(error.fieldError("newPassword")).toBe("Too short");
    expect(error.fieldError("email")).toBeUndefined();
  });
});

describe("parseProblem", () => {
  it("reads JSON problem details and tolerates non-JSON bodies", async () => {
    const json = new Response(JSON.stringify({ code: "slug_taken" }), { headers: { "content-type": "application/problem+json" } });
    expect(await parseProblem(json)).toEqual({ code: "slug_taken" });
    expect(await parseProblem(new Response("<html>", { headers: { "content-type": "text/html" } }))).toEqual({});
  });
});

describe("safeNextPath (open-redirect protection)", () => {
  it("allows in-app paths only", () => {
    expect(safeNextPath("/o/clinic/team")).toBe("/o/clinic/team");
    expect(safeNextPath("/invite?token=abc")).toBe("/invite?token=abc");
    expect(safeNextPath("https://evil.example")).toBeNull();
    expect(safeNextPath("//evil.example")).toBeNull();
    expect(safeNextPath("/\\evil.example")).toBeNull();
    expect(safeNextPath(null)).toBeNull();
  });
});

describe("hasRole", () => {
  it("follows owner > admin > agent > viewer", () => {
    expect(hasRole("owner", "admin")).toBe(true);
    expect(hasRole("admin", "admin")).toBe(true);
    expect(hasRole("agent", "admin")).toBe(false);
    expect(hasRole("viewer", "agent")).toBe(false);
  });
});

describe("messages", () => {
  it("English has exactly the same keys as Bangla", () => {
    const keys = (o: object, prefix = ""): string[] =>
      Object.entries(o).flatMap(([k, v]) => (typeof v === "object" ? keys(v as object, `${prefix}${k}.`) : [`${prefix}${k}`]));
    expect(keys(en).sort()).toEqual(keys(bn).sort());
  });

  it("format replaces placeholders", () => {
    expect(format("{name} becomes owner", { name: "Rahim" })).toBe("Rahim becomes owner");
  });
});
