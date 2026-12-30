import { cleanup, fireEvent, render, screen } from "@testing-library/react";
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
