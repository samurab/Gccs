import type { ApiMutationResult } from "./api";

// Save only an opaque key under a digest. Notes, filters and user details stay out of storage.
export async function runReportRequest<T>(
  scope: readonly unknown[],
  send: (key: string) => Promise<ApiMutationResult<T>>
): Promise<ApiMutationResult<T>> {
  let slot: string;
  let key: string;
  try {
    const bytes = new TextEncoder().encode(JSON.stringify(scope));
    const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", bytes));
    slot = "gccs.pendingReport.v1." + Array.from(digest, b => b.toString(16).padStart(2, "0")).join("");
    const pending = sessionStorage.getItem(slot);
    if (pending !== null && !/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(pending)) {
      return { data: null, error: "Invalid pending request. Check report history before starting again in a new tab." };
    }
    key = pending ?? crypto.randomUUID();
    if (!pending) sessionStorage.setItem(slot, key);
  } catch {
    return { data: null, error: "Report request not sent. Enable session storage in a secure browser and check report history before retrying." };
  }

  const result = await send(key);
  if (result.data) {
    try {
      // A late response must never clear a newer operation.
      if (sessionStorage.getItem(slot) === key) sessionStorage.removeItem(slot);
    } catch {
      // The report committed. Keep its successful result even if the tab now blocks storage.
    }
  }
  return result;
}
