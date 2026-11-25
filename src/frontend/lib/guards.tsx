"use client";

import { useEffect } from "react";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { homePathFor, safeNextPath, useAuth } from "@/lib/auth";
import type { Me } from "@/lib/api";

/** Signed-in pages: sends signed-out visitors to /login?next=<this page>. Returns the user once known. */
export function useRequireAuth(): Me | undefined {
  const { me } = useAuth();
  const router = useRouter();
  const pathname = usePathname();
  const search = useSearchParams();

  useEffect(() => {
    if (me === null) {
      const here = pathname + (search.size ? `?${search.toString()}` : "");
      router.replace(`/login?next=${encodeURIComponent(here)}`);
    }
  }, [me, pathname, search, router]);

  return me ?? undefined;
}

/** Sign-in/registration pages: signed-in users go to ?next= or their home. Returns true while deciding. */
export function useRedirectIfSignedIn(): boolean {
  const { me } = useAuth();
  const router = useRouter();
  const search = useSearchParams();

  useEffect(() => {
    if (me) router.replace(safeNextPath(search.get("next")) ?? homePathFor(me));
  }, [me, search, router]);

  return me !== null;
}

export function Loading() {
  return (
    <div className="flex min-h-dvh items-center justify-center" aria-busy="true">
      <span className="size-2 animate-pulse rounded-full bg-primary" />
    </div>
  );
}
