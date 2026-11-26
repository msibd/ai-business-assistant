"use client";

import { useEffect, useRef, useState } from "react";
import { HubConnectionBuilder, HubConnectionState, LogLevel } from "@microsoft/signalr";
import { API_BASE_URL } from "@/lib/api";

/**
 * Subscribes to the organization's inbox events over SignalR (cookie auth, same as the REST API).
 * The hub only says *which* conversation changed; the page reloads the data through REST, so the hub never
 * carries message content and the REST authorization stays the single source of truth.
 * Returns whether the live connection is up, so the UI can tell the user when updates are paused.
 */
export function useInboxEvents(organizationId: string, onConversationChanged: (conversationId: string) => void): boolean {
  const [live, setLive] = useState(false);
  const handler = useRef(onConversationChanged);

  useEffect(() => {
    handler.current = onConversationChanged;
  }, [onConversationChanged]);

  useEffect(() => {
    const connection = new HubConnectionBuilder()
      .withUrl(`${API_BASE_URL}/hubs/inbox`, { withCredentials: true })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.None)
      .build();

    const join = async () => setLive(await connection.invoke<boolean>("JoinOrganization", organizationId));

    connection.on("conversationChanged", (id: string) => handler.current(id));
    connection.onreconnecting(() => setLive(false));
    connection.onreconnected(() => {
      // Groups are per connection, so join again after a reconnect, then catch up on anything missed.
      join().then(() => handler.current(""), () => setLive(false));
    });
    connection.onclose(() => setLive(false));

    let stopped = false;
    connection
      .start()
      .then(() => (stopped ? undefined : join()))
      .catch(() => setLive(false));

    return () => {
      stopped = true;
      if (connection.state !== HubConnectionState.Disconnected) void connection.stop();
    };
  }, [organizationId]);

  return live;
}
