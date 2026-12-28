import { afterEach, describe, expect, it, vi } from "vitest";
import { runReportRequest } from "./reportRetry";

const scope = ["tenant-one", "user-one", "sprs", "Unclassified", { reviewerNotes: "private text" }];
const lost = async (key: string) => ({ data: null, error: key });
const success = async (key: string) => ({ data: key, error: null });

describe("pending report generation", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    sessionStorage.clear();
  });

  it("recovers after module reload without persisting request fields, then rotates on success", async () => {
    const first = await runReportRequest(scope, lost);
    expect(first.error).toMatch(/^[a-f0-9-]{36}$/);
    expect(sessionStorage.length).toBe(1);
    expect(sessionStorage.key(0)).toMatch(/^gccs\.pendingReport\.v1\.[0-9a-f]{64}$/);
    expect(sessionStorage.getItem(sessionStorage.key(0)!)).toBe(first.error);
    vi.resetModules();
    const reloaded = await import("./reportRetry");
    const retry = await reloaded.runReportRequest(scope, success);
    expect(retry.data).toBe(first.error);
    expect(sessionStorage.length).toBe(0);
    expect((await reloaded.runReportRequest(scope, success)).data).not.toBe(retry.data);
  });

  it("isolates actors, tenants, report types, classifications and filters", async () => {
    const first = await runReportRequest(scope, lost);
    for (const index of scope.keys()) {
      const changed = scope.map((value, i) => i === index ? "changed" : value);
      expect((await runReportRequest(changed, success)).data).not.toBe(first.error);
    }
    expect((await runReportRequest(scope, success)).data).toBe(first.error);
  });

  it("keeps the newer operation when a previous response arrives late", async () => {
    let finish!: () => void;
    const release = new Promise<void>(resolve => {
      finish = resolve;
    });
    let sent!: () => void;
    const pending = new Promise<void>(resolve => { sent = resolve; });
    const slow = runReportRequest(scope, async key => {
      sent();
      await release;
      return success(key);
    });
    await pending;
    const fast = await runReportRequest(scope, success);
    const next = await runReportRequest(scope, lost);
    finish();
    expect((await slow).data).toBe(fast.data);
    expect(next.error).not.toBe(fast.data);
    expect((await runReportRequest(scope, success)).data).toBe(next.error);
  });

  it("does not send if persistence fails or a pending key is invalid", async () => {
    const send = vi.fn(success);
    vi.stubGlobal("sessionStorage", {
      getItem: () => null,
      setItem: () => { throw new Error("quota"); }
    });
    expect((await runReportRequest(scope, send)).error).toContain("not sent");
    vi.unstubAllGlobals();
    await runReportRequest(scope, lost);
    sessionStorage.setItem(sessionStorage.key(0)!, "broken");
    expect((await runReportRequest(scope, send)).error).toContain("Invalid pending request");
    expect(send).not.toHaveBeenCalled();
  });
});
