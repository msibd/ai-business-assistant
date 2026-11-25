"use client";

import type { ReactNode } from "react";
import { useI18n } from "@/lib/i18n";

/**
 * Auth screens: the green brand panel with the one large Bangla/English line is the memorable element;
 * the form side stays quiet. On phones the panel shrinks to a header band above the form.
 */
export function AuthLayout({ title, children }: { title: string; children: ReactNode }) {
  const { t, locale, setLocale } = useI18n();

  return (
    <div className="grid min-h-dvh lg:grid-cols-[minmax(0,5fr)_minmax(0,6fr)]">
      <aside className="flex flex-col justify-between gap-8 bg-primary px-6 py-8 text-primary-foreground sm:px-10 lg:px-14 lg:py-14">
        <p className="text-base font-semibold tracking-tight">{t.brand.name}</p>
        <div className="max-w-md">
          <p className="text-[2rem] font-semibold leading-[1.15] sm:text-[2.6rem] lg:text-[3.2rem]">{t.brand.headline}</p>
          <p className="mt-4 hidden max-w-sm text-base text-primary-foreground/80 sm:block">{t.brand.sub}</p>
        </div>
        <span aria-hidden className="hidden h-1 w-16 rounded-full bg-marigold lg:block" />
      </aside>

      <main className="flex flex-col px-6 py-8 sm:px-10 lg:px-16 lg:py-14">
        <div className="flex justify-end">
          <button
            type="button"
            onClick={() => setLocale(locale === "bn" ? "en" : "bn")}
            className="rounded-md px-2 py-1 text-sm text-muted-foreground hover:bg-muted hover:text-foreground"
          >
            {t.common.language}
          </button>
        </div>
        <div className="mx-auto flex w-full max-w-sm flex-1 flex-col justify-center py-8">
          <h1 className="mb-6 text-2xl font-semibold tracking-tight">{title}</h1>
          {children}
        </div>
      </main>
    </div>
  );
}
