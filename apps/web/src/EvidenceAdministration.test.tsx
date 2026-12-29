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
  decisionDeadline: active.expiresAt, requestedByMe: true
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
  open(Response.json({ ...requested, mode: "ApprovedPortal", canApprove: true, pending: { ...pending, requestedByMe: false } }));
  await screen.findByText("Approved portal configured");
  fireEvent.click(screen.getByText("Approve renewal"));
  api.mockResolvedValueOnce(new Response(null, { status: 204 })).mockResolvedValueOnce(Response.json({
    ...active, mode: "ApprovedPortal", revision: 2, expiresAt: pending.proposedExpiry,
    history: [{ action: "Approved", occurredAt: active.expiresAt, expiresAt: pending.proposedExpiry }]
  }));
  fireEvent.click(screen.getByText("Confirm · Approve renewal"));
  await screen.findByText(/Revision 2/);
  expect(api.mock.calls[1][1]?.body).toBe(JSON.stringify({ binding, requestId: pending.id }));
  expect(screen.queryByText(/sharepoint/i)).toBeNull();
  expect(screen.getByText(/Approved · Expiry/)).toBeInTheDocument();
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
