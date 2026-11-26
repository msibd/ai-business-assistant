"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { useParams } from "next/navigation";
import { ArrowLeft } from "lucide-react";
import { VerificationBadge } from "@/components/admin/verification-badge";
import { FormMessage } from "@/components/form";
import { adminApi, type PlatformOrganizationDetail } from "@/lib/api";
import { format, formatMoment, formatNumber, useI18n } from "@/lib/i18n";

/** One business for the super admin: owner, team, Pages, counts and AI usage — never patients or messages. */
export default function AdminOrganizationPage() {
  const { t, locale, errorMessage } = useI18n();
  const a = t.admin;
  const { id } = useParams<{ id: string }>();
  const [detail, setDetail] = useState<PlatformOrganizationDetail | null>(null);
  const [error, setError] = useState<unknown>(null);

  useEffect(() => {
    let cancelled = false;
    adminApi.organization(id).then((d) => !cancelled && setDetail(d), (err) => !cancelled && setError(err));
    return () => {
      cancelled = true;
    };
  }, [id]);

  if (error) return <FormMessage>{errorMessage(error)}</FormMessage>;
  if (!detail) return null;
  const o = detail.organization;
  const n = (v: number) => formatNumber(locale, v);

  return (
    <div className="space-y-6">
      <Link href="/admin" className="inline-flex items-center gap-1 text-sm text-primary hover:underline">
        <ArrowLeft className="size-4" aria-hidden />
        {a.back}
      </Link>

      <header className="space-y-2">
        <div className="flex flex-wrap items-center gap-3">
          <h1 className="text-2xl font-semibold">{o.name}</h1>
          <VerificationBadge status={o.verificationStatus} />
        </div>
        <p className="text-muted-foreground">
          {o.slug} · {o.industry} · {o.status} · {formatMoment(locale, o.createdAt)}
        </p>
        <p>{o.ownerName} <span className="text-muted-foreground">{o.ownerEmail}</span></p>
        <p className="text-sm text-muted-foreground">{a.detail.reviewSoon}</p>
      </header>

      <div className="grid gap-4 md:grid-cols-3">
        <section className="rounded-xl border border-border bg-card p-4 md:col-span-2">
          <h2 className="mb-2 font-semibold">{a.detail.team}</h2>
          <ul className="divide-y divide-border">
            {detail.team.map((m) => (
              <li key={m.email} className="flex flex-wrap justify-between gap-2 py-2 text-sm">
                <span>{m.fullName} <span className="text-muted-foreground">{m.email}</span></span>
                <span className="text-muted-foreground">{t.common.roles[m.role]} · {m.status}</span>
              </li>
            ))}
          </ul>
        </section>

        <section className="space-y-1 rounded-xl border border-border bg-card p-4 text-sm">
          <h2 className="mb-2 font-semibold">{a.detail.activity}</h2>
          <p>{format(a.detail.conversations, { n: n(detail.conversations) })}</p>
          <p>{format(a.detail.appointments, { n: n(detail.appointments) })}</p>
          <p>{format(a.detail.aiReplies, { n: n(o.aiRepliesThisMonth) })} ({o.aiEnabled ? a.aiOn : a.aiOff})</p>
          <p>{format(a.detail.aiTests, { n: n(detail.aiTestMessagesThisMonth) })}</p>
          <p>{format(a.detail.aiCost, { n: detail.aiCostUsdThisMonth.toFixed(2) })}</p>
        </section>

        <section className="rounded-xl border border-border bg-card p-4 md:col-span-3">
          <h2 className="mb-2 font-semibold">{a.detail.pages}</h2>
          {detail.pages.length === 0 ? (
            <p className="text-sm text-muted-foreground">{a.detail.noPages}</p>
          ) : (
            <ul className="space-y-1 text-sm">
              {detail.pages.map((p) => (
                <li key={p.name + p.connectedAt}>{p.name} · {p.status} · {formatMoment(locale, p.connectedAt)}</li>
              ))}
            </ul>
          )}
        </section>
      </div>
    </div>
  );
}
