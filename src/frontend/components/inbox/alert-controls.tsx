"use client";

import { useState } from "react";
import { Bell, BellOff, MonitorSmartphone } from "lucide-react";
import { Button } from "@/components/ui/button";
import {
  desktopPermission,
  playChime,
  requestDesktopPermission,
  setSoundEnabled,
  soundEnabled,
  type DesktopPermission,
} from "@/lib/inbox-alerts";
import { useI18n } from "@/lib/i18n";

/** Sound on/off (remembered in this browser) and the one-time desktop notification permission. */
export function AlertControls() {
  const { t } = useI18n();
  const a = t.inbox.alerts;
  // The app renders only in the browser (components/providers.tsx), so these can be read on first render.
  const [sound, setSound] = useState(soundEnabled);
  const [desktop, setDesktop] = useState<DesktopPermission>(desktopPermission);

  const toggleSound = () => {
    const next = !sound;
    setSoundEnabled(next);
    setSound(next);
    if (next) playChime(); // a sample, so the person hears what it sounds like
  };

  return (
    <div className="flex flex-wrap gap-1.5">
      <Button size="sm" variant="outline" aria-pressed={sound} onClick={toggleSound}>
        {sound ? <Bell /> : <BellOff />}
        {sound ? a.soundOn : a.soundOff}
      </Button>
      {desktop === "default" && (
        <Button size="sm" variant="outline" onClick={async () => setDesktop(await requestDesktopPermission())}>
          <MonitorSmartphone />
          {a.enableDesktop}
        </Button>
      )}
      {desktop === "granted" && <span className="self-center text-xs text-muted-foreground">{a.desktopOn}</span>}
      {desktop === "denied" && <span className="self-center text-xs text-muted-foreground">{a.desktopBlocked}</span>}
    </div>
  );
}
