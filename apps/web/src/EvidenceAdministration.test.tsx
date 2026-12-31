import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { EvidenceAdministration } from "./EvidenceAdministration";
import { parsePolicy } from "./lib/customerHeldEvidence";

const binding = "A".repeat(64);
const active = {
  status: "Active", mode: "ManualLookup", revision: 1, binding,
  expiresAt: new Date(Date.now() + 3600000).toISOString(), reconfirmationCount: 1,
  canRequest: true, canSuspend: true, canApprove: false, history: [], pending: null
};
const pending = {
  id: "7cc29939-cb17-4a87-a21d-773734b66b4b", proposedExpiry: new Date(Date.now() + 30 * 86400000).toISOString(),
  decisionDeadline: active.expiresAt, requestedByMe: true, canWithdraw: true, requesterName: "Synthetic requester"
};
const requested = { ...active, canRequest: false, pending };
const api = vi.fn<typeof fetch>();
afterEach(() => { cleanup(); vi.unstubAllGlobals(); api.mockReset(); });

function open(response: Response) {
  vi.stubGlobal("fetch", api.mockResolvedValueOnce(response));
  render(<EvidenceAdministration />);
  fireEvent.click(screen.getByText("Check authorization"));
}

it("warns before expiry and never lets the requester approve", async () => {
  open(Response.json(active));
  await screen.findByText("Manual lookup");
  expect(screen.getByText(/expires within seven days/)).toBeVisible();
  fireEvent.click(screen.getByText("Request 30-day renewal"));
  expect(api).toHaveBeenCalledTimes(1);
  api.mockResolvedValueOnce(new Response(null, { status: 204 })).mockResolvedValueOnce(Response.json(requested));
  fireEvent.click(screen.getByText("Confirm · Request 30-day renewal"));
  await screen.findByText(/Another Owner or Admin/);
  expect(screen.queryByText("Approve renewal")).toBeNull();
  expect(api.mock.calls[1][1]?.body).toBe(JSON.stringify({ binding }));
});

it("confirms only the exact pending request and refreshes the scoped history", async () => {
  open(Response.json({ ...requested, mode: "ApprovedPortal", canApprove: true, pending: { ...pending, requestedByMe: false, canWithdraw: false } }));
  await screen.findByText("Approved portal configured");
  fireEvent.click(screen.getByText("Approve renewal"));
  api.mockResolvedValueOnce(new Response(null, { status: 204 })).mockResolvedValueOnce(Response.json({
    ...active, mode: "ApprovedPortal", revision: 2, canRequest: false, expiresAt: pending.proposedExpiry,
    history: [{ action: "Approved", actorName: "Synthetic approver", occurredAt: active.expiresAt, expiresAt: pending.proposedExpiry }]
  }));
  fireEvent.click(screen.getByText("Confirm · Approve renewal"));
  await screen.findByText(/Revision 2/);
  expect(api.mock.calls[1][1]?.body).toBe(JSON.stringify({ binding, requestId: pending.id }));
  expect(screen.queryByText(/sharepoint/i)).toBeNull();
  expect(screen.getByText(/Renewal approved. New expiration/)).toBeVisible();
  expect(screen.getByText(/Renewal opens seven days/)).toBeVisible();
  expect(screen.queryByText("Request 30-day renewal")).toBeNull();
  fireEvent.click(screen.getByText(/Administration history/));
  expect(screen.getByText("Synthetic approver")).toBeVisible();
});

it("cancels suspension without submitting and clears actions on a stale response", async () => {
  open(Response.json({ ...active, status: "Expired", expiresAt: new Date(0).toISOString() }));
  await screen.findByText(/Evidence access is paused/);
  fireEvent.click(screen.getByText("Suspend integration"));
  fireEvent.click(screen.getByText("Cancel"));
  expect(api).toHaveBeenCalledTimes(1);
  fireEvent.click(screen.getByText("Suspend integration"));
  api.mockResolvedValueOnce(new Response(null, { status: 409 }));
  fireEvent.click(screen.getByText("Confirm · Suspend integration"));
  await screen.findByText(/Refresh before trying again/);
  expect(screen.queryByText("Suspend integration")).toBeNull();
});

it("fails closed for denied or contradictory permissions", async () => {
  open(new Response(null, { status: 403 }));
  await screen.findByText(/is unavailable/);
  expect(screen.queryByText("Request 30-day renewal")).toBeNull();
  expect(() => parsePolicy({ ...requested, canApprove: true })).toThrow();
  expect(() => parsePolicy({ ...active, canSuspend: undefined })).toThrow();
  expect(() => parsePolicy({ ...active, mode: "Unknown" })).toThrow();
  expect(() => parsePolicy({ ...active, status: "Suspended" })).toThrow();
});

