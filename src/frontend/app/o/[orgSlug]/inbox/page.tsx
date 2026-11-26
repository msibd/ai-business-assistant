"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { MessagesSquare } from "lucide-react";
import { FormMessage } from "@/components/form";
import { Thread } from "@/components/inbox/thread";
import { Button } from "@/components/ui/button";
import { inboxApi, type Channel, type Conversation, type ConversationFilter } from "@/lib/api";
import { formatMoment, formatNumber, useI18n } from "@/lib/i18n";
import { AlertControls } from "@/components/inbox/alert-controls";
import { useInboxEvents } from "@/lib/inbox-realtime";
import { hasRole, useOrg } from "@/lib/org";
import { cn } from "@/lib/utils";

const FILTERS: ConversationFilter[] = ["open", "unread", "closed"];

/**
 * The shared inbox: Messenger conversations on the left, the chosen one on the right (one column on phones,
 * switched by the `?c=` query). Realtime events only say "conversation X changed"; data always comes from REST.
 */
export default function InboxPage() {
  const { t, locale, errorMessage } = useI18n();
  const l = t.inbox.list;
  const org = useOrg();
  const orgId = org.organizationId;
  const router = useRouter();
  const params = useSearchParams();
  const selectedId = params.get("c");

  const [filter, setFilter] = useState<ConversationFilter>("open");
  const [mine, setMine] = useState(false);
  const [items, setItems] = useState<Conversation[] | null>(null);
  const [channels, setChannels] = useState<Channel[] | null>(null);
  const [hasMore, setHasMore] = useState(false);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [selected, setSelected] = useState<Conversation | null>(null);
  const [versions, setVersions] = useState<Record<string, number>>({});

  const fetchList = useCallback(() => inboxApi.conversations(orgId, filter, mine), [orgId, filter, mine]);

  const reloadList = useCallback(async () => {
    try {
      const list = await fetchList();
      setItems(list);
      setHasMore(list.length >= 50);
      setLoadError(null);
    } catch (err) {
      setLoadError(err);
    }
  }, [fetchList]);

  useEffect(() => {
    let cancelled = false;
    Promise.all([fetchList(), inboxApi.channels(orgId)]).then(
      ([list, ch]) => {
        if (cancelled) return;
        setItems(list);
        setHasMore(list.length >= 50);
        setChannels(ch);
        setLoadError(null);
      },
      (err) => !cancelled && setLoadError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [fetchList, orgId]);

  // The selected conversation is loaded by id so a link (?c=) works even when it is not in the current filter.
  useEffect(() => {
    if (!selectedId) return;
    let cancelled = false;
    inboxApi.conversation(orgId, selectedId).then(
      (c) => !cancelled && setSelected(c),
      () => !cancelled && setSelected(null),
    );
    return () => {
      cancelled = true;
    };
  }, [orgId, selectedId, versions]);

  const live = useInboxEvents((changedId) => {
    void reloadList();
    if (changedId) setVersions((v) => ({ ...v, [changedId]: (v[changedId] ?? 0) + 1 }));
    else setVersions((v) => ({ ...v, "*": (v["*"] ?? 0) + 1 })); // reconnected: refresh everything
  });

  const loadMore = async () => {
    const last = items?.at(-1);
    if (!last) return;
    try {
      const more = await inboxApi.conversations(orgId, filter, mine, last.lastMessageAt);
      setItems([...(items ?? []), ...more]);
      setHasMore(more.length >= 50);
    } catch (err) {
      setLoadError(err);
    }
  };

  const open = (id: string | null) => router.replace(id ? `?c=${id}` : "?", { scroll: false });

  const onChanged = (updated: Conversation) => {
    setSelected(updated);
    setItems((list) => list?.map((c) => (c.id === updated.id ? updated : c)) ?? null);
  };

  const noChannel = channels !== null && channels.length === 0;
  const threadVersion = selectedId ? (versions[selectedId] ?? 0) + (versions["*"] ?? 0) : 0;

  return (
    <div className="flex h-[calc(100dvh-4.0625rem)] min-h-[28rem] overflow-hidden border-border bg-card sm:h-[calc(100dvh-6.0625rem)] sm:rounded-lg sm:border lg:h-[calc(100dvh-2rem)]">
      <section
        aria-label={l.title}
        className={cn("flex w-full min-w-0 flex-col border-border md:w-80 md:shrink-0 md:border-r", selectedId && "hidden md:flex")}
      >
        <div className="space-y-3 border-b border-border p-3">
          <div className="flex items-center justify-between gap-2">
            <h1 className="text-lg font-semibold">{l.title}</h1>
            <span className={cn("flex items-center gap-1.5 text-xs", live ? "text-muted-foreground" : "text-destructive")}>
              <span className={cn("size-2 rounded-full", live ? "bg-primary" : "bg-destructive")} aria-hidden />
              {live ? l.live : l.offline}
            </span>
          </div>
          <AlertControls />
          <div className="flex flex-wrap gap-1.5" role="group" aria-label={l.title}>
            {FILTERS.map((f) => (
              <Button key={f} size="sm" variant={filter === f ? "default" : "outline"} aria-pressed={filter === f} onClick={() => setFilter(f)}>
                {t.inbox.filters[f]}
              </Button>
            ))}
            {hasRole(org.role, "agent") && (
              <Button size="sm" variant={mine ? "default" : "outline"} aria-pressed={mine} onClick={() => setMine(!mine)}>
                {t.inbox.filters.mine}
              </Button>
            )}
          </div>
        </div>

        <div className="min-h-0 flex-1 overflow-y-auto">
          {loadError ? <div className="p-3"><FormMessage>{errorMessage(loadError)}</FormMessage></div> : null}
          {noChannel ? (
            <div className="space-y-3 p-4 text-sm text-muted-foreground">
              <p>{l.emptyNoChannel}</p>
              {hasRole(org.role, "admin") && (
                <Button render={<Link href={`/o/${org.slug}/channels`} />} nativeButton={false}>
                  {l.connectPage}
                </Button>
              )}
            </div>
          ) : items?.length === 0 ? (
            <p className="p-4 text-sm text-muted-foreground">{l.empty}</p>
          ) : (
            <ul>
              {items?.map((c) => (
                <li key={c.id}>
                  <button
                    type="button"
                    onClick={() => open(c.id)}
                    aria-current={c.id === selectedId || undefined}
                    className={cn(
                      "flex w-full flex-col gap-0.5 border-b border-border px-3 py-2.5 text-left hover:bg-muted",
                      c.id === selectedId && "bg-accent",
                    )}
                  >
                    <span className="flex items-baseline justify-between gap-2">
                      <span className={cn("truncate", c.unreadCount > 0 ? "font-semibold" : "font-medium")}>{c.customerName}</span>
                      <time dateTime={c.lastMessageAt} className="shrink-0 text-xs text-muted-foreground">
                        {formatMoment(locale, c.lastMessageAt)}
                      </time>
                    </span>
                    <span className="flex items-center justify-between gap-2">
                      <span className="truncate text-sm text-muted-foreground">{c.lastMessagePreview ?? ""}</span>
                      {c.unreadCount > 0 && (
                        <span className="shrink-0 rounded-full bg-marigold px-1.5 text-xs font-semibold text-foreground">
                          {formatNumber(locale, c.unreadCount)}
                        </span>
                      )}
                    </span>
                    <span className="truncate text-xs text-muted-foreground">{c.assignedName ?? l.unassigned}</span>
                  </button>
                </li>
              ))}
            </ul>
          )}
          {hasMore && (
            <div className="p-3">
              <Button variant="outline" className="w-full" onClick={loadMore}>{l.loadMore}</Button>
            </div>
          )}
        </div>
      </section>

      <section className={cn("min-w-0 flex-1", !selectedId && "hidden md:block")}>
        {selected && selected.id === selectedId ? (
          <Thread key={selected.id} conversation={selected} version={threadVersion} onBack={() => open(null)} onChanged={onChanged} />
        ) : (
          <div className="flex h-full flex-col items-center justify-center gap-2 p-6 text-center text-muted-foreground">
            <MessagesSquare className="size-8" aria-hidden />
            <p>{t.inbox.thread.choose}</p>
          </div>
        )}
      </section>
    </div>
  );
}
