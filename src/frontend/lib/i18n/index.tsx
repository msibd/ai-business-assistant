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
    const known = error.code ? (t.errors as Record<string, string>)[error.code] : undefined;
    if (known) return known;
    if (error.status === 403) return t.errors.forbidden;
    if (error.status === 400 && Object.keys(error.fieldErrors).length > 0) return t.errors.validation_failed;
    return t.common.somethingWrong;
  }
  if (error instanceof TypeError) return t.errors.network; // fetch network failure
  return t.common.somethingWrong;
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
