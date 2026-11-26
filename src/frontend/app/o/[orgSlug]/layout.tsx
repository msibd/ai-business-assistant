"use client";

import { useState, type ReactNode } from "react";
import Link from "next/link";
import { useParams, usePathname } from "next/navigation";
import {
  ChevronsUpDown,
  House,
  Link2,
  Bot,
  ListOrdered,
  LogOut,
  Menu,
  MessagesSquare,
  Settings,
  ShieldCheck,
  Stethoscope,
  Users,
  X,
} from "lucide-react";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { useAuth } from "@/lib/auth";
import { Loading, useRequireAuth } from "@/lib/guards";
import { formatNumber, useI18n } from "@/lib/i18n";
import { InboxRealtimeProvider, useInboxRealtime } from "@/lib/inbox-realtime";
import { hasRole, OrgContext } from "@/lib/org";
import { cn } from "@/lib/utils";

export default function OrgLayout({ children }: { children: ReactNode }) {
  const me = useRequireAuth();
  const { signOut } = useAuth();
  const { t, locale, setLocale } = useI18n();
  const { orgSlug } = useParams<{ orgSlug: string }>();
  const pathname = usePathname();
  const [menuOpen, setMenuOpen] = useState(false);

  if (!me) return <Loading />;

  const org = me.memberships.find((m) => m.slug === orgSlug);
  if (!org) {
    return (
      <main className="mx-auto flex min-h-dvh max-w-md flex-col justify-center gap-4 px-6">
        <p className="text-lg">{t.errors.forbidden}</p>
        <Link href="/" className="text-primary underline-offset-4 hover:underline">
          {t.shell.home}
        </Link>
      </main>
    );
  }

  const base = `/o/${org.slug}`;
  const fullBleed = pathname.startsWith(`${base}/inbox`);
  const nav = [
    { href: base, label: t.shell.home, icon: House, show: true },
    { href: `${base}/inbox`, label: t.inbox.nav.inbox, icon: MessagesSquare, show: true },
    { href: `${base}/queue`, label: t.clinic.nav.queue, icon: ListOrdered, show: true },
    { href: `${base}/clinic`, label: t.clinic.nav.setup, icon: Stethoscope, show: hasRole(org.role, "admin") },
    { href: `${base}/ai`, label: t.ai.nav.ai, icon: Bot, show: hasRole(org.role, "admin") },
    { href: `${base}/channels`, label: t.inbox.nav.channels, icon: Link2, show: hasRole(org.role, "admin") },
    { href: `${base}/team`, label: t.shell.team, icon: Users, show: hasRole(org.role, "admin") },
    { href: `${base}/settings`, label: t.shell.settings, icon: Settings, show: true },
  ].filter((item) => item.show);

  const sidebar = (
    <nav className="flex h-full flex-col gap-6 p-4" aria-label={org.name}>
      <DropdownMenu>
        <DropdownMenuTrigger
          render={
            <button
              type="button"
              className="flex w-full items-center justify-between gap-2 rounded-lg px-2 py-2 text-left hover:bg-muted"
            />
          }
        >
          <span className="min-w-0">
            <span className="block truncate font-semibold">{org.name}</span>
            <span className="block text-sm text-muted-foreground">{t.common.roles[org.role]}</span>
          </span>
          <ChevronsUpDown className="size-4 shrink-0 text-muted-foreground" aria-hidden />
        </DropdownMenuTrigger>
        <DropdownMenuContent align="start" className="w-60">
          {me.memberships.map((m) => (
            <DropdownMenuItem key={m.organizationId} render={<Link href={`/o/${m.slug}`} />}>
              <span className="truncate">{m.name}</span>
            </DropdownMenuItem>
          ))}
          <DropdownMenuSeparator />
          <DropdownMenuItem render={<Link href="/onboarding" />}>{t.shell.newOrg}</DropdownMenuItem>
        </DropdownMenuContent>
      </DropdownMenu>

      <ul className="grid gap-1">
        {nav.map(({ href, label, icon: Icon }) => {
          const active = href === base ? pathname === base : pathname.startsWith(href);
          return (
            <li key={href}>
              <Link
                href={href}
                onClick={() => setMenuOpen(false)}
                aria-current={active ? "page" : undefined}
                className={cn(
                  "flex items-center gap-3 rounded-lg px-3 py-2 text-[0.95rem]",
                  active ? "bg-accent font-medium text-accent-foreground" : "text-foreground/80 hover:bg-muted",
                )}
              >
                <Icon className="size-4" aria-hidden />
                {label}
                {href === `${base}/inbox` && <UnreadBadge />}
              </Link>
            </li>
          );
        })}
      </ul>

      <div className="mt-auto grid gap-1 border-t pt-4 text-sm">
        {me.isPlatformAdmin && (
          <Link href="/admin" className="flex items-center gap-3 rounded-lg px-3 py-2 font-medium text-primary hover:bg-muted">
            <ShieldCheck className="size-4" aria-hidden />
            {t.admin.link}
          </Link>
        )}
        <Link href="/account/security" className="flex items-center gap-3 rounded-lg px-3 py-2 text-foreground/80 hover:bg-muted">
          <ShieldCheck className="size-4" aria-hidden />
          {t.shell.security}
        </Link>
        <button
          type="button"
          onClick={() => setLocale(locale === "bn" ? "en" : "bn")}
          className="rounded-lg px-3 py-2 text-left text-foreground/80 hover:bg-muted"
        >
          {t.common.language}
        </button>
        <button
          type="button"
          onClick={() => signOut()}
          className="flex items-center gap-3 rounded-lg px-3 py-2 text-left text-foreground/80 hover:bg-muted"
        >
          <LogOut className="size-4" aria-hidden />
          {t.common.signOut}
        </button>
        <p className="truncate px-3 pt-2 text-muted-foreground">{me.email}</p>
      </div>
    </nav>
  );

  return (
    <OrgContext.Provider value={org}>
      <InboxRealtimeProvider organizationId={org.organizationId} orgSlug={org.slug}>
      <div className="min-h-dvh lg:grid lg:grid-cols-[16rem_1fr]">
        <header className="flex items-center justify-between border-b bg-card px-4 py-3 lg:hidden">
          <span className="truncate font-semibold">{org.name}</span>
          <Button variant="ghost" size="icon-lg" aria-label="Menu" aria-expanded={menuOpen} onClick={() => setMenuOpen(!menuOpen)}>
            {menuOpen ? <X /> : <Menu />}
          </Button>
        </header>
        <aside className={cn("border-r bg-card lg:block lg:min-h-dvh", menuOpen ? "block" : "hidden")}>{sidebar}</aside>
        {fullBleed ? (
          // The inbox is a working surface: it uses the whole width and height instead of a reading column.
          <main className="sm:p-4">{children}</main>
        ) : (
          <main className="px-4 py-6 sm:px-8 lg:px-12 lg:py-10">
            <div className="mx-auto max-w-4xl">{children}</div>
          </main>
        )}
      </div>
      </InboxRealtimeProvider>
    </OrgContext.Provider>
  );
}

/** Number of open conversations with unread customer messages (live, from the shared realtime connection). */
function UnreadBadge() {
  const { unread } = useInboxRealtime();
  const { locale } = useI18n();
  if (unread === 0) return null;
  return (
    <span className="ml-auto rounded-full bg-marigold px-1.5 text-xs font-semibold text-foreground" aria-label={`${unread}`}>
      {formatNumber(locale, unread)}
    </span>
  );
}
