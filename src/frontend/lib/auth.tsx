"use client";

import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";
import { useRouter } from "next/navigation";
import { api, ApiError, resetCsrfToken, type Me } from "@/lib/api";

type AuthState = {
  /** undefined = still loading, null = signed out. */
  me: Me | null | undefined;
  refresh: () => Promise<Me | null>;
  signOut: () => Promise<void>;
};

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [me, setMe] = useState<Me | null | undefined>(undefined);
  const router = useRouter();

  const refresh = useCallback(async () => {
    try {
      const current = await api.me();
      setMe(current);
      return current;
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) {
        setMe(null);
        return null;
      }
      throw error;
    }
  }, []);

  const signOut = useCallback(async () => {
    try {
      await api.logout();
    } finally {
      resetCsrfToken();
      setMe(null);
      router.replace("/login");
    }
  }, [router]);

  useEffect(() => {
    // Initial session check. Any failure (401 or unreachable API) shows the signed-out state.
    let cancelled = false;
    api.me().then(
      (current) => !cancelled && setMe(current),
      () => !cancelled && setMe(null),
    );
    return () => {
      cancelled = true;
    };
  }, []);

  const value = useMemo(() => ({ me, refresh, signOut }), [me, refresh, signOut]);
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthState {
  const value = useContext(AuthContext);
  if (!value) throw new Error("useAuth must be used inside AuthProvider");
  return value;
}

/** Where a signed-in user should land: their first clinic, or onboarding. */
export function homePathFor(me: Me): string {
  if (me.memberships.length > 0) return `/o/${me.memberships[0].slug}`;
  return me.isPlatformAdmin ? "/admin" : "/onboarding";
}

/** Only allows relative in-app paths for ?next= (prevents open redirects to other sites). */
export function safeNextPath(next: string | null): string | null {
  if (!next || !next.startsWith("/") || next.startsWith("//") || next.includes("\\")) return null;
  return next;
}
