import type { Metadata } from "next";
import { Hind_Siliguri } from "next/font/google";
import { Suspense } from "react";
import { Providers } from "@/components/providers";
import "./globals.css";

// One family for both scripts: Hind Siliguri has Bangla and Latin glyphs designed together.
const hindSiliguri = Hind_Siliguri({
  variable: "--font-hind-siliguri",
  subsets: ["bengali", "latin"],
  weight: ["400", "500", "600", "700"],
  display: "swap",
});

export const metadata: Metadata = {
  title: "MSI AI Assistant",
  description: "AI assistant for clinics in Bangladesh",
};

function Splash() {
  return (
    <div className="flex min-h-dvh items-center justify-center" aria-busy="true">
      <span className="size-2 animate-pulse rounded-full bg-primary" />
    </div>
  );
}

export default function RootLayout({ children }: LayoutProps<"/">) {
  return (
    <html lang="bn" className={`${hindSiliguri.variable} h-full antialiased`}>
      {/* Browser extensions (e.g. Grammarly) add attributes to <body> before React hydrates.
          This only ignores attribute differences on <body> itself, not in its children. */}
      <body className="min-h-full" suppressHydrationWarning>
        <Suspense fallback={<Splash />}>
          <Providers>{children}</Providers>
        </Suspense>
      </body>
    </html>
  );
}
