"use client";

import Link from "next/link";
import { Button } from "@/components/ui/button";
import { useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";

export default function OrgHomePage() {
  const { t } = useI18n();
  const org = useOrg();

  return (
    <section className="max-w-2xl">
      <h1 className="text-2xl font-semibold tracking-tight">
        {t.shell.homeTitle}, {org.name}
      </h1>
      <p className="mt-3 text-base text-muted-foreground">{t.shell.homeBody}</p>
      {hasRole(org.role, "admin") && <p className="mt-1 text-base text-muted-foreground">{t.shell.homeInvite}</p>}
      {hasRole(org.role, "admin") && (
        <Button nativeButton={false} render={<Link href={`/o/${org.slug}/team`} />} size="lg" className="mt-6 h-10 text-base">
          {t.shell.inviteTeam}
        </Button>
      )}
    </section>
  );
}
