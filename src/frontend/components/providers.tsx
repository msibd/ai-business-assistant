"use client";

import { use, type ReactNode } from "react";
import { browser } from "react-dom";
import { Toaster } from "@/components/ui/sonner";
import { AuthProvider } from "@/lib/auth";
import { I18nProvider } from "@/lib/i18n";

/**
 * The whole app is a signed-in dashboard that talks to the API from the browser,
 * so it renders only in the browser (no SEO needed). The root Suspense fallback is the prerendered HTML.
 */
export function Providers({ children }: { children: ReactNode }) {
  use(browser("The app reads the session and language preference in the browser."));

  return (
    <I18nProvider>
      <AuthProvider>
        {children}
        <Toaster position="top-center" />
      </AuthProvider>
    </I18nProvider>
  );
}
