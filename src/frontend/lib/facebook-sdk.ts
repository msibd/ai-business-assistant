// Minimal loader for Meta's JavaScript SDK, used only on the "connect a Page" screen.
// The browser gets a short-lived *user* token from Facebook Login and sends it to our API once; the API exchanges it,
// reads the Pages and stores their tokens encrypted. No Page token ever reaches the browser.

export const META_APP_ID = process.env.NEXT_PUBLIC_META_APP_ID ?? "";
const GRAPH_VERSION = process.env.NEXT_PUBLIC_META_GRAPH_VERSION ?? "v26.0";

/**
 * Minimum permissions: list the user's Pages (pages_show_list), subscribe our app to a Page (pages_manage_metadata),
 * read and answer Messenger messages (pages_messaging). Ask for nothing more: every extra permission is reviewed by Meta.
 */
export const PAGE_SCOPES = ["pages_show_list", "pages_messaging", "pages_manage_metadata"];

type LoginResponse = { status: string; authResponse?: { accessToken: string; grantedScopes?: string } | null };
type FacebookSdk = {
  init: (options: { appId: string; version: string; cookie: boolean; xfbml: boolean }) => void;
  login: (callback: (response: LoginResponse) => void, options: { scope: string; return_scopes: boolean; auth_type?: string }) => void;
};

declare global {
  interface Window {
    FB?: FacebookSdk;
    fbAsyncInit?: () => void;
  }
}

let loading: Promise<FacebookSdk> | null = null;

function loadSdk(): Promise<FacebookSdk> {
  if (loading) return loading;
  loading = new Promise<FacebookSdk>((resolve, reject) => {
    window.fbAsyncInit = () => {
      window.FB!.init({ appId: META_APP_ID, version: GRAPH_VERSION, cookie: false, xfbml: false });
      resolve(window.FB!);
    };
    const script = document.createElement("script");
    script.src = "https://connect.facebook.net/en_US/sdk.js";
    script.async = true;
    script.crossOrigin = "anonymous";
    script.onerror = () => {
      loading = null;
      reject(new Error("facebook_sdk_failed"));
    };
    document.body.appendChild(script);
  });
  return loading;
}

/**
 * Opens Facebook Login and resolves with the short-lived user token, or null when the user cancelled or
 * did not grant the Page permissions. `rerequest` asks again for permissions the user declined earlier.
 */
export async function loginForPages(rerequest = false): Promise<string | null> {
  const fb = await loadSdk();
  return new Promise((resolve) => {
    fb.login(
      (response) => {
        const auth = response.authResponse;
        if (response.status !== "connected" || !auth) return resolve(null);
        const granted = auth.grantedScopes?.split(",") ?? [];
        resolve(PAGE_SCOPES.every((s) => granted.includes(s)) ? auth.accessToken : null);
      },
      { scope: PAGE_SCOPES.join(","), return_scopes: true, ...(rerequest ? { auth_type: "rerequest" } : {}) },
    );
  });
}
