"use client";

import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from "react";
import { ApiError } from "@/lib/api";
import { bn, en, type Messages } from "./messages";

export type Locale = "bn" | "en";

const STORAGE_KEY = "msi.locale";

type I18n = {
  locale: Locale;
  t: Messages;
  setLocale: (locale: Locale) => void;
  /** Localized message for an error from the API (by its stable code), or a generic fallback. */
  errorMessage: (error: unknown) => string;
};

const I18nContext = createContext<I18n | null>(null);

export function messagesFor(locale: Locale): Messages {
  return locale === "en" ? en : bn;
}

/** Maps any thrown error to a user-facing message. Pure, so it is unit-tested. */
export function describeError(t: Messages, error: unknown): string {
  if (error instanceof ApiError) {
    if (error.status === 429) return t.errors.rate_limited;
    const known = error.code
      ? ((t.errors as Record<string, string>)[error.code] ?? ((t.clinic.errors as Record<string, string>)[error.code] ?? (t.inbox.errors as Record<string, string>)[error.code]
          ?? (t.ai.errors as Record<string, string>)[error.code]))
      : undefined;
    if (known) return known;
    if (error.status === 403) return t.errors.forbidden;
    if (error.status === 400 && Object.keys(error.fieldErrors).length > 0) return t.errors.validation_failed;
    return t.common.somethingWrong;
  }
  if (error instanceof TypeError) return t.errors.network; // fetch network failure
  return t.common.somethingWrong;
}

/** Numbers in the UI language's digits (০১২… for Bangla). */
export function formatNumber(locale: Locale, value: number): string {
  return new Intl.NumberFormat(locale === "bn" ? "bn-BD" : "en-US").format(value);
}

/** "৳১,২০০" / "৳1,200"; empty for null. */
export function formatMoney(locale: Locale, value: number | null | undefined): string {
  return value == null ? "" : `৳${formatNumber(locale, value)}`;
}

/** A local calendar date (yyyy-mm-dd) as a readable day, e.g. "বুধবার, ২৬ নভেম্বর". */
export function formatDay(locale: Locale, isoDate: string): string {
  const [y, m, d] = isoDate.split("-").map(Number);
  return new Intl.DateTimeFormat(locale === "bn" ? "bn-BD" : "en-GB", {
    weekday: "long",
    day: "numeric",
    month: "long",
    timeZone: "UTC",
  }).format(new Date(Date.UTC(y, m - 1, d)));
}

/** "17:00" → "৫:০০ PM"-style local display. */
export function formatTime(locale: Locale, hhmm: string): string {
  const [h, m] = hhmm.split(":").map(Number);
  return new Intl.DateTimeFormat(locale === "bn" ? "bn-BD" : "en-US", {
    hour: "numeric",
    minute: "2-digit",
    timeZone: "UTC",
  }).format(new Date(Date.UTC(2000, 0, 1, h, m)));
}

/**
 * A moment (ISO timestamp) for chat lists: the time if it is today, otherwise day + time. Shown in the browser's
 * time zone, which is the clinic's in practice.
 */
export function formatMoment(locale: Locale, iso: string, now: Date = new Date()): string {
  const at = new Date(iso);
  const tag = locale === "bn" ? "bn-BD" : "en-GB";
  const sameDay = at.toDateString() === now.toDateString();
  return new Intl.DateTimeFormat(tag, sameDay
    ? { hour: "numeric", minute: "2-digit" }
    : { day: "numeric", month: "short", hour: "numeric", minute: "2-digit" }).format(at);
}

/** Calendar arithmetic on yyyy-mm-dd strings (no time zone involved). */
export function addDays(isoDate: string, days: number): string {
  const [y, m, d] = isoDate.split("-").map(Number);
  return new Date(Date.UTC(y, m - 1, d + days)).toISOString().slice(0, 10);
}

/** Today's date in a time zone (the clinic's), as yyyy-mm-dd. */
export function todayIn(timeZone: string, now: Date = new Date()): string {
  return new Intl.DateTimeFormat("en-CA", { timeZone, year: "numeric", month: "2-digit", day: "2-digit" }).format(now);
}

/** Replaces {name} placeholders. */
export function format(template: string, values: Record<string, string>): string {
  return template.replace(/\{(\w+)\}/g, (_, key: string) => values[key] ?? `{${key}}`);
}

export function I18nProvider({ children }: { children: ReactNode }) {
  // Rendered only in the browser (see Providers), so localStorage is available here.
  const [locale, setLocaleState] = useState<Locale>(() =>
    window.localStorage.getItem(STORAGE_KEY) === "en" ? "en" : "bn",
  );

  const setLocale = useCallback((next: Locale) => {
    window.localStorage.setItem(STORAGE_KEY, next);
    document.documentElement.lang = next;
    setLocaleState(next);
  }, []);

  const value = useMemo<I18n>(() => {
    const t = messagesFor(locale);
    return { locale, t, setLocale, errorMessage: (error) => describeError(t, error) };
  }, [locale, setLocale]);

  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>;
}

export function useI18n(): I18n {
  const value = useContext(I18nContext);
  if (!value) throw new Error("useI18n must be used inside I18nProvider");
  return value;
}
