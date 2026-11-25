"use client";

import { useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { AuthLayout } from "@/components/auth-layout";
import { FormMessage } from "@/components/form";
import { api } from "@/lib/api";
import { useI18n } from "@/lib/i18n";

export default function VerifyEmailPage() {
  const { t } = useI18n();
  const search = useSearchParams();
  const userId = search.get("userId");
  const token = search.get("token");
  const [state, setState] = useState<"working" | "done" | "failed">(userId && token ? "working" : "failed");
  const started = useRef(false);

  useEffect(() => {
    if (!userId || !token || started.current) return; // dev mode runs effects twice; post the token once
    started.current = true;
    api.verifyEmail(userId, token).then(
      () => setState("done"),
      () => setState("failed"),
    );
  }, [userId, token]);

  return (
    <AuthLayout title={t.verify.title}>
      {state === "working" && <p className="text-muted-foreground">{t.verify.working}</p>}
      {state === "done" && <FormMessage tone="success">{t.verify.done}</FormMessage>}
      {state === "failed" && <FormMessage>{t.verify.failed}</FormMessage>}
      {state !== "working" && (
        <Link href="/login" className="mt-6 text-sm text-primary underline-offset-4 hover:underline">
          {t.common.backToSignIn}
        </Link>
      )}
    </AuthLayout>
  );
}
