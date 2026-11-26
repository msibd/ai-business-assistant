"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { VerificationBadge } from "@/components/admin/verification-badge";
import { FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import {
  adminApi,
  type PlatformClient,
  type PlatformOrganization,
  type PlatformStats,
  type VerificationStatus,
} from "@/lib/api";
import { formatMoment, formatNumber, useI18n } from "@/lib/i18n";

const FILTERS: (VerificationStatus | "")[] = ["", "submitted", "unverified", "verified", "rejected"];

/** Super admin overview: counts, every business with its owner and verification status, and clients → businesses. */
export default function AdminHomePage() {
  const { t, locale, errorMessage } = useI18n();
  const a = t.admin;
  const [tab, setTab] = useState<"organizations" | "clients">("organizations");
  const [stats, setStats] = useState<PlatformStats | null>(null);
  const [search, setSearch] = useState("");
  const [filter, setFilter] = useState<VerificationStatus | "">("");
  const [orgs, setOrgs] = useState<PlatformOrganization[] | null>(null);
  const [clients, setClients] = useState<PlatformClient[] | null>(null);
  const [error, setError] = useState<unknown>(null);

  useEffect(() => {
    adminApi.stats().then(setStats, setError);
  }, []);

  // Search as you type, with a short pause so every keystroke does not hit the API.
  useEffect(() => {
    let cancelled = false;
    const timer = setTimeout(() => {
      const load = tab === "organizations"
        ? adminApi.organizations(search, filter).then((r) => !cancelled && setOrgs(r))
        : adminApi.clients(search).then((r) => !cancelled && setClients(r));
      load.then(() => !cancelled && setError(null), (err) => !cancelled && setError(err));
    }, 250);
    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  }, [tab, search, filter]);

  return (
    <div className="space-y-6">
      <header className="space-y-1">
        <h1 className="text-2xl font-semibold">{a.title}</h1>
        <p className="text-muted-foreground">{a.intro}</p>
      </header>

      {stats && (
        <dl className="grid grid-cols-2 gap-3 sm:grid-cols-5">
          {([
            [a.stats.organizations, stats.organizations],
            [a.stats.verified, stats.verified],
            [a.stats.submitted, stats.submitted],
            [a.stats.unverified, stats.unverified],
            [a.stats.users, stats.users],
          ] as const).map(([label, value]) => (
            <div key={label} className="rounded-xl border border-border bg-card p-3">
              <dt className="text-sm text-muted-foreground">{label}</dt>
              <dd className="text-2xl font-semibold tabular-nums">{formatNumber(locale, value)}</dd>
            </div>
          ))}
        </dl>
      )}

      <div className="flex flex-wrap items-center gap-2" role="tablist">
        {(["organizations", "clients"] as const).map((k) => (
          <Button key={k} role="tab" aria-selected={tab === k} variant={tab === k ? "default" : "outline"} size="sm"
            onClick={() => setTab(k)}>
            {a.tabs[k]}
          </Button>
        ))}
      </div>

      <div className="flex flex-wrap gap-2">
        <Input value={search} onChange={(e) => setSearch(e.target.value)} className="h-10 max-w-md text-base"
          placeholder={tab === "organizations" ? a.search : a.searchClients} aria-label={tab === "organizations" ? a.search : a.searchClients} />
        {tab === "organizations" && FILTERS.map((f) => (
          <Button key={f || "all"} size="sm" variant={filter === f ? "default" : "outline"} aria-pressed={filter === f}
            onClick={() => setFilter(f)}>
            {f ? a.verification[f] : a.all}
          </Button>
        ))}
      </div>

      {error ? <FormMessage>{errorMessage(error)}</FormMessage> : null}

      {tab === "organizations" ? (
        orgs?.length === 0 ? <p className="text-muted-foreground">{a.empty}</p> : (
          <div className="overflow-x-auto rounded-xl border border-border bg-card">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>{a.columns.business}</TableHead>
                  <TableHead>{a.columns.owner}</TableHead>
                  <TableHead>{a.columns.verification}</TableHead>
                  <TableHead className="text-right">{a.columns.team}</TableHead>
                  <TableHead className="text-right">{a.columns.pages}</TableHead>
                  <TableHead>{a.columns.ai}</TableHead>
                  <TableHead>{a.columns.created}</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {orgs?.map((o) => (
                  <TableRow key={o.id}>
                    <TableCell>
                      <Link href={`/admin/organizations/${o.id}`} className="font-medium text-primary hover:underline">{o.name}</Link>
                      <span className="block text-xs text-muted-foreground">{o.slug} · {o.industry}</span>
                    </TableCell>
                    <TableCell>
                      {o.ownerName ?? "—"}
                      <span className="block text-xs text-muted-foreground">{o.ownerEmail}</span>
                    </TableCell>
                    <TableCell><VerificationBadge status={o.verificationStatus} /></TableCell>
                    <TableCell className="text-right tabular-nums">{formatNumber(locale, o.members)}</TableCell>
                    <TableCell className="text-right tabular-nums">{formatNumber(locale, o.connectedPages)}</TableCell>
                    <TableCell>{o.aiEnabled ? a.aiOn : a.aiOff} · {formatNumber(locale, o.aiRepliesThisMonth)}</TableCell>
                    <TableCell className="whitespace-nowrap text-sm">{formatMoment(locale, o.createdAt)}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </div>
        )
      ) : clients?.length === 0 ? <p className="text-muted-foreground">{a.empty}</p> : (
        <ul className="grid gap-3 sm:grid-cols-2">
          {clients?.map((c) => (
            <li key={c.userId} className="rounded-xl border border-border bg-card p-4">
              <p className="font-medium">{c.fullName}</p>
              <p className="text-sm text-muted-foreground">{c.email}</p>
              {c.organizations.length === 0 ? (
                <p className="mt-2 text-sm text-muted-foreground">{a.noOrgs}</p>
              ) : (
                <ul className="mt-2 space-y-1">
                  {c.organizations.map((o) => (
                    <li key={o.id} className="flex flex-wrap items-center gap-2 text-sm">
                      <Link href={`/admin/organizations/${o.id}`} className="text-primary hover:underline">{o.name}</Link>
                      <span className="text-muted-foreground">({t.common.roles[o.role]})</span>
                      <VerificationBadge status={o.verificationStatus} />
                    </li>
                  ))}
                </ul>
              )}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
