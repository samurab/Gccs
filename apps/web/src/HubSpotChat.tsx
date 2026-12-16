import { MessageCircle } from "lucide-react";
import { useEffect, useRef, useState } from "react";

const hubSpotScriptId = "hs-script-loader";
const hubSpotScriptUrl = "https://js-na2.hs-scripts.com/247124975.js";
const preferenceStorageKey = "fedril.hubspot-chat-consent.v1";
const chatLoadTimeoutMs = 10_000;

type ChatPreference = "accepted" | "declined" | null;
type ChatState = "closed" | "consent" | "loading" | "ready" | "unavailable";
type HubSpotConversations = {
  widget: {
    load: (options: { widgetOpen: boolean }) => void;
    open: () => void;
    remove: () => void;
    status: () => { loaded: boolean };
  };
  on: (event: "widgetLoaded", listener: () => void) => void;
  off: (event: "widgetLoaded", listener: () => void) => void;
};

declare global {
  interface Window {
    HubSpotConversations?: HubSpotConversations;
    hsConversationsOnReady?: Array<() => void>;
    hsConversationsSettings?: { loadImmediately: boolean; disableAttachment: boolean };
  }
}

function readPreference(): ChatPreference {
  try {
    const value = window.localStorage.getItem(preferenceStorageKey);
    return value === "accepted" || value === "declined" ? value : null;
  } catch {
    return null;
  }
}

function writePreference(preference: Exclude<ChatPreference, null>) {
  try {
    window.localStorage.setItem(preferenceStorageKey, preference);
  } catch {
    // Storage can be unavailable in privacy modes. Consent still applies to this page load.
  }
}

function removeHubSpotChat() {
  window.HubSpotConversations?.widget.remove();
  document.getElementById(hubSpotScriptId)?.remove();
}

export function HubSpotChat() {
  const [preference, setPreference] = useState<ChatPreference>(readPreference);
  const [state, setState] = useState<ChatState>("closed");
  const launcher = useRef<HTMLButtonElement>(null);
  const panelHeading = useRef<HTMLHeadingElement>(null);
  const isPanelOpen = state === "consent" || state === "loading" || state === "unavailable";

  useEffect(() => {
    if (state !== "loading" || preference !== "accepted") {
      return;
    }

    let sdk: HubSpotConversations | undefined;
    const onWidgetLoaded = () => setState("ready");
    const onUnavailable = () => setState("unavailable");
    const openWidget = () => {
      if (sdk || !window.HubSpotConversations) {
        return;
      }

      sdk = window.HubSpotConversations;
      if (sdk.widget.status().loaded) {
        sdk.widget.open();
        onWidgetLoaded();
        return;
      }

      sdk.on("widgetLoaded", onWidgetLoaded);
      sdk.widget.load({ widgetOpen: true });
    };

    window.hsConversationsSettings = { loadImmediately: false, disableAttachment: true };
    const readyCallbacks = window.hsConversationsOnReady ?? [];
    readyCallbacks.push(openWidget);
    window.hsConversationsOnReady = readyCallbacks;

    let script = document.getElementById(hubSpotScriptId);
    const onScriptError = () => {
      script?.remove();
      onUnavailable();
    };

    if (!script) {
      const loader = document.createElement("script");
      loader.id = hubSpotScriptId;
      loader.src = hubSpotScriptUrl;
      loader.async = true;
      script = loader;
    }

    script.addEventListener("load", openWidget);
    script.addEventListener("error", onScriptError);
    const timeout = window.setTimeout(onUnavailable, chatLoadTimeoutMs);
    if (!script.isConnected) {
      document.body.append(script);
    }
    openWidget();

    return () => {
      window.clearTimeout(timeout);
      sdk?.off("widgetLoaded", onWidgetLoaded);
      const callbackIndex = readyCallbacks.indexOf(openWidget);
      if (callbackIndex >= 0) {
        readyCallbacks.splice(callbackIndex, 1);
      }
      script.removeEventListener("load", openWidget);
      script.removeEventListener("error", onScriptError);
    };
  }, [preference, state]);

  useEffect(() => {
    if (state === "consent" || state === "loading" || state === "unavailable") {
      panelHeading.current?.focus();
    }
  }, [state]);

  const closePanel = () => {
    setState("closed");
    launcher.current?.focus();
  };

  const chooseChat = (choice: Exclude<ChatPreference, null>) => {
    writePreference(choice);
    setPreference(choice);
    if (choice === "accepted") {
      setState("loading");
    } else {
      closePanel();
    }
  };

  const disableChat = () => {
    writePreference("declined");
    removeHubSpotChat();
    window.location.reload();
  };

  return (
    <>
      {state !== "ready" && (
        <div
          className="hubspot-chat"
          onKeyDown={(event) => {
            if (event.key === "Escape" && (state === "consent" || state === "unavailable")) {
              closePanel();
            }
          }}
        >
          <button
            ref={launcher}
            aria-controls={isPanelOpen ? "fedril-chat-panel" : undefined}
            aria-disabled={state === "loading"}
            aria-expanded={isPanelOpen}
            className="hubspot-chat__launcher"
            onClick={() => {
              if (state === "loading") {
                return;
              }
              if (isPanelOpen) {
                closePanel();
              } else {
                setState(preference === "accepted" ? "loading" : "consent");
              }
            }}
            type="button"
          >
            <MessageCircle aria-hidden="true" size={20} />
            Chat with FeDril
          </button>
          {isPanelOpen && (
            <aside id="fedril-chat-panel" className="hubspot-consent" aria-labelledby="fedril-chat-heading">
              <h2 id="fedril-chat-heading" ref={panelHeading} tabIndex={-1}>FeDril chat</h2>
              {state === "consent" && (
                <>
                  <p>
                    HubSpot receives page and interaction data and may use cookies. Do not share CUI, FCI,
                    classified information, credentials, or other sensitive content in chat.
                  </p>
                  <div className="hubspot-consent__actions">
                    <button className="hubspot-consent__accept" onClick={() => chooseChat("accepted")} type="button">
                      Enable chat
                    </button>
                    <button className="hubspot-consent__decline" onClick={() => chooseChat("declined")} type="button">
                      Not now
                    </button>
                  </div>
                </>
              )}
              {state === "loading" && <p role="status">Connecting to FeDril chat…</p>}
              {state === "unavailable" && (
                <>
                  <p role="status">Chat is unavailable right now.</p>
                  <div className="hubspot-consent__actions">
                    <button className="hubspot-consent__accept" onClick={() => setState("loading")} type="button">
                      Try again
                    </button>
                    <a href="/demo#demo-cta-title">Request a demo</a>
                  </div>
                </>
              )}
            </aside>
          )}
        </div>
      )}
      {preference === "accepted" && (
        <button className="hubspot-consent-settings" onClick={disableChat} type="button">
          Disable HubSpot chat
        </button>
      )}
    </>
  );
}
