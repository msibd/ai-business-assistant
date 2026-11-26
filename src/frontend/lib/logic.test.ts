import { describe, expect, it } from "vitest";
import { ApiError, parseProblem } from "@/lib/api";
import { homePathFor, safeNextPath } from "@/lib/auth";
import { numberOrNull, splitList } from "@/lib/clinic";
import { addDays, describeError, format, formatMoment, formatMoney, formatNumber, messagesFor, todayIn } from "@/lib/i18n";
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

describe("clinic helpers", () => {
  it("maps clinic error codes (e.g. session_full) to localized messages", () => {
    const t = messagesFor("bn");
    expect(describeError(t, new ApiError(409, { code: "session_full" }))).toBe(bn.clinic.errors.session_full);
    expect(describeError(messagesFor("en"), new ApiError(409, { code: "schedule_overlap" }))).toBe(en.clinic.errors.schedule_overlap);
  });

  it("does calendar arithmetic on dates without time zone drift", () => {
    expect(addDays("2026-12-31", 1)).toBe("2027-01-01");
    expect(addDays("2026-03-01", -1)).toBe("2026-02-28");
  });

  it("computes today in the clinic's time zone, not the browser's", () => {
    // 20:00 UTC on 25 Nov is already 26 Nov in Dhaka (UTC+6).
    expect(todayIn("Asia/Dhaka", new Date("2026-11-25T20:00:00Z"))).toBe("2026-11-26");
    expect(todayIn("UTC", new Date("2026-11-25T20:00:00Z"))).toBe("2026-11-25");
  });

  it("formats numbers and money with Bangla digits in Bangla", () => {
    expect(formatNumber("bn", 12)).toBe("১২");
    expect(formatMoney("en", 1200)).toBe("৳1,200");
    expect(formatMoney("bn", null)).toBe("");
  });

  it("parses optional numbers and comma lists from inputs", () => {
    expect(numberOrNull("")).toBeNull();
    expect(numberOrNull(" 800 ")).toBe(800);
    expect(numberOrNull("abc")).toBeNull();
    expect(splitList("root canel, , দাঁতের নার্ভ ")).toEqual(["root canel", "দাঁতের নার্ভ"]);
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

describe("inbox helpers", () => {
  it("maps inbox error codes to localized messages", () => {
    const t = messagesFor("bn");
    expect(describeError(t, new ApiError(409, { code: "reply_window_closed" }))).toBe(bn.inbox.errors.reply_window_closed);
    expect(describeError(messagesFor("en"), new ApiError(409, { code: "page_connected_elsewhere" }))).toBe(
      en.inbox.errors.page_connected_elsewhere,
    );
  });

  it("sends a platform admin without a clinic to /admin, others to onboarding", () => {
    const me = { id: "u", email: "a@b.c", fullName: "A", locale: "bn" as const, twoFactorEnabled: true, memberships: [] };
    expect(homePathFor({ ...me, isPlatformAdmin: true })).toBe("/admin");
    expect(homePathFor({ ...me, isPlatformAdmin: false })).toBe("/onboarding");
  });

  it("maps the AI error code and every handoff reason has a label", () => {
    expect(describeError(messagesFor("bn"), new ApiError(409, { code: "ai_not_configured" }))).toBe(bn.ai.errors.ai_not_configured);
    for (const reason of ["emergency", "medical_question", "output_check", "limit_reached", "staff_takeover"]) {
      expect(bn.ai.reasons[reason]).toBeTruthy();
      expect(en.ai.reasons[reason]).toBeTruthy();
    }
  });

  it("formatMoment shows only the time for today and adds the day otherwise", () => {
    const now = new Date(2026, 10, 25, 18, 0);
    const today = formatMoment("en", new Date(2026, 10, 25, 9, 5).toISOString(), now);
    const earlier = formatMoment("en", new Date(2026, 10, 20, 9, 5).toISOString(), now);
    expect(today).not.toMatch(/Nov/);
    expect(earlier).toMatch(/20 Nov/);
  });
});