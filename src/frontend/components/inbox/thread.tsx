"use client";

import { useCallback, useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { ArrowLeft, Bot, Check, CheckCheck, Paperclip, Send, UserRound } from "lucide-react";
import { toast } from "sonner";
import { Field, FormMessage } from "@/components/form";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { inboxApi, type ChatMessage, type Conversation, type Customer } from "@/lib/api";
import { format, formatMoment, useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";
import { cn } from "@/lib/utils";

const MAX_LENGTH = 2000;

/**
 * One conversation: messages, the reply box (only inside Messenger's 24-hour window) and the patient's details.
 * `version` changes whenever the realtime hub says this conversation changed, which triggers a reload.
 */
export function Thread({
  conversation,
  version,
  onBack,
  onChanged,
}: {
  conversation: Conversation;
  version: number;
  onBack: () => void;
  onChanged: (updated: Conversation) => void;
}) {
  const { t, locale, errorMessage } = useI18n();
  const it = t.inbox.thread;
  const org = useOrg();
  const canAct = hasRole(org.role, "agent");
  const [messages, setMessages] = useState<ChatMessage[] | null>(null);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [text, setText] = useState("");
  const [sending, setSending] = useState(false);
  const [busy, setBusy] = useState(false);
  const idempotencyKey = useRef<string | null>(null);
  const bottom = useRef<HTMLDivElement>(null);

  const id = conversation.id;
  const orgId = org.organizationId;

  useEffect(() => {
    let cancelled = false;
    inboxApi.messages(orgId, id).then(
      (m) => {
        if (cancelled) return;
        setMessages(m);
        setLoadError(null);
      },
      (err) => !cancelled && setLoadError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [orgId, id, version]);

  // Opening (or receiving a message in) the conversation marks it read; viewers can read too.
  const unread = conversation.unreadCount;
  useEffect(() => {
    if (unread > 0) void inboxApi.markRead(orgId, id).catch(() => undefined);
  }, [orgId, id, unread]);

  useEffect(() => {
    bottom.current?.scrollIntoView({ block: "end" });
  }, [messages]);

  const send = async (e?: FormEvent) => {
    e?.preventDefault();
    const body = text.trim();
    if (!body || sending) return;
    // One key per typed message: a retry after a network error cannot send it twice.
    idempotencyKey.current ??= crypto.randomUUID();
    setSending(true);
    try {
      const sent = await inboxApi.reply(orgId, id, body, idempotencyKey.current);
      setMessages((current) => [...(current ?? []).filter((m) => m.id !== sent.id), sent]);
      setText("");
      idempotencyKey.current = null;
    } catch (err) {
      toast.error(errorMessage(err));
    } finally {
      setSending(false);
    }
  };

  const onKeyDown = (e: KeyboardEvent<HTMLTextAreaElement>) => {
    if (e.key === "Enter" && !e.shiftKey && !e.nativeEvent.isComposing) {
      e.preventDefault();
      void send();
    }
  };

  const act = async (action: () => Promise<Conversation>) => {
    setBusy(true);
    try {
      onChanged(await action());
    } catch (err) {
      toast.error(errorMessage(err));
    } finally {
      setBusy(false);
    }
  };

  const mine = conversation.assignedMemberId === org.memberId;
  const aiHandling = conversation.handlingMode === "ai";
  const isOpen = conversation.status === "open";
  const tooLong = text.length > MAX_LENGTH;

  return (
    <div className="flex h-full min-h-0 flex-col">
      <header className="flex flex-wrap items-center gap-2 border-b border-border px-4 py-3">
        <Button variant="ghost" size="icon" className="md:hidden" onClick={onBack} aria-label={it.back}>
          <ArrowLeft />
        </Button>
        <div className="min-w-0 flex-1">
          <h2 className="truncate text-lg font-semibold">{conversation.customerName}</h2>
          <p className="truncate text-sm text-muted-foreground">
            {conversation.channelName}
            {conversation.assignedName ? ` · ${format(it.assignedTo, { name: conversation.assignedName })}` : ""}
          </p>
          <p className="mt-1 flex flex-wrap items-center gap-1.5 text-xs">
            <span
              className={cn(
                "inline-flex items-center gap-1 rounded-full px-2 py-0.5 font-medium",
                aiHandling ? "bg-accent text-accent-foreground" : "bg-muted text-muted-foreground",
              )}
            >
              {aiHandling ? <Bot className="size-3.5" aria-hidden /> : <UserRound className="size-3.5" aria-hidden />}
              {aiHandling ? t.ai.inbox.aiHandling : t.ai.inbox.humanHandling}
            </span>
            {!aiHandling && conversation.handoffReason && (
              <span className="rounded-full bg-marigold/25 px-2 py-0.5">
                {format(t.ai.inbox.reason, { reason: t.ai.reasons[conversation.handoffReason] ?? conversation.handoffReason })}
              </span>
            )}
          </p>
        </div>
        {canAct && (
          <div className="flex flex-wrap gap-2">
            <Button variant={aiHandling ? "default" : "outline"} size="sm" disabled={busy}
              onClick={() => act(() => inboxApi.setHandling(orgId, id, !aiHandling))}>
              {aiHandling ? t.ai.inbox.takeOver : t.ai.inbox.returnToAi}
            </Button>
            {mine ? (
              <Button variant="outline" size="sm" disabled={busy} onClick={() => act(() => inboxApi.assign(orgId, id, null))}>
                {it.release}
              </Button>
            ) : (
              <Button variant="outline" size="sm" disabled={busy} onClick={() => act(() => inboxApi.assign(orgId, id, org.memberId))}>
                {it.takeOver}
              </Button>
            )}
            <Button variant="outline" size="sm" disabled={busy} onClick={() => act(() => inboxApi.setOpen(orgId, id, !isOpen))}>
              {isOpen ? it.close : it.reopen}
            </Button>
          </div>
        )}
      </header>

      <div className="flex min-h-0 flex-1">
        <div className="flex min-w-0 flex-1 flex-col">
          <ol className="flex-1 space-y-3 overflow-y-auto px-4 py-4" aria-live="polite">
            {loadError ? <FormMessage>{errorMessage(loadError)}</FormMessage> : null}
            {messages?.map((m) => <Bubble key={m.id} message={m} />)}
            <div ref={bottom} />
          </ol>

          <div className="border-t border-border p-3">
            {!canAct ? (
              <p className="text-sm text-muted-foreground">{it.viewerNote}</p>
            ) : !isOpen ? (
              <p className="text-sm text-muted-foreground">{it.closedNote}</p>
            ) : !conversation.canReply ? (
              <p className="rounded-md bg-muted px-3 py-2 text-sm text-muted-foreground">{it.windowClosed}</p>
            ) : (
              <form onSubmit={send} className="grid gap-2">
                <label htmlFor="reply" className="sr-only">
                  {it.placeholder}
                </label>
                <textarea
                  id="reply"
                  value={text}
                  onChange={(e) => {
                    setText(e.target.value);
                    idempotencyKey.current = null;
                  }}
                  onKeyDown={onKeyDown}
                  rows={2}
                  placeholder={it.placeholder}
                  aria-invalid={tooLong || undefined}
                  className="min-h-16 w-full resize-y rounded-md border border-input bg-background px-3 py-2 text-base outline-none focus-visible:ring-2 focus-visible:ring-ring"
                />
                <div className="flex items-center justify-between gap-2">
                  <p className={cn("text-xs", tooLong ? "text-destructive" : "text-muted-foreground")}>
                    {tooLong
                      ? it.tooLong
                      : conversation.replyWindowEndsAt
                        ? format(it.windowEnds, { time: formatMoment(locale, conversation.replyWindowEndsAt) })
                        : ""}
                  </p>
                  <Button type="submit" disabled={sending || !text.trim() || tooLong}>
                    <Send />
                    {sending ? it.sending : it.send}
                  </Button>
                </div>
              </form>
            )}
          </div>
        </div>

        <CustomerPanel customerId={conversation.customerId} canEdit={canAct} />
      </div>
    </div>
  );
}

function Bubble({ message }: { message: ChatMessage }) {
  const { t, locale } = useI18n();
  const it = t.inbox.thread;
  const outbound = message.direction === "outbound";
  const who = message.senderType === "page" ? it.page : message.senderType === "ai" ? it.ai : message.senderName ?? it.you;

  return (
    <li className={cn("flex", outbound ? "justify-end" : "justify-start")}>
      <div
        className={cn(
          "max-w-[85%] rounded-2xl px-3.5 py-2 text-[0.95rem] leading-relaxed",
          outbound ? "rounded-br-sm bg-primary text-primary-foreground" : "rounded-bl-sm bg-muted text-foreground",
          message.deliveryStatus === "failed" && "ring-2 ring-destructive",
        )}
      >
        {message.text && <p className="whitespace-pre-wrap break-words">{message.text}</p>}
        {message.attachments.map((a, i) => (
          <p key={i} className="flex items-center gap-1 text-sm opacity-90">
            <Paperclip className="size-3.5" />
            {a.url ? (
              <a href={a.url} target="_blank" rel="noopener noreferrer nofollow" className="underline">
                {it.attachment} ({a.type})
              </a>
            ) : (
              `${it.attachment} (${a.type})`
            )}
          </p>
        ))}
        <p className={cn("mt-1 flex flex-wrap items-center gap-x-1 text-xs", outbound ? "text-primary-foreground/75" : "text-muted-foreground")}>
          {outbound && <span>{who} ·</span>}
          <time dateTime={message.sentAt}>{formatMoment(locale, message.sentAt)}</time>
          {message.deliveryStatus === "failed" && <span>· {it.failed}</span>}
          {message.deliveryStatus === "queued" && <span>· {it.sending}</span>}
          {outbound && message.deliveryStatus === "sent" && <ReceiptTicks receipt={message.receipt} />}
        </p>
      </div>
    </li>
  );
}

/** ✓ sent, ✓✓ delivered, highlighted ✓✓ read — the same convention customers know from Messenger/WhatsApp. */
function ReceiptTicks({ receipt }: { receipt: "delivered" | "read" | null }) {
  const { t } = useI18n();
  const it = t.inbox.thread;
  const label = receipt === "read" ? it.read : receipt === "delivered" ? it.delivered : it.sentTick;
  return (
    <span className={cn("inline-flex items-center", receipt === "read" && "font-semibold text-marigold")} title={label} aria-label={label}>
      {receipt ? <CheckCheck className="size-3.5" aria-hidden /> : <Check className="size-3.5" aria-hidden />}
    </span>
  );
}

function CustomerPanel({ customerId, canEdit }: { customerId: string; canEdit: boolean }) {
  const { t, locale, errorMessage } = useI18n();
  const c = t.inbox.customer;
  const org = useOrg();
  const [customer, setCustomer] = useState<Customer | null>(null);
  const [form, setForm] = useState({ displayName: "", phone: "", notes: "", tags: "" });
  const [saving, setSaving] = useState(false);

  const fill = useCallback((x: Customer) => {
    setCustomer(x);
    setForm({ displayName: x.displayName, phone: x.phone ?? "", notes: x.notes ?? "", tags: x.tags.join(", ") });
  }, []);

  useEffect(() => {
    let cancelled = false;
    inboxApi.customer(org.organizationId, customerId).then((x) => !cancelled && fill(x), () => undefined);
    return () => {
      cancelled = true;
    };
  }, [org.organizationId, customerId, fill]);

  const save = async (e: FormEvent) => {
    e.preventDefault();
    setSaving(true);
    try {
      fill(
        await inboxApi.updateCustomer(org.organizationId, customerId, {
          displayName: form.displayName.trim(),
          phone: form.phone.trim() || null,
          notes: form.notes.trim() || null,
          tags: form.tags.split(",").map((x) => x.trim()).filter(Boolean),
        }),
      );
      toast.success(c.saved);
    } catch (err) {
      toast.error(errorMessage(err));
    } finally {
      setSaving(false);
    }
  };

  if (!customer) return null;
  return (
    <aside className="hidden w-72 shrink-0 overflow-y-auto border-l border-border p-4 xl:block" aria-label={c.title}>
      <h3 className="mb-3 font-semibold">{c.title}</h3>
      <form onSubmit={save} className="grid gap-3">
        <Field label={c.name} value={form.displayName} disabled={!canEdit} required maxLength={100}
          onChange={(e) => setForm({ ...form, displayName: e.target.value })} />
        <Field label={c.phone} value={form.phone} disabled={!canEdit} inputMode="tel" maxLength={20}
          onChange={(e) => setForm({ ...form, phone: e.target.value })} />
        <div className="grid gap-1.5">
          <label htmlFor="customer-notes" className="text-sm font-medium">{c.notes}</label>
          <textarea id="customer-notes" rows={3} value={form.notes} disabled={!canEdit} maxLength={2000}
            onChange={(e) => setForm({ ...form, notes: e.target.value })}
            className="w-full rounded-md border border-input bg-background px-3 py-2 text-base outline-none focus-visible:ring-2 focus-visible:ring-ring" />
        </div>
        <Field label={c.tags} value={form.tags} disabled={!canEdit}
          onChange={(e) => setForm({ ...form, tags: e.target.value })} />
        {customer.tags.length > 0 && (
          <div className="flex flex-wrap gap-1">
            {customer.tags.map((tag) => <Badge key={tag} variant="secondary">{tag}</Badge>)}
          </div>
        )}
        <p className="text-xs text-muted-foreground">
          {c.firstSeen}: {formatMoment(locale, customer.firstSeenAt)}
        </p>
        {canEdit && <Button type="submit" disabled={saving}>{c.save}</Button>}
      </form>
    </aside>
  );
}
