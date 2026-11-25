// Typed client for the ASP.NET Core API (docs/API-DESIGN.md).
// The browser calls the API directly with the auth cookie (credentials: "include").
// State-changing requests carry the CSRF token from GET /api/v1/auth/antiforgery,
// which must be refreshed after login/logout because the token is bound to the user.

export const API_BASE_URL = process.env.NEXT_PUBLIC_API_BASE_URL ?? "http://localhost:5131";

export type ProblemDetails = {
  title?: string;
  status?: number;
  code?: string;
  errors?: Record<string, string[]>;
  traceId?: string;
};

export class ApiError extends Error {
  readonly status: number;
  readonly code: string | undefined;
  readonly fieldErrors: Record<string, string[]>;

  constructor(status: number, problem: ProblemDetails) {
    super(problem.title ?? `Request failed (${status})`);
    this.name = "ApiError";
    this.status = status;
    this.code = problem.code;
    this.fieldErrors = problem.errors ?? {};
  }

  /** First error message for a form field, matching the API's PascalCase field names case-insensitively. */
  fieldError(field: string): string | undefined {
    const key = Object.keys(this.fieldErrors).find((k) => k.toLowerCase() === field.toLowerCase());
    return key ? this.fieldErrors[key]?.[0] : undefined;
  }
}

export async function parseProblem(response: Response): Promise<ProblemDetails> {
  const type = response.headers.get("content-type") ?? "";
  if (type.includes("json")) {
    try {
      return (await response.json()) as ProblemDetails;
    } catch {
      return {};
    }
  }
  return {};
}

let csrfToken: string | null = null;

async function getCsrfToken(): Promise<string> {
  if (csrfToken) return csrfToken;
  const response = await fetch(`${API_BASE_URL}/api/v1/auth/antiforgery`, { credentials: "include" });
  if (!response.ok) throw new ApiError(response.status, await parseProblem(response));
  csrfToken = ((await response.json()) as { token: string }).token;
  return csrfToken;
}

/** Call after the signed-in user changes (login, 2FA login, logout). */
export function resetCsrfToken(): void {
  csrfToken = null;
}

type Method = "GET" | "POST" | "PATCH" | "PUT" | "DELETE";

async function request<T>(method: Method, path: string, body?: unknown, retried = false): Promise<T> {
  const headers: Record<string, string> = {};
  if (body !== undefined) headers["Content-Type"] = "application/json";
  if (method !== "GET") headers["X-XSRF-TOKEN"] = await getCsrfToken();

  const response = await fetch(`${API_BASE_URL}${path}`, {
    method,
    headers,
    credentials: "include",
    body: body === undefined ? undefined : JSON.stringify(body),
  });

  if (!response.ok) {
    const problem = await parseProblem(response);
    // A stale CSRF token (e.g. after the session changed in another tab): refresh once and retry.
    if (problem.code === "antiforgery_failed" && !retried) {
      resetCsrfToken();
      return request<T>(method, path, body, true);
    }
    throw new ApiError(response.status, problem);
  }

  if (response.status === 202 || response.status === 204) return undefined as T;
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

// ---------- Types (mirror the API DTOs) ----------

export type Role = "owner" | "admin" | "agent" | "viewer";

export type Membership = { organizationId: string; name: string; slug: string; role: Role };

export type Me = {
  id: string;
  email: string;
  fullName: string;
  locale: "bn" | "en";
  twoFactorEnabled: boolean;
  memberships: Membership[];
};

export type Organization = {
  id: string;
  name: string;
  slug: string;
  industry: string;
  timezone: string;
  currency: string;
  locale: "bn" | "en";
  status: string;
  myRole: Role;
};

export type Member = {
  id: string;
  userId: string;
  email: string;
  fullName: string;
  role: Role;
  status: string;
  joinedAt: string;
};

export type Invitation = { id: string; email: string; role: Role; expiresAt: string; createdAt: string };

// ---------- Endpoints ----------

export const api = {
  me: () => request<Me>("GET", "/api/v1/me"),

  register: (input: { fullName: string; email: string; password: string; locale: string }) =>
    request<void>("POST", "/api/v1/auth/register", input),
  verifyEmail: (userId: string, token: string) => request<void>("POST", "/api/v1/auth/verify-email", { userId, token }),
  resendVerification: (email: string) => request<void>("POST", "/api/v1/auth/resend-verification", { email }),
  login: (email: string, password: string) =>
    request<{ requiresTwoFactor: boolean }>("POST", "/api/v1/auth/login", { email, password }),
  loginTwoFactor: (code: string, useRecoveryCode: boolean) =>
    request<void>("POST", "/api/v1/auth/login/2fa", { code, useRecoveryCode }),
  logout: () => request<void>("POST", "/api/v1/auth/logout"),
  forgotPassword: (email: string) => request<void>("POST", "/api/v1/auth/forgot-password", { email }),
  resetPassword: (email: string, token: string, newPassword: string) =>
    request<void>("POST", "/api/v1/auth/reset-password", { email, token, newPassword }),

  twoFactorSetup: () => request<{ sharedKey: string; authenticatorUri: string }>("POST", "/api/v1/auth/2fa/setup"),
  twoFactorEnable: (code: string) => request<{ recoveryCodes: string[] }>("POST", "/api/v1/auth/2fa/enable", { code }),
  twoFactorDisable: (code: string) => request<void>("POST", "/api/v1/auth/2fa/disable", { code }),

  createOrganization: (input: { name: string; slug?: string; locale?: string }) =>
    request<Organization>("POST", "/api/v1/orgs", input),
  getOrganization: (orgId: string) => request<Organization>("GET", `/api/v1/orgs/${orgId}`),
  updateOrganization: (orgId: string, input: { name: string; timezone: string; locale: string }) =>
    request<Organization>("PATCH", `/api/v1/orgs/${orgId}`, input),
  transferOwnership: (orgId: string, memberId: string) =>
    request<void>("POST", `/api/v1/orgs/${orgId}/transfer-ownership`, { memberId }),

  listMembers: (orgId: string) => request<Member[]>("GET", `/api/v1/orgs/${orgId}/members`),
  changeMemberRole: (orgId: string, memberId: string, role: Role) =>
    request<Member>("PATCH", `/api/v1/orgs/${orgId}/members/${memberId}`, { role }),
  removeMember: (orgId: string, memberId: string) => request<void>("DELETE", `/api/v1/orgs/${orgId}/members/${memberId}`),

  listInvitations: (orgId: string) => request<Invitation[]>("GET", `/api/v1/orgs/${orgId}/invitations`),
  createInvitation: (orgId: string, email: string, role: Role) =>
    request<Invitation>("POST", `/api/v1/orgs/${orgId}/invitations`, { email, role }),
  revokeInvitation: (orgId: string, invitationId: string) =>
    request<void>("DELETE", `/api/v1/orgs/${orgId}/invitations/${invitationId}`),
  acceptInvitation: (token: string) =>
    request<{ organizationId: string; slug: string; role: Role }>("POST", "/api/v1/invitations/accept", { token }),
};
