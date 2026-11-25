"use client";

import { createContext, useContext } from "react";
import type { Membership, Role } from "@/lib/api";

/** The organization (clinic) of the current /o/[orgSlug] page, resolved from the user's memberships. */
export const OrgContext = createContext<Membership | null>(null);

export function useOrg(): Membership {
  const org = useContext(OrgContext);
  if (!org) throw new Error("useOrg must be used inside the /o/[orgSlug] layout");
  return org;
}

const rank: Record<Role, number> = { viewer: 0, agent: 1, admin: 2, owner: 3 };

/** UI-only check to hide actions; the API enforces the same rules. */
export function hasRole(role: Role, required: Role): boolean {
  return rank[role] >= rank[required];
}
