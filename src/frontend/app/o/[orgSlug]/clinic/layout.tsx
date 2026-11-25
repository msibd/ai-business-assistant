"use client";

import type { ReactNode } from "react";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";
import { cn } from "@/lib/utils";

/** Clinic setup area with tabs. Everyone can look; only admins and the owner can change things (API enforces it). */
export default function ClinicSetupLayout({ children }: { children: ReactNode }) {
  const { t } = useI18n();
  const c = t.clinic;
  const org = useOrg();
  const pathname = usePathname();
  const base = `/o/${org.slug}/clinic`;

  const tabs = [
    { href: base, label: c.setup.tabs.doctors, active: pathname === base || pathname.startsWith(`${base}/doctors`) },
    { href: `${base}/chambers`, label: c.setup.tabs.chambers, active: pathname.startsWith(`${base}/chambers`) },
    { href: `${base}/services`, label: c.setup.tabs.services, active: pathname.startsWith(`${base}/services`) },
    { href: `${base}/leave`, label: c.setup.tabs.leave, active: pathname.startsWith(`${base}/leave`) },
  ];

  return (
    <section>
      <h1 className="text-2xl font-semibold tracking-tight">{c.setup.title}</h1>
      {!hasRole(org.role, "admin") && <p className="mt-1 text-muted-foreground">{c.setup.adminOnly}</p>}
      <nav className="mt-5 mb-6 flex gap-1 overflow-x-auto overflow-y-hidden border-b" aria-label={c.setup.title}>
        {tabs.map((tab) => (
          <Link
            key={tab.href}
            href={tab.href}
            aria-current={tab.active ? "page" : undefined}
            className={cn(
              "-mb-px shrink-0 border-b-2 px-3 py-2 text-[0.95rem]",
              tab.active ? "border-primary font-medium text-foreground" : "border-transparent text-muted-foreground hover:text-foreground",
            )}
          >
            {tab.label}
          </Link>
        ))}
      </nav>
      {children}
    </section>
  );
}
