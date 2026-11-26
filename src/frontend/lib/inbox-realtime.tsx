"use client";

import { createContext, useCallback, useContext, useEffect, useRef, useState, type ReactNode } from "react";
import { useRouter } from "next/navigation";
import { HubConnectionBuilder, HubConnectionState, LogLevel } from "@microsoft/signalr";
import { API_BASE_URL, inboxApi } from "@/lib/api";
import { format, useI18n } from "@/lib/i18n";
import { playChime, showDesktopNotification, unlockAudioOnFirstGesture } from "@/lib/inbox-alerts";

/** "" means "reconnected: refresh everything". */
type ChangeListener = (conversationId: string) => void;

type InboxRealtime = {
  live: boolean;
  unread: number;
  subscribe: (listener: ChangeListener) => () => void;
};

const InboxRealtimeContext = createContext<InboxRealtime | null>(null);

/**
 * One SignalR connection per open organization (cookie auth, same as REST), shared by every page: the inbox list
 * and thread refresh on events, the menu shows the unread badge, and new customer messages make a sound and — when
 * the tab is in the background — a desktop notification. The hub only says *which* conversation changed and the
 * customer's name; data always comes from REST, so authorization stays in one place.
 */
export function InboxRealtimeProvider({ organizationId, orgSlug, children }: { organizationId: string; orgSlug: string; children: ReactNode }) {
  const { t } = useI18n();
  const router = useRouter();
  const [live, setLive] = useState(false);
  const [unread, setUnread] = useState(0);
  const listeners = useRef(new Set<ChangeListener>());
  const texts = useRef(t);

  useEffect(() => {
    texts.current = t;
  }, [t]);

  const refreshUnread = useCallback(() => {
    inboxApi.unreadCount(organizationId).then((r) => setUnread(r.count), () => undefined);
  }, [organizationId]);

  useEffect(() => unlockAudioOnFirstGesture(), []);

  useEffect(() => {
    const connection = new HubConnectionBuilder()
      .withUrl(`${API_BASE_URL}/hubs/inbox`, { withCredentials: true })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.None)
      .build();

    const notify = (id: string) => listeners.current.forEach((l) => l(id));
    const join = async () => setLive(await connection.invoke<boolean>("JoinOrganization", organizationId));

    connection.on("conversationChanged", (id: string) => {
      notify(id);
      refreshUnread();
    });
    connection.on("customerMessage", (conversationId: string, customerName: string) => {
      playChime();
      showDesktopNotification(
        format(texts.current.inbox.alerts.title, { name: customerName }),
        texts.current.inbox.alerts.body,
        () => router.push(`/o/${orgSlug}/inbox?c=${conversationId}`),
      );
    });
    connection.onreconnecting(() => setLive(false));
    connection.onreconnected(() => {
      // Groups are per connection, so join again, then catch up on anything missed while offline.
      join().then(() => {
        notify("");
        refreshUnread();
      }, () => setLive(false));
    });
    connection.onclose(() => setLive(false));

    let stopped = false;
    connection
      .start()
      .then(() => (stopped ? undefined : join()))
      .catch(() => setLive(false));
    refreshUnread();

    return () => {
      stopped = true;
      if (connection.state !== HubConnectionState.Disconnected) void connection.stop();
    };
  }, [organizationId, orgSlug, refreshUnread, router]);

  // Tab title shows the unread count, so staff notice new messages from other tabs too.
  useEffect(() => {
    const base = document.title.replace(/^\(\d+\)\s/, "");
    document.title = unread > 0 ? `(${unread}) ${base}` : base;
  }, [unread]);

  const subscribe = useCallback((listener: ChangeListener) => {
    listeners.current.add(listener);
    return () => {
      listeners.current.delete(listener);
    };
  }, []);

  return <InboxRealtimeContext.Provider value={{ live, unread, subscribe }}>{children}</InboxRealtimeContext.Provider>;
}

export function useInboxRealtime(): InboxRealtime {
  const ctx = useContext(InboxRealtimeContext);
  if (!ctx) throw new Error("useInboxRealtime must be used inside InboxRealtimeProvider");
  return ctx;
}

/** Calls <paramref name="onChange"/> for every conversation change; returns whether live updates are on. */
export function useInboxEvents(onChange: ChangeListener): boolean {
  const { live, subscribe } = useInboxRealtime();
  const handler = useRef(onChange);
  useEffect(() => {
    handler.current = onChange;
  }, [onChange]);
  useEffect(() => subscribe((id) => handler.current(id)), [subscribe]);
  return live;
}