it.each(["ManualLookup", "ApprovedPortal"])("withdraws only the exact outstanding proposal in %s", async mode => {
  open(Response.json({ ...requested, mode, expiresAt: pending.proposedExpiry }));
  await screen.findByText("Synthetic requester");
  expect(screen.getByText(/early request cannot be approved/)).toBeVisible();
  fireEvent.click(screen.getByText("Withdraw request"));
  expect(screen.getByText("Suspend integration")).toBeDisabled();
  fireEvent.click(screen.getByText("Cancel"));
  expect(screen.getByText("Suspend integration")).toBeEnabled();
  expect(api).toHaveBeenCalledTimes(1);
  fireEvent.click(screen.getByText("Withdraw request"));
  api.mockResolvedValueOnce(new Response(null, {status: 204})).mockResolvedValueOnce(Response.json({
    ...active, mode, canRequest: false, expiresAt: pending.proposedExpiry,
    history: [{ action: "Withdrawn", actorName: "Synthetic requester", occurredAt: active.expiresAt, expiresAt: null }]
  }));
  fireEvent.click(screen.getByText("Confirm · Withdraw request"));
  await screen.findByText(/Request withdrawn/);
  expect(api.mock.calls[1][0]).toMatch(/administration\/withdraw$/);
  expect(api.mock.calls[1][1]?.body).toBe(JSON.stringify({ binding, requestId: pending.id }));
  expect(screen.queryByText("Withdraw request")).toBeNull();
  expect(screen.queryByText("Request 30-day renewal")).toBeNull();
});

it("retains suspension for an approver and rejects contradictory withdrawal permissions", async () => {
  const proposal = { ...pending, requestedByMe: false, canWithdraw: false };
  open(Response.json({ ...requested, pending: proposal, canApprove: true }));
  await screen.findByText("Approve renewal");
  expect(screen.queryByText("Withdraw request")).toBeNull();
  expect(screen.getByText("Suspend integration")).toBeEnabled();
  fireEvent.click(screen.getByText("Approve renewal"));
  fireEvent.click(screen.getByText("Cancel"));
  expect(screen.getByText("Suspend integration")).toBeEnabled();
  expect(() => parsePolicy({ ...requested, pending: { ...proposal, canWithdraw: true } })).toThrow();
  expect(() => parsePolicy({ ...requested, pending: { ...pending, canWithdraw: undefined } })).toThrow();
});

const host = "synthetic.sharepoint.us";
const url = "https://" + host + "/sites/Lookup/SitePages/Index.aspx";
const portal = { host, currentUrl: null, pending: null, canRequest: true };
const setup = { ...active, mode: "PortalSetup", status: "Unconfigured", canRequest: false, canSuspend: false, portal };
const proposal = { url, id: pending.id, requesterName: "Test admin", decisionDeadline: active.expiresAt,
  canReject: true, canApprove: true, canWithdraw: false };

it("validates the tenant host and exact page locally and invalidates validation on edits", async () => {
  open(Response.json(setup));
  await screen.findByLabelText("Portal URL");
  const edit = (value: string) => fireEvent.change(screen.getByLabelText("Portal URL"), { target: { value } });
  const validate = () => fireEvent.click(screen.getByText("Validate URL"));
  for (const invalid of [url + "?id=opaque", url.replace("synthetic", "other"), url + "#fragment", url + "/file"]) {
    edit(invalid);
    validate();
    expect(screen.queryByText("Request portal approval")).toBeNull();
  }
  edit(url);
  validate();
  fireEvent.click(screen.getByText("Request portal approval"));
  fireEvent.click(screen.getByText("Cancel"));
  edit(url.replace("Index", "New"));
  expect(screen.queryByText("Request portal approval")).toBeNull();
  edit(url);
  validate();
  fireEvent.click(screen.getByText("Request portal approval"));
  expect(api).toHaveBeenCalledTimes(1);
  api.mockResolvedValueOnce(new Response(null, { status: 204 })).mockResolvedValueOnce(Response.json({
    ...setup, portal: { ...portal, canRequest: false, pending: { ...proposal, canApprove: false, canReject: false, canWithdraw: true } }
  }));
  fireEvent.click(screen.getByText("Confirm · Request portal approval"));
  await screen.findByText("Withdraw portal request");
  expect(JSON.parse(api.mock.calls[1][1]?.body as string)).toEqual({ binding, url });
  expect(screen.queryByText("Approve portal")).toBeNull();
  expect(screen.queryByText("Request 30-day renewal")).toBeNull();
});

it("shows the exact destination as text and sends only the decision ID and binding", async () => {
  open(Response.json({ ...setup, portal: { ...portal, pending: proposal, canRequest: false } }));
  expect(await screen.findByText(url)).toBeVisible();
  expect(screen.queryByRole("link")).toBeNull();
  expect(screen.getByText("Reject portal")).toBeEnabled();
  fireEvent.click(screen.getByText("Approve portal"));
  api.mockResolvedValueOnce(new Response(null, { status: 204 })).mockResolvedValueOnce(Response.json({
    ...active, mode: "ApprovedPortal", revision: 2, portal: { ...portal, currentUrl: url }
  }));
  fireEvent.click(screen.getByText("Confirm · Approve portal"));
  await screen.findByText("Active · Revision 2");
  expect(JSON.parse(api.mock.calls[1][1]?.body as string)).toEqual({ binding, requestId: proposal.id });
  expect(screen.queryByText("Approve portal")).toBeNull();
});

