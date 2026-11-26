"use client";

// Inbox alerts: a short chime made with the Web Audio API (no audio file, nothing to license or download) and
// optional desktop notifications. Preferences are per browser (localStorage).

const SOUND_KEY = "msi.inbox.sound";
const MIN_GAP_MS = 1500; // a burst of messages makes one sound, not five

let audio: AudioContext | null = null;
let lastPlayed = 0;

export function soundEnabled(): boolean {
  return typeof window !== "undefined" && window.localStorage.getItem(SOUND_KEY) !== "off";
}

export function setSoundEnabled(on: boolean): void {
  window.localStorage.setItem(SOUND_KEY, on ? "on" : "off");
}

/**
 * Browsers only allow sound after the person has interacted with the page. Call once at startup: the audio
 * context is created (or resumed) on the first click or key press, so later chimes can play.
 */
export function unlockAudioOnFirstGesture(): () => void {
  const unlock = () => {
    try {
      audio ??= new AudioContext();
      void audio.resume();
    } catch {
      // no Web Audio support: stay silent
    }
  };
  window.addEventListener("pointerdown", unlock, { once: true });
  window.addEventListener("keydown", unlock, { once: true });
  return () => {
    window.removeEventListener("pointerdown", unlock);
    window.removeEventListener("keydown", unlock);
  };
}

/** Two soft rising tones (~0.35 s). Plays only when enabled and the audio context is unlocked. */
export function playChime(): void {
  const now = Date.now();
  if (!soundEnabled() || !audio || audio.state !== "running" || now - lastPlayed < MIN_GAP_MS) return;
  lastPlayed = now;
  const t0 = audio.currentTime;
  for (const [i, freq] of [880, 1318.5].entries()) {
    const osc = audio.createOscillator();
    const gain = audio.createGain();
    osc.type = "sine";
    osc.frequency.value = freq;
    const start = t0 + i * 0.12;
    gain.gain.setValueAtTime(0.0001, start);
    gain.gain.exponentialRampToValueAtTime(0.18, start + 0.02);
    gain.gain.exponentialRampToValueAtTime(0.0001, start + 0.22);
    osc.connect(gain).connect(audio.destination);
    osc.start(start);
    osc.stop(start + 0.25);
  }
}

export type DesktopPermission = "granted" | "denied" | "default" | "unsupported";

export function desktopPermission(): DesktopPermission {
  return typeof window === "undefined" || !("Notification" in window) ? "unsupported" : Notification.permission;
}

export async function requestDesktopPermission(): Promise<DesktopPermission> {
  if (desktopPermission() === "unsupported") return "unsupported";
  return await Notification.requestPermission();
}

/**
 * Desktop notification while the app's tab is in the background. Shows the customer's name only — never the
 * message text, which could be private and read by others on a shared reception screen.
 */
export function showDesktopNotification(title: string, body: string, onClick: () => void): void {
  if (desktopPermission() !== "granted" || !document.hidden) return;
  const n = new Notification(title, { body, tag: "msi-inbox", silent: true });
  n.onclick = () => {
    window.focus();
    onClick();
    n.close();
  };
}
