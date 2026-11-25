"use client";

import Link from "next/link";
import { Button } from "@/components/ui/button";
import { useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";

export default function OrgHomePage() {
  const { t } = useI18n();
  const org = useOrg();
  const isAdmin = hasRole(org.role, "admin");

  return (
    <section className="max-w-2xl">
      <h1 className="text-2xl font-semibold tracking-tight">
        {t.shell.homeTitle}, {org.name}
      </h1>
      <p className="mt-3 text-base text-muted-foreground">{t.shell.homeBody}</p>
      {isAdmin && <p className="mt-1 text-base text-muted-foreground">{t.shell.homeInvite}</p>}
      <div className="mt-6 flex flex-wrap gap-3">
        <Button nativeButton={false} render={<Link href={`/o/${org.slug}/queue`} />} size="lg" className="h-10 px-4 text-base">
          {t.clinic.nav.queue}
        </Button>
        {isAdmin && (
          <Button nativeButton={false} render={<Link href={`/o/${org.slug}/clinic`} />} variant="outline" size="lg" className="h-10 px-4 text-base">
            {t.clinic.nav.setup}
          </Button>
        )}
        {isAdmin && (
          <Button nativeButton={false} render={<Link href={`/o/${org.slug}/team`} />} variant="ghost" size="lg" className="h-10 px-4 text-base">
            {t.shell.inviteTeam}
          </Button>
        )}
      </div>
    </section>
  );
}
