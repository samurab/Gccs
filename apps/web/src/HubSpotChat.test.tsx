import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { HubSpotChat } from "./HubSpotChat";
import { shouldOfferHubSpotChat } from "./routing";

describe("HubSpotChat", () => {
  beforeEach(() => {
    const values = new Map<string, string>();
    Object.defineProperty(window, "localStorage", {
      configurable: true,
      value: {
        clear: () => values.clear(),
        getItem: (key: string) => values.get(key) ?? null,
        removeItem: (key: string) => values.delete(key),
        setItem: (key: string, value: string) => values.set(key, value),
      },
    });
    window.history.replaceState({}, "", "/");
    delete window.HubSpotConversations;
    delete window.hsConversationsOnReady;
    delete window.hsConversationsSettings;
    document.getElementById("hs-script-loader")?.remove();
  });

  afterEach(() => {
    cleanup();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it.each(["/", "/landing", "/demo"])("is offered on the public marketing route %s", (pathname) => {
    expect(shouldOfferHubSpotChat({ pathname })).toBe(true);
  });

  it.each(["/app", "/platform", "/platform/demo-requests", "/invitations/accept", "/demo-request-details"])(
    "is not offered on the protected or customer-detail route %s",
    (pathname) => {
      expect(shouldOfferHubSpotChat({ pathname })).toBe(false);
    },
  );

  it("offers chat on demand and keeps HubSpot unloaded before explicit consent", () => {
    render(<HubSpotChat />);

    const launcher = screen.getByRole("button", { name: "Chat with FeDril" });
    expect(launcher).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByRole("complementary")).not.toBeInTheDocument();
    expect(document.getElementById("hs-script-loader")).toBeNull();

    fireEvent.click(launcher);
    const heading = screen.getByRole("heading", { name: "FeDril chat" });
    expect(heading).toHaveFocus();
    expect(screen.getByText(/Do not share CUI, FCI, classified information/i)).toBeInTheDocument();
    expect(document.getElementById("hs-script-loader")).toBeNull();

    fireEvent.keyDown(heading, { key: "Escape" });
    expect(launcher).toHaveFocus();
    expect(launcher).toHaveAttribute("aria-expanded", "false");
  });

  it("hands off to the HubSpot widget after consent and keeps the opt-out available", () => {
    render(<HubSpotChat />);

    fireEvent.click(screen.getByRole("button", { name: "Chat with FeDril" }));
    fireEvent.click(screen.getByRole("button", { name: "Enable chat" }));

    const script = document.getElementById("hs-script-loader") as HTMLScriptElement;
    expect(script.src).toBe("https://js-na2.hs-scripts.com/247124975.js");
    expect(script.async).toBe(true);
    expect(window.localStorage.getItem("fedril.hubspot-chat-consent.v1")).toBe("accepted");
    expect(window.hsConversationsSettings).toEqual({ loadImmediately: false, disableAttachment: true });
    expect(screen.getByRole("status")).toHaveTextContent("Connecting");

    const on = vi.fn();
    const off = vi.fn();
    const load = vi.fn();
    window.HubSpotConversations = {
      on,
      off,
      widget: { load, open: vi.fn(), remove: vi.fn(), status: () => ({ loaded: false }) },
    };

    script.dispatchEvent(new Event("load"));
    window.hsConversationsOnReady?.[0]?.();
    expect(load).toHaveBeenCalledExactlyOnceWith({ widgetOpen: true });
    expect(on).toHaveBeenCalledExactlyOnceWith("widgetLoaded", expect.any(Function));

    const loaded = on.mock.calls[0][1];
    act(() => loaded());
    expect(off).toHaveBeenCalledWith("widgetLoaded", loaded);
    expect(screen.queryByRole("button", { name: "Chat with FeDril" })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Disable HubSpot chat" })).toBeInTheDocument();
  });

  it("persists a declined preference and lets the visitor reconsider", () => {
    render(<HubSpotChat />);

    const launcher = screen.getByRole("button", { name: "Chat with FeDril" });
    fireEvent.click(launcher);
    fireEvent.click(screen.getByRole("button", { name: "Not now" }));

    expect(window.localStorage.getItem("fedril.hubspot-chat-consent.v1")).toBe("declined");
    expect(document.getElementById("hs-script-loader")).toBeNull();
    expect(launcher).toHaveFocus();
    fireEvent.click(launcher);
    expect(screen.getByRole("button", { name: "Enable chat" })).toBeInTheDocument();
  });

  it("uses saved consent when asked to open chat and lets the visitor retry a failed load", () => {
    window.localStorage.setItem("fedril.hubspot-chat-consent.v1", "accepted");
    render(<HubSpotChat />);

    expect(document.getElementById("hs-script-loader")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Chat with FeDril" }));
    expect(screen.queryByRole("button", { name: "Enable chat" })).not.toBeInTheDocument();

    const firstScript = document.getElementById("hs-script-loader");
    expect(firstScript).not.toBeNull();
    fireEvent.error(firstScript!);
    expect(screen.getByRole("status")).toHaveTextContent("Chat is unavailable");
    expect(screen.getByRole("link", { name: "Request a demo" })).toHaveAttribute("href", "/demo#demo-cta-title");

    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(screen.getByRole("status")).toHaveTextContent("Connecting");
    expect(document.getElementById("hs-script-loader")).not.toBe(firstScript);
  });

  it("offers a fallback if the provider never loads a targeted widget", () => {
    vi.useFakeTimers();
    window.localStorage.setItem("fedril.hubspot-chat-consent.v1", "accepted");
    render(<HubSpotChat />);
    fireEvent.click(screen.getByRole("button", { name: "Chat with FeDril" }));

    act(() => vi.advanceTimersByTime(10_000));
    expect(screen.getByRole("status")).toHaveTextContent("Chat is unavailable");
    expect(window.hsConversationsOnReady).toHaveLength(0);
  });
});
