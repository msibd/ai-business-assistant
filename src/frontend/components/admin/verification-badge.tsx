"use client";

import type { VerificationStatus } from "@/lib/api";
import { useI18n } from "@/lib/i18n";
import { cn } from "@/lib/utils";

const tone: Record<VerificationStatus, string> = {
  verified: "bg-accent text-accent-foreground",
  submitted: "bg-marigold/25 text-foreground",
  unverified: "bg-muted text-muted-foreground",
  rejected: "bg-destructive/10 text-destructive",
};

export function VerificationBadge({ status }: { status: VerificationStatus }) {
  const { t } = useI18n();
  return (
    <span className={cn("inline-flex rounded-full px-2 py-0.5 text-xs font-medium", tone[status])}>
      {t.admin.verification[status]}
    </span>
  );
}
