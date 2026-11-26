"use client";

import { useCallback, useEffect, useState } from "react";
import { toast } from "sonner";
import { FormMessage } from "@/components/form";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { inboxApi, type AvailablePage, type Channel } from "@/lib/api";
import { loginForPages, META_APP_ID } from "@/lib/facebook-sdk";
import { format, formatMoment, useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";

/** Admins connect the clinic's Facebook Pages here (Facebook Login → choose Pages → our API stores them). */
export default function ChannelsPage() {
  const { t, locale, errorMessage } = useI18n();
  const c = t.inbox.channels;
  const org = useOrg();
  const orgId = org.organizationId;
  const isAdmin = hasRole(org.role, "admin");

  const [channels, setChannels] = useState<Channel[] | null>(null);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [connecting, setConnecting] = useState(false);
  const [choice, setChoice] = useState<{ token: string; pages: AvailablePage[] } | null>(null);
  const [picked, setPicked] = useState<string[]>([]);
  const [saving, setSaving] = useState(false);
  const [removing, setRemoving] = useState<Channel | null>(null);

  const reload = useCallback(async () => {
    try {
      setChannels(await inboxApi.channels(orgId));
      setLoadError(null);
    } catch (err) {
      setLoadError(err);
    }
  }, [orgId]);

  useEffect(() => {
    let cancelled = false;
    inboxApi.channels(orgId).then(
      (ch) => !cancelled && setChannels(ch),
      (err) => !cancelled && setLoadError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [orgId]);

  const startConnect = async (rerequest = false) => {
    setConnecting(true);
    try {
      const token = await loginForPages(rerequest);
      if (!token) {
        toast.error(c.loginCancelled);
        return;
      }
      const pages = await inboxApi.availablePages(orgId, token);
      setChoice({ token, pages });
      setPicked(pages.filter((p) => p.state === "available" && p.canMessage).map((p) => p.id));
    } catch (err) {
      toast.error(errorMessage(err));
    } finally {
      setConnecting(false);
    }
  };

  const confirmConnect = async () => {
    if (!choice || picked.length === 0) return;
    setSaving(true);
    try {
      await inboxApi.connectPages(orgId, choice.token, picked);
      toast.success(c.connected);
      setChoice(null);
      await reload();
    } catch (err) {
      toast.error(errorMessage(err));
    } finally {
      setSaving(false);
    }
  };

  const disconnect = async () => {
    if (!removing) return;
    setSaving(true);
    try {
      await inboxApi.disconnect(orgId, removing.id);
      toast.success(c.disconnected);
      setRemoving(null);
      await reload();
    } catch (err) {
      toast.error(errorMessage(err));
    } finally {
      setSaving(false);
    }
  };

  if (!isAdmin) return <FormMessage>{t.errors.forbidden}</FormMessage>;

  return (
    <div className="space-y-6">
      <header className="space-y-2">
        <h1 className="text-2xl font-semibold">{c.title}</h1>
        <p className="max-w-prose text-muted-foreground">{c.intro}</p>
      </header>

      {!META_APP_ID ? (
        <FormMessage>{c.notConfigured}</FormMessage>
      ) : (
        <Button size="lg" disabled={connecting} onClick={() => startConnect()}>
          {connecting ? c.connecting : c.connect}
        </Button>
      )}

      {loadError ? <FormMessage>{errorMessage(loadError)}</FormMessage> : null}

      {channels?.length === 0 && <p className="text-muted-foreground">{c.empty}</p>}
      <ul className="grid gap-3">
        {channels?.map((ch) => (
          <li key={ch.id} className="flex flex-wrap items-center gap-3 rounded-lg border border-border bg-card p-4">
            <div className="min-w-0 flex-1">
              <p className="font-medium">{ch.name}</p>
              <p className="text-sm text-muted-foreground">{format(c.connectedAt, { date: formatMoment(locale, ch.connectedAt) })}</p>
              {ch.status === "token_invalid" && <p className="mt-1 text-sm text-destructive">{c.tokenInvalidHint}</p>}
            </div>
            <Badge variant={ch.status === "active" ? "secondary" : "destructive"}>{c.status[ch.status]}</Badge>
            {ch.status === "token_invalid" && META_APP_ID && (
              <Button variant="outline" size="sm" disabled={connecting} onClick={() => startConnect(true)}>
                {c.reconnect}
              </Button>
            )}
            <Button variant="ghost" size="sm" onClick={() => setRemoving(ch)}>
              {c.disconnect}
            </Button>
          </li>
        ))}
      </ul>

      <Dialog open={choice !== null} onOpenChange={(open) => !open && setChoice(null)}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>{c.choosePages}</DialogTitle>
          </DialogHeader>
          {choice?.pages.length === 0 ? (
            <p className="text-muted-foreground">{c.noPages}</p>
          ) : (
            <ul className="grid gap-2">
              {choice?.pages.map((p) => {
                const selectable = p.state !== "connected_elsewhere" && p.canMessage;
                const note =
                  p.state === "connected_elsewhere" ? c.connectedElsewhere
                  : p.state === "connected_here" ? c.connectedHere
                  : !p.canMessage ? c.cannotMessage
                  : null;
                return (
                  <li key={p.id}>
                    <label className="flex items-start gap-3 rounded-md border border-border p-3 has-[:disabled]:opacity-60">
                      <input
                        type="checkbox"
                        className="mt-1 size-4"
                        disabled={!selectable}
                        checked={picked.includes(p.id)}
                        onChange={(e) => setPicked(e.target.checked ? [...picked, p.id] : picked.filter((x) => x !== p.id))}
                      />
                      <span>
                        <span className="block font-medium">{p.name}</span>
                        {note && <span className="block text-sm text-muted-foreground">{note}</span>}
                      </span>
                    </label>
                  </li>
                );
              })}
            </ul>
          )}
          <DialogFooter>
            <Button variant="outline" onClick={() => setChoice(null)}>{t.clinic.common.cancel}</Button>
            <Button disabled={saving || picked.length === 0} onClick={confirmConnect}>{c.confirmConnect}</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      <Dialog open={removing !== null} onOpenChange={(open) => !open && setRemoving(null)}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>{c.disconnect}</DialogTitle>
            <DialogDescription>{removing ? format(c.disconnectConfirm, { name: removing.name }) : ""}</DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button variant="outline" onClick={() => setRemoving(null)}>{t.clinic.common.cancel}</Button>
            <Button variant="destructive" disabled={saving} onClick={disconnect}>{c.disconnect}</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  );
}
