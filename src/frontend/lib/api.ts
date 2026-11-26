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

async function request<T>(
  method: Method,
  path: string,
  body?: unknown,
  retried = false,
  extraHeaders: Record<string, string> = {},
): Promise<T> {
  const headers: Record<string, string> = { ...extraHeaders };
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
      return request<T>(method, path, body, true, extraHeaders);
    }
    throw new ApiError(response.status, problem);
  }

  if (response.status === 202 || response.status === 204) return undefined as T;
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

// ---------- Types (mirror the API DTOs) ----------

export type Role = "owner" | "admin" | "agent" | "viewer";

export type Membership = { organizationId: string; name: string; slug: string; role: Role; memberId: string };

export type Me = {
  id: string;
  email: string;
  fullName: string;
  locale: "bn" | "en";
  twoFactorEnabled: boolean;
  memberships: Membership[];
  isPlatformAdmin: boolean;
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

// ----- Healthcare pack -----

export type Location = { id: string; name: string; address: string | null; mapUrl: string | null; phone: string | null; isActive: boolean };
export type LocationInput = { name: string; address?: string | null; mapUrl?: string | null; phone?: string | null };

export type Doctor = { id: string; name: string; title: string | null; qualifications: string | null; specialty: string | null; isActive: boolean };
export type DoctorInput = { name: string; title?: string | null; qualifications?: string | null; specialty?: string | null };

export type Service = {
  id: string;
  name: string;
  aliases: string[];
  feeFrom: number | null;
  feeTo: number | null;
  typicalVisits: number | null;
  isActive: boolean;
};
export type ServiceInput = { name: string; aliases?: string[]; feeFrom?: number | null; feeTo?: number | null; typicalVisits?: number | null };

export type Schedule = {
  id: string;
  doctorId: string;
  locationId: string;
  weekday: number;
  startTime: string;
  endTime: string;
  serialCapacity: number;
  feeNew: number | null;
  feeFollowUp: number | null;
  feeReport: number | null;
  validFrom: string;
  validTo: string | null;
};
export type ScheduleInput = Omit<Schedule, "id" | "doctorId">;
export type ScheduleChange = { schedule: Schedule | null; bookedSessionsKept: number };

export type OverrideKind = "closed" | "changed";
export type ScheduleOverride = {
  id: string;
  doctorId: string;
  locationId: string | null;
  date: string;
  kind: OverrideKind;
  startTime: string | null;
  endTime: string | null;
  serialCapacity: number | null;
  note: string | null;
};
export type OverrideInput = Omit<ScheduleOverride, "id">;
export type OverrideChange = { override: ScheduleOverride | null; affectedBookings: number };

export type Session = {
  id: string;
  doctorId: string;
  doctorName: string;
  locationId: string;
  locationName: string;
  date: string;
  startTime: string;
  endTime: string;
  capacity: number;
  booked: number;
  free: number;
  status: "open" | "closed" | "cancelled";
  feeNew: number | null;
  feeFollowUp: number | null;
  feeReport: number | null;
};

export type VisitType = "new" | "follow_up" | "report";
export type AppointmentStatus = "booked" | "arrived" | "seen" | "no_show" | "cancelled";

export type Appointment = {
  id: string;
  sessionId: string;
  date: string;
  startTime: string;
  endTime: string;
  doctorId: string;
  doctorName: string;
  locationId: string;
  locationName: string;
  serialNo: number;
  bookingCode: string;
  patientName: string;
  patientPhone: string;
  patientAge: number | null;
  visitType: VisitType;
  serviceId: string | null;
  serviceName: string | null;
  fee: number | null;
  status: AppointmentStatus;
  source: "ai" | "agent" | "walk_in";
  createdAt: string;
};

export type BookingInput = {
  sessionId: string;
  patientName: string;
  patientPhone: string;
  patientAge?: number | null;
  visitType: VisitType;
  serviceId?: string | null;
  walkIn: boolean;
};

const clinic = (orgId: string) => `/api/v1/orgs/${orgId}/clinic`;
const appointments = (orgId: string) => `/api/v1/orgs/${orgId}/appointments`;

export const clinicApi = {
  locations: (orgId: string) => request<Location[]>("GET", `${clinic(orgId)}/locations`),
  createLocation: (orgId: string, input: LocationInput) => request<Location>("POST", `${clinic(orgId)}/locations`, input),
  updateLocation: (orgId: string, id: string, input: LocationInput) => request<Location>("PUT", `${clinic(orgId)}/locations/${id}`, input),
  setLocationActive: (orgId: string, id: string, active: boolean) =>
    request<void>("POST", `${clinic(orgId)}/locations/${id}/${active ? "activate" : "deactivate"}`),

  doctors: (orgId: string) => request<Doctor[]>("GET", `${clinic(orgId)}/doctors`),
  createDoctor: (orgId: string, input: DoctorInput) => request<Doctor>("POST", `${clinic(orgId)}/doctors`, input),
  updateDoctor: (orgId: string, id: string, input: DoctorInput) => request<Doctor>("PUT", `${clinic(orgId)}/doctors/${id}`, input),
  setDoctorActive: (orgId: string, id: string, active: boolean) =>
    request<void>("POST", `${clinic(orgId)}/doctors/${id}/${active ? "activate" : "deactivate"}`),

  services: (orgId: string) => request<Service[]>("GET", `${clinic(orgId)}/services`),
  createService: (orgId: string, input: ServiceInput) => request<Service>("POST", `${clinic(orgId)}/services`, input),
  updateService: (orgId: string, id: string, input: ServiceInput) => request<Service>("PUT", `${clinic(orgId)}/services/${id}`, input),
  setServiceActive: (orgId: string, id: string, active: boolean) =>
    request<void>("POST", `${clinic(orgId)}/services/${id}/${active ? "activate" : "deactivate"}`),

  schedules: (orgId: string, doctorId: string) => request<Schedule[]>("GET", `${clinic(orgId)}/doctors/${doctorId}/schedules`),
  createSchedule: (orgId: string, doctorId: string, input: ScheduleInput) =>
    request<ScheduleChange>("POST", `${clinic(orgId)}/doctors/${doctorId}/schedules`, input),
  updateSchedule: (orgId: string, doctorId: string, id: string, input: ScheduleInput) =>
    request<ScheduleChange>("PUT", `${clinic(orgId)}/doctors/${doctorId}/schedules/${id}`, input),
  deleteSchedule: (orgId: string, doctorId: string, id: string) =>
    request<ScheduleChange>("DELETE", `${clinic(orgId)}/doctors/${doctorId}/schedules/${id}`),

  overrides: (orgId: string) => request<ScheduleOverride[]>("GET", `${clinic(orgId)}/overrides`),
  createOverride: (orgId: string, input: OverrideInput) => request<OverrideChange>("POST", `${clinic(orgId)}/overrides`, input),
  deleteOverride: (orgId: string, id: string) => request<OverrideChange>("DELETE", `${clinic(orgId)}/overrides/${id}`),

  sessions: (orgId: string, from: string, to?: string, doctorId?: string) => {
    const q = new URLSearchParams({ from, to: to ?? from });
    if (doctorId) q.set("doctorId", doctorId);
    return request<Session[]>("GET", `${clinic(orgId)}/sessions?${q}`);
  },
  setSessionOpen: (orgId: string, id: string, open: boolean) =>
    request<void>("POST", `${clinic(orgId)}/sessions/${id}/${open ? "reopen" : "close"}`),

  appointments: (orgId: string, date: string, doctorId?: string) => {
    const q = new URLSearchParams({ date });
    if (doctorId) q.set("doctorId", doctorId);
    return request<Appointment[]>("GET", `${appointments(orgId)}?${q}`);
  },
  book: (orgId: string, input: BookingInput) => request<Appointment>("POST", appointments(orgId), input),
  setStatus: (orgId: string, id: string, action: "arrived" | "seen" | "no-show") =>
    request<Appointment>("POST", `${appointments(orgId)}/${id}/${action}`),
  cancel: (orgId: string, id: string, reason: string | null) =>
    request<Appointment>("POST", `${appointments(orgId)}/${id}/cancel`, { reason }),
  reschedule: (orgId: string, id: string, sessionId: string) =>
    request<Appointment>("POST", `${appointments(orgId)}/${id}/reschedule`, { sessionId }),
};

// ----- Channels and inbox -----

export type ChannelStatus = "active" | "token_invalid" | "disconnected";
export type Channel = { id: string; provider: "facebook_page"; externalId: string; name: string; status: ChannelStatus; connectedAt: string };
export type AvailablePage = { id: string; name: string; canMessage: boolean; state: "available" | "connected_here" | "connected_elsewhere" };

export type ConversationFilter = "open" | "closed" | "unread";
export type Conversation = {
  id: string;
  customerId: string;
  customerName: string;
  channelId: string;
  channelName: string;
  status: "open" | "closed";
  handlingMode: string;
  assignedMemberId: string | null;
  assignedName: string | null;
  lastMessagePreview: string | null;
  lastMessageAt: string;
  unreadCount: number;
  canReply: boolean;
  replyWindowEndsAt: string | null;
  handoffReason: string | null;
};

export type MessageAttachment = { type: string; url: string | null };
export type ChatMessage = {
  id: string;
  direction: "inbound" | "outbound";
  senderType: "customer" | "ai" | "agent" | "page";
  senderName: string | null;
  text: string | null;
  attachments: MessageAttachment[];
  deliveryStatus: "queued" | "sent" | "failed" | "received";
  errorCode: string | null;
  sentAt: string;
  /** Messenger receipt for business messages: delivered to / read by the customer. */
  receipt: "delivered" | "read" | null;
};

export type Customer = {
  id: string;
  displayName: string;
  phone: string | null;
  notes: string | null;
  tags: string[];
  firstSeenAt: string;
  lastSeenAt: string;
};
export type CustomerInput = { displayName: string; phone: string | null; notes: string | null; tags: string[] };

const orgPath = (orgId: string) => `/api/v1/orgs/${orgId}`;

export const inboxApi = {
  channels: (orgId: string) => request<Channel[]>("GET", `${orgPath(orgId)}/channels`),
  availablePages: (orgId: string, userAccessToken: string) =>
    request<AvailablePage[]>("POST", `${orgPath(orgId)}/channels/facebook/available-pages`, { userAccessToken }),
  connectPages: (orgId: string, userAccessToken: string, pageIds: string[]) =>
    request<Channel[]>("POST", `${orgPath(orgId)}/channels/facebook/connect`, { userAccessToken, pageIds }),
  disconnect: (orgId: string, channelId: string) => request<void>("DELETE", `${orgPath(orgId)}/channels/${channelId}`),

  conversations: (orgId: string, filter: ConversationFilter, mine: boolean, before?: string) => {
    const q = new URLSearchParams({ status: filter });
    if (mine) q.set("mine", "true");
    if (before) q.set("before", before);
    return request<Conversation[]>("GET", `${orgPath(orgId)}/conversations?${q}`);
  },
  conversation: (orgId: string, id: string) => request<Conversation>("GET", `${orgPath(orgId)}/conversations/${id}`),
  unreadCount: (orgId: string) => request<{ count: number }>("GET", `${orgPath(orgId)}/conversations/unread-count`),
  messages: (orgId: string, id: string) => request<ChatMessage[]>("GET", `${orgPath(orgId)}/conversations/${id}/messages`),
  reply: (orgId: string, id: string, text: string, idempotencyKey: string) =>
    request<ChatMessage>("POST", `${orgPath(orgId)}/conversations/${id}/messages`, { text }, false, { "Idempotency-Key": idempotencyKey }),
  markRead: (orgId: string, id: string) => request<void>("POST", `${orgPath(orgId)}/conversations/${id}/read`),
  assign: (orgId: string, id: string, memberId: string | null) =>
    request<Conversation>("POST", `${orgPath(orgId)}/conversations/${id}/assign`, { memberId }),
  setOpen: (orgId: string, id: string, open: boolean) =>
    request<Conversation>("POST", `${orgPath(orgId)}/conversations/${id}/${open ? "reopen" : "close"}`),

  setHandling: (orgId: string, id: string, ai: boolean) =>
    request<Conversation>("POST", `${orgPath(orgId)}/conversations/${id}/${ai ? "return-to-ai" : "takeover"}`),

  customer: (orgId: string, id: string) => request<Customer>("GET", `${orgPath(orgId)}/customers/${id}`),
  updateCustomer: (orgId: string, id: string, input: CustomerInput) => request<Customer>("PUT", `${orgPath(orgId)}/customers/${id}`, input),
};

// ----- AI assistant -----

export type AiTone = "friendly" | "formal";
export type AiLanguageMode = "auto" | "bn" | "en";
export type OutsideHoursBehavior = "reply_normally" | "reply_and_inform_closed" | "handoff_only";
export type AiModelTier = "standard" | "advanced";
export type BookingMode = "instant" | "request";
export type BusinessHours = { weekday: number; start: string; end: string };

export type AiAgentSettings = {
  name: string;
  isEnabled: boolean;
  tone: AiTone;
  languageMode: AiLanguageMode;
  customInstructions: string | null;
  greetingMessage: string | null;
  clinicInfo: string | null;
  handoffKeywords: string[];
  businessHours: BusinessHours[];
  outsideHoursBehavior: OutsideHoursBehavior;
  modelTier: AiModelTier;
  bookingMode: BookingMode;
};
export type AiAgent = AiAgentSettings & { aiAvailable: boolean; updatedAt: string | null };

export type AiUsage = { month: string; replies: number; replyLimit: number; testMessages: number; testLimit: number; estimatedCostUsd: number };

export type AiTestLine = { role: "customer" | "assistant"; text: string };
export type AiTestResult = { reply: string; handoffReason: string | null; outcome: string; toolCalls: number; estimatedCostUsd: number };

export const aiApi = {
  agent: (orgId: string) => request<AiAgent>("GET", `${orgPath(orgId)}/ai/agent`),
  saveAgent: (orgId: string, settings: AiAgentSettings) => request<AiAgent>("PUT", `${orgPath(orgId)}/ai/agent`, settings),
  usage: (orgId: string) => request<AiUsage>("GET", `${orgPath(orgId)}/ai/usage`),
  test: (orgId: string, messages: AiTestLine[]) => request<AiTestResult>("POST", `${orgPath(orgId)}/ai/test`, { messages }),
};

// ----- Platform super admin (summaries only; no patient data) -----

export type VerificationStatus = "unverified" | "submitted" | "verified" | "rejected";
export type PlatformOrganization = {
  id: string;
  name: string;
  slug: string;
  industry: string;
  status: string;
  verificationStatus: VerificationStatus;
  createdAt: string;
  ownerName: string | null;
  ownerEmail: string | null;
  members: number;
  connectedPages: number;
  aiEnabled: boolean;
  aiRepliesThisMonth: number;
};
export type PlatformOrganizationDetail = {
  organization: PlatformOrganization;
  team: { fullName: string; email: string; role: Role; status: string }[];
  pages: { name: string; status: string; connectedAt: string }[];
  aiTestMessagesThisMonth: number;
  aiCostUsdThisMonth: number;
  conversations: number;
  appointments: number;
};
export type PlatformClient = {
  userId: string;
  fullName: string;
  email: string;
  organizations: { id: string; name: string; role: Role; verificationStatus: VerificationStatus }[];
};
export type PlatformStats = { organizations: number; verified: number; unverified: number; submitted: number; rejected: number; users: number };

export const adminApi = {
  stats: () => request<PlatformStats>("GET", "/api/v1/admin/stats"),
  organizations: (search: string, verification: VerificationStatus | "") => {
    const q = new URLSearchParams();
    if (search.trim()) q.set("search", search.trim());
    if (verification) q.set("verification", verification);
    return request<PlatformOrganization[]>("GET", `/api/v1/admin/organizations?${q}`);
  },
  organization: (id: string) => request<PlatformOrganizationDetail>("GET", `/api/v1/admin/organizations/${id}`),
  clients: (search: string) =>
    request<PlatformClient[]>("GET", `/api/v1/admin/clients${search.trim() ? `?search=${encodeURIComponent(search.trim())}` : ""}`),
};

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
