"use client";

import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { todayIn } from "@/lib/i18n";

/**
 * The clinic's time zone (sessions are local dates). Falls back to Asia/Dhaka, the default for new clinics,
 * until the organization has loaded.
 */
export function useClinicTimezone(orgId: string): string {
  const [timezone, setTimezone] = useState("Asia/Dhaka");
  useEffect(() => {
    let cancelled = false;
    api.getOrganization(orgId).then(
      (org) => !cancelled && setTimezone(org.timezone),
      () => undefined,
    );
    return () => {
      cancelled = true;
    };
  }, [orgId]);
  return timezone;
}

export function useClinicToday(orgId: string): string {
  return todayIn(useClinicTimezone(orgId));
}

/** "a, b, , c" → ["a", "b", "c"] */
export function splitList(value: string): string[] {
  return value
    .split(",")
    .map((s) => s.trim())
    .filter((s) => s.length > 0);
}

/** Empty input → null; otherwise a number (the API validates ranges). */
export function numberOrNull(value: string): number | null {
  const trimmed = value.trim();
  if (trimmed === "") return null;
  const n = Number(trimmed);
  return Number.isFinite(n) ? n : null;
}
