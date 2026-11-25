"use client";

import { useCallback, useEffect, useState, type FormEvent } from "react";
import { useRouter } from "next/navigation";
import { toast } from "sonner";
import { Field, FormMessage } from "@/components/form";
import { NativeSelect } from "@/components/native-select";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { api, ApiError, type Invitation, type Member, type Role } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { format, useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";

const ASSIGNABLE: Exclude<Role, "owner">[] = ["admin", "agent", "viewer"];

export default function TeamPage() {
  const { t, locale, errorMessage } = useI18n();
  const org = useOrg();
  const { me, refresh } = useAuth();
  const router = useRouter();
  const isOwner = org.role === "owner";
  const isAdmin = hasRole(org.role, "admin");

  const [members, setMembers] = useState<Member[] | null>(null);
  const [invitations, setInvitations] = useState<Invitation[]>([]);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [inviteOpen, setInviteOpen] = useState(false);
  const [transferTarget, setTransferTarget] = useState<Member | null>(null);

  const fetchTeam = useCallback(
    () => Promise.all([api.listMembers(org.organizationId), api.listInvitations(org.organizationId)]),
    [org.organizationId],
  );

  /** Reloads after an action (called from event handlers). */
  const load = useCallback(async () => {
    try {
      const [m, i] = await fetchTeam();
      setMembers(m);
      setInvitations(i);
      setLoadError(null);
    } catch (err) {
      setLoadError(err);
    }
  }, [fetchTeam]);

  useEffect(() => {
    if (!isAdmin) return;
    let cancelled = false;
    fetchTeam().then(
      ([m, i]) => {
        if (cancelled) return;
        setMembers(m);
        setInvitations(i);
      },
      (err) => !cancelled && setLoadError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [isAdmin, fetchTeam]);

  async function run(action: () => Promise<unknown>, success: string) {
    try {
      await action();
      toast.success(success);
      await load();
    } catch (err) {
      toast.error(errorMessage(err));
    }
  }

  async function removeMember(member: Member) {
    const isSelf = member.userId === me?.id;
    try {
      await api.removeMember(org.organizationId, member.id);
      toast.success(t.team.removed);
      if (isSelf) {
        await refresh();
        router.replace("/");
      } else {
        await load();
      }
    } catch (err) {
      toast.error(errorMessage(err));
    }
  }

  if (!isAdmin) {
    return <FormMessage>{t.team.noAccess}</FormMessage>;
  }

  const date = (iso: string) =>
    new Intl.DateTimeFormat(locale === "bn" ? "bn-BD" : "en-GB", { dateStyle: "medium" }).format(new Date(iso));

  const canRemove = (member: Member) =>
    member.role !== "owner" && (member.userId === me?.id || isOwner || (member.role === "agent" || member.role === "viewer"));

  return (
    <section>
      <div className="mb-6 flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold tracking-tight">{t.team.title}</h1>
        <Button size="lg" className="h-10 px-4 text-base" onClick={() => setInviteOpen(true)}>
          {t.team.invite}
        </Button>
      </div>

      {loadError ? <FormMessage>{errorMessage(loadError)}</FormMessage> : null}
      {!members && !loadError && <p className="text-muted-foreground">{t.common.loading}</p>}

      {members && (
        <div className="overflow-x-auto rounded-lg border bg-card">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t.common.fullName}</TableHead>
                <TableHead>{t.team.role}</TableHead>
                <TableHead className="text-right">
                  <span className="sr-only">Actions</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {members.map((member) => {
                const isSelf = member.userId === me?.id;
                return (
                  <TableRow key={member.id}>
                    <TableCell>
                      <div className="font-medium">
                        {member.fullName}
                        {isSelf && <span className="ml-2 text-sm font-normal text-muted-foreground">({t.team.you})</span>}
                      </div>
                      <div className="text-sm text-muted-foreground">{member.email}</div>
                    </TableCell>
                    <TableCell>
                      {isOwner && member.role !== "owner" ? (
                        <select
                          aria-label={`${t.team.role}: ${member.fullName}`}
                          value={member.role}
                          onChange={(e) =>
                            run(() => api.changeMemberRole(org.organizationId, member.id, e.target.value as Role), t.team.roleChanged)
                          }
                          className="h-9 rounded-md border border-input bg-card px-2"
                        >
                          {ASSIGNABLE.map((r) => (
                            <option key={r} value={r}>
                              {t.common.roles[r]}
                            </option>
                          ))}
                        </select>
                      ) : (
                        <Badge variant={member.role === "owner" ? "default" : "secondary"}>{t.common.roles[member.role]}</Badge>
                      )}
                    </TableCell>
                    <TableCell className="text-right">
                      <div className="flex justify-end gap-2">
                        {isOwner && !isSelf && (
                          <Button variant="ghost" onClick={() => setTransferTarget(member)}>
                            {t.team.makeOwner}
                          </Button>
                        )}
                        {canRemove(member) && (
                          <Button variant="destructive" onClick={() => removeMember(member)}>
                            {isSelf ? t.team.leave : t.team.remove}
                          </Button>
                        )}
                      </div>
                    </TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        </div>
      )}

      <h2 className="mt-10 mb-3 text-lg font-semibold">{t.team.pending}</h2>
      {invitations.length === 0 ? (
        <p className="text-muted-foreground">{t.team.noPending}</p>
      ) : (
        <ul className="divide-y rounded-lg border bg-card">
          {invitations.map((invitation) => (
            <li key={invitation.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
              <div>
                <div className="font-medium">{invitation.email}</div>
                <div className="text-sm text-muted-foreground">
                  {t.common.roles[invitation.role]}, {t.team.expires} {date(invitation.expiresAt)}
                </div>
              </div>
              <Button variant="outline" onClick={() => run(() => api.revokeInvitation(org.organizationId, invitation.id), t.team.revoked)}>
                {t.team.revoke}
              </Button>
            </li>
          ))}
        </ul>
      )}

      <InviteDialog open={inviteOpen} onOpenChange={setInviteOpen} isOwner={isOwner} onInvited={load} />

      <Dialog open={transferTarget !== null} onOpenChange={(open) => !open && setTransferTarget(null)}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>{t.team.transferTitle}</DialogTitle>
            <DialogDescription>{format(t.team.transferBody, { name: transferTarget?.fullName ?? "" })}</DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button variant="outline" onClick={() => setTransferTarget(null)}>
              {t.common.cancel}
            </Button>
            <Button
              onClick={async () => {
                const target = transferTarget;
                setTransferTarget(null);
                if (!target) return;
                try {
                  await api.transferOwnership(org.organizationId, target.id);
                  toast.success(t.team.transferred);
                  await refresh();
                  await load();
                } catch (err) {
                  toast.error(errorMessage(err));
                }
              }}
            >
              {t.team.transferConfirm}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </section>
  );
}

function InviteDialog({
  open,
  onOpenChange,
  isOwner,
  onInvited,
}: {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  isOwner: boolean;
  onInvited: () => Promise<void>;
}) {
  const { t, errorMessage } = useI18n();
  const org = useOrg();
  const [email, setEmail] = useState("");
  const [role, setRole] = useState<Exclude<Role, "owner">>("agent");
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await api.createInvitation(org.organizationId, email, role);
      toast.success(t.team.sent);
      setEmail("");
      onOpenChange(false);
      await onInvited();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  const roles = isOwner ? ASSIGNABLE : ASSIGNABLE.filter((r) => r !== "admin");

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <form onSubmit={onSubmit} className="grid gap-4" noValidate>
          <DialogHeader>
            <DialogTitle>{t.team.inviteTitle}</DialogTitle>
            <DialogDescription>{t.team.inviteHint}</DialogDescription>
          </DialogHeader>
          <Field
            label={t.common.email}
            type="email"
            required
            autoComplete="off"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            error={error instanceof ApiError ? error.fieldError("email") : undefined}
          />
          <NativeSelect
            label={t.team.role}
            hint={t.team.roleHelp[role]}
            value={role}
            onChange={(e) => setRole(e.target.value as Exclude<Role, "owner">)}
          >
            {roles.map((r) => (
              <option key={r} value={r}>
                {t.common.roles[r]}
              </option>
            ))}
          </NativeSelect>
          <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
          <DialogFooter>
            <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
              {t.common.cancel}
            </Button>
            <Button type="submit" disabled={busy}>
              {t.team.send}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