it("rejects malformed and conflicting portal permissions", () => {
  for (const row of [{ ...proposal, canWithdraw: true }, { ...proposal, url: url.replace(host, "unknown.sharepoint.us") },
    { ...proposal, canApprove: "true" }])
    expect(() => parsePolicy({ ...setup, portal: { ...portal, pending: row, canRequest: false } })).toThrow();
  expect(() => parsePolicy({ ...active, portal })).toThrow();
});

const waitingPortal = { ...setup, portal: { ...portal, canRequest: false, pending: {
  ...proposal, canApprove: false, canReject: false, canWithdraw: true
} } };

it("rechecks an approval on focus and invalidates a stale withdrawal prompt", async () => {
  open(Response.json(waitingPortal));
  fireEvent.click(await screen.findByText("Withdraw portal request"));
  api.mockResolvedValueOnce(Response.json({ ...active, revision: 2, mode: "ApprovedPortal",
    portal: { ...portal, currentUrl: url } }));
  fireEvent.focus(window);
  expect(await screen.findByText("Active · Revision 2")).toBeVisible();
  expect(screen.queryByText("Confirm · Withdraw portal request")).toBeNull();
  expect(screen.getByText(url)).toBeVisible();
  expect(api.mock.calls.map(call => call[1]?.method)).toEqual(["GET", "GET"]);
});

it("refreshes a same-revision rejection from an open notification without navigation", async () => {
  open(Response.json(waitingPortal));
  await screen.findByText("Withdraw portal request");
  api.mockResolvedValueOnce(Response.json({ ...setup, history: [
    { action: "PortalRejected", actorName: "Another owner", occurredAt: active.expiresAt, expiresAt: null }
  ] }));
  fireEvent(window, new Event("fedril:evidence-notification-opened"));
  expect(await screen.findByLabelText("Portal URL")).toHaveValue("");
  expect(screen.queryByText("Withdraw portal request")).toBeNull();
  expect(screen.getByText("Another owner")).toBeInTheDocument();
});

it("keeps an unchanged draft and confirmation, then fails closed on lost access", async () => {
  open(Response.json(setup));
  fireEvent.change(await screen.findByLabelText("Portal URL"), { target: { value: url } });
  fireEvent.click(screen.getByText("Validate URL"));
  fireEvent.click(screen.getByText("Request portal approval"));
  api.mockResolvedValueOnce(Response.json(setup));
  await act(async () => { fireEvent(document, new Event("visibilitychange")); });
  expect(api).toHaveBeenCalledTimes(2);
  expect(screen.getByText("Confirm · Request portal approval")).toBeEnabled();
  api.mockResolvedValueOnce(new Response(null, { status: 403 }));
  fireEvent.focus(window);
  await screen.findByText(/unavailable for this account/);
  expect(screen.queryByText("Confirm · Request portal approval")).toBeNull();
  expect(screen.queryByText(url)).toBeNull();
});

it("ignores late background responses after a manual recheck and on unmount", async () => {
  open(Response.json(requested));
  await screen.findByText("Withdraw request");
  let finish!: (value: Response) => void;
  api.mockImplementationOnce(() => new Promise(resolve => { finish = resolve; }));
  fireEvent.focus(window);
  await waitFor(() => expect(api).toHaveBeenCalledTimes(2));
  api.mockResolvedValueOnce(Response.json(active));
  fireEvent.click(screen.getByText("Refresh authorization"));
  await screen.findByText("Request 30-day renewal");
  expect(api.mock.calls[1][1]?.signal?.aborted).toBe(true);
  await act(async () => finish(Response.json(requested)));
  expect(screen.queryByText("Withdraw request")).toBeNull();
  api.mockImplementationOnce(() => new Promise(() => {}));
  fireEvent.focus(window);
  await waitFor(() => expect(api).toHaveBeenCalledTimes(4));
  cleanup();
  expect(api.mock.calls[3][1]?.signal?.aborted).toBe(true);
});

it("polls only a checked, visible panel and updates a withdrawn renewal", async () => {
  vi.stubGlobal("fetch", api.mockResolvedValueOnce(Response.json(requested)));
  const hidden = vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  vi.useFakeTimers();
  try {
    render(<EvidenceAdministration />);
    fireEvent.focus(window);
    expect(api).not.toHaveBeenCalled();
    await act(async () => { fireEvent.click(screen.getByText("Check authorization")); });
    expect(screen.getByText("Withdraw request")).toBeEnabled();
    hidden.mockReturnValue(true);
    fireEvent.focus(window);
    await act(async () => vi.advanceTimersByTimeAsync(30000));
    expect(api).toHaveBeenCalledTimes(1);
    hidden.mockReturnValue(false);
    api.mockResolvedValueOnce(Response.json(active));
    await act(async () => vi.advanceTimersByTimeAsync(30000));
    expect(screen.getByText("Request 30-day renewal")).toBeEnabled();
  } finally {
    hidden.mockRestore();
    vi.useRealTimers();
  }
});
