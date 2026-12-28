import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { CustomerHeldEvidence } from "./CustomerHeldEvidence";
import { parsePortal } from "./lib/customerHeldEvidence";

const id = "8077598a-bd6c-4ab4-a1bd-32a0d52037cc";
const code = "4bd9bdb1-b871-4f3f-8ed7-36304c849d00";
const custodianMembershipId = "11f2598a-7097-4048-bbd6-08ae7429b330";
const reviewerMembershipId = "11f2598a-7097-4048-bbd6-08ae7429b331";
const item = {
  requirementCodes: [], acceptedRequirementCodes: [],
  id, revision: 1, state: "PendingMapping", custodianMembershipId, reviewerMembershipId,
  reviewDueAt: null, canReveal: true, canPreparePortal: false, canConfirmMapping: true,
  canReview: false, canRetire: true
};
const policyBinding = "A".repeat(64);
const list = {
  mode: "ManualLookup", policyExpiresAt: new Date(Date.now() + 3600000).toISOString(), policyBinding,
  coverage: [], canCreate: true, items: [item],
  custodians: [{ membershipId: custodianMembershipId, displayName: "Member A" }],
  reviewers: [{ membershipId: reviewerMembershipId, displayName: "Member B" }]
};
const url = "https://sample.sharepoint.us/sites/index/SitePages/start.aspx";
const fetchMock = vi.fn<typeof fetch>();

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.useRealTimers();
  fetchMock.mockReset();
});

async function show(data: unknown = list) {
  vi.stubGlobal("fetch", fetchMock.mockResolvedValueOnce(Response.json(data)));
  render(<CustomerHeldEvidence contractClauseId={id} obligationId="example" />);
  fireEvent.click(screen.getByText("Load references"));
  await screen.findByText("References loaded.");
}

it("loads manually and requests a no-store disclosure only on explicit action", async () => {
  await show();
  expect(screen.queryByText("Open customer portal")).toBeNull();
  expect(screen.queryByRole("link")).toBeNull();
  expect(fetchMock).toHaveBeenCalledTimes(1);
  fetchMock.mockResolvedValueOnce(Response.json({ code }));
  const trigger = screen.getByText("Show reference ID");
  trigger.focus();
  fireEvent.click(trigger);
  const displayed = await screen.findByText(code);
  expect(fetchMock).toHaveBeenLastCalledWith(expect.stringContaining(`/api/external-references/${id}/reveal-code`),
    expect.objectContaining({ method: "POST", cache: "no-store", redirect: "error", body: JSON.stringify({ policyBinding, revision: 1 }) }));
  expect(displayed.parentElement).toHaveFocus();
  fireEvent.keyDown(displayed, { key: "Escape" });
  expect(screen.queryByText(code)).toBeNull();
  expect(trigger).toHaveFocus();
  expect(JSON.stringify([localStorage, sessionStorage])).not.toContain(code);
});

it.each(["fedril:identity-changing", "storage", "pagehide", "popstate"])("discards late responses on %s", async event => {
  await show();
  let release!: (response: Response) => void;
  fetchMock.mockReturnValueOnce(new Promise(resolve => { release = resolve; }));
  fireEvent.click(screen.getByText("Show reference ID"));
  await screen.findByText("Loading customer-held evidence…");
  await act(async () => {
    window.dispatchEvent(new Event(event));
    release(Response.json({ code }));
  });
  expect(screen.queryByText(code)).toBeNull();
  expect(screen.queryByText("Show reference ID")).toBeNull();
});

it("expires a prepared link and never records a review on focus", async () => {
  await show({ ...list, mode: "ApprovedPortal", items: [{ ...item, canPreparePortal: true }] });
  vi.useFakeTimers();
  fetchMock.mockResolvedValueOnce(Response.json({ url, expiresAt: new Date(Date.now() + 5000).toISOString() }));
  await act(async () => { fireEvent.click(screen.getByText("Open customer portal")); });
  const link = screen.getByRole("link");
  expect(link).toHaveAttribute("href", url);
  expect(link).toHaveAttribute("target", "_blank");
  expect(link).toHaveAttribute("rel", "noopener noreferrer");
  expect(link).toHaveAttribute("referrerpolicy", "no-referrer");
  act(() => {
    window.dispatchEvent(new Event("focus"));
    vi.advanceTimersByTime(5001);
  });
  expect(screen.queryByRole("link")).toBeNull();
  expect(fetchMock).toHaveBeenCalledTimes(2);
});

it("accepts the same maximum tenant label as the server", () => {
  const target = url.replace("sample", "a".repeat(63));
  expect(parsePortal({ url: target, expiresAt: new Date(Date.now() + 5000).toISOString() }).url.href).toBe(target);
});

it.each([url.replace("sample", "a".repeat(64)), url + "?q=abc", url + "#a", url + "\n", url.replace("sample", "xn--test"),
  url.replace("sample", "bad:pw@sample"), url.replace("index", "%69ndex"), url.replace(".us/", ".us:443/"),
  url.replace(".us/", ".us.other/"), url.replace("/sites/", "/sites/../sites/")])("rejects malformed portal %s", target => {
  expect(() => parsePortal({ url: target, expiresAt: new Date(Date.now() + 5000).toISOString() })).toThrow();
});

it.each([{ ...item, state: "ReissueRequired" }, { ...item, canReveal: "false" }, { ...item, canPreparePortal: true }, { ...item, state: "Retired" }])("fails closed on inconsistent capabilities", async invalid => {
  vi.stubGlobal("fetch", fetchMock.mockResolvedValueOnce(Response.json({ ...list, items: [invalid] })));
  render(<CustomerHeldEvidence contractClauseId={id} obligationId="example" />);
  fireEvent.click(screen.getByText("Load references"));
  await screen.findByText(/Could not verify/);
  expect(screen.queryByText("Show reference ID")).toBeNull();
});

it("sends only selected assignments, binding and a generated request ID on creation", async () => {
  await show({ ...list, items: [] });
  expect(screen.getByText(/No external references/)).toBeVisible();
  fireEvent.change(screen.getByLabelText("Custodian"), { target: { value: custodianMembershipId } });
  fireEvent.change(screen.getByLabelText("Reviewer"), { target: { value: reviewerMembershipId } });
  fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 })).mockResolvedValueOnce(Response.json(list));
  fireEvent.click(screen.getByText("Add external reference"));
  await screen.findByText("Reference updated.");
  expect(screen.getByLabelText("Custodian")).toHaveValue("");
  expect(screen.getByLabelText("Reviewer")).toHaveValue("");
  expect(JSON.parse(String(fetchMock.mock.calls[1][1]?.body))).toEqual({
    custodianMembershipId, reviewerMembershipId, policyBinding, requestId: expect.stringMatching(/^[a-f0-9-]{36}$/)
  });
});

it("requires attestation, refreshes after confirmation and withholds details after denial", async () => {
  await show();
  fireEvent.click(screen.getByText("Confirm mapping"));
  expect(fetchMock).toHaveBeenCalledTimes(1);
  const reviewer = { ...item, revision: 2, state: "MappingConfirmed", canConfirmMapping: false, canReview: true };
  fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }))
    .mockResolvedValueOnce(Response.json({ ...list, items: [reviewer] }));
  fireEvent.click(screen.getByRole("checkbox"));
  fireEvent.click(screen.getByText("Confirm mapping"));
  await screen.findByText("Record review");
  expect(screen.queryByText("Confirm mapping")).toBeNull();
  fetchMock.mockResolvedValueOnce(Response.json({ code }, { status: 403 }));
  fireEvent.change(screen.getByLabelText("Review outcome"), { target: { value: "UnableToReview" } });
  fireEvent.click(screen.getByText("Record review"));
  await screen.findByText(/Access unavailable/);
  expect(JSON.parse(String(fetchMock.mock.calls[3][1]?.body))).toEqual({
    policyBinding, revision: 2, outcome: "UnableToReview", reviewDueAt: null
  });
  expect(screen.queryByText(code)).toBeNull();
  expect(screen.queryByText("Record review")).toBeNull();
});

it("clears a previous custodian attestation when policy changes", async () => {
  await show();
  fireEvent.click(screen.getByRole("checkbox"));
  fetchMock.mockResolvedValueOnce(Response.json({ ...list, policyBinding: "B".repeat(64) }));
  fireEvent.click(screen.getByText("Reload references"));
  await screen.findByText("References loaded.");
  expect(screen.getByRole("checkbox")).not.toBeChecked();
});

it("allows only retirement of a reference after assignment revocation", async () => {
  await show({ ...list, items: [{ ...item, state: "ReissueRequired", canReveal: false, canConfirmMapping: false }] });
  expect(screen.getByText(/assignment is no longer valid/)).toBeVisible();
  expect(screen.getByText("Retire")).toBeVisible();
  expect(screen.queryByText("Show reference ID")).toBeNull();
  expect(screen.queryByText("Confirm mapping")).toBeNull();
});

it("refreshes an open reviewer panel on window focus and removes retired actions", async () => {
  const reviewer = { ...item, state: "MappingConfirmed", canConfirmMapping: false, canReview: true };
  await show({ ...list, items: [reviewer] });
  expect(screen.getByText("Record review")).toBeVisible();
  const retired = { ...item, revision: 2, state: "Retired", canReveal: false, canConfirmMapping: false, canRetire: false };
  fetchMock.mockResolvedValueOnce(Response.json({ ...list, items: [retired] }));
  fireEvent.focus(window);
  await screen.findByText(/Reference 1 · Retired/);
  expect(screen.queryByText("Record review")).toBeNull();
  expect(screen.queryByText("Retire")).toBeNull();
  expect(screen.queryByText("Show reference ID")).toBeNull();
  fireEvent.click(screen.getByText("Close references"));
  fireEvent.focus(window);
  expect(fetchMock).toHaveBeenCalledTimes(2);
});

it("refreshes a visible panel without focus and stops after close", async () => {
  vi.useFakeTimers({ toFake: ["setInterval", "clearInterval"] });
  await show();
  const retired = { ...item, revision: 2, state: "Retired", canReveal: false, canConfirmMapping: false, canRetire: false };
  fetchMock.mockResolvedValueOnce(Response.json({ ...list, items: [retired] }));
  await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
  expect(screen.getByText(/Reference 1 · Retired/)).toBeVisible();
  expect(screen.queryByText("Retire")).toBeNull();
  fireEvent.click(screen.getByText("Close references"));
  await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
  expect(fetchMock).toHaveBeenCalledTimes(2);
});

it("gives explicit actions priority over polling and ignores the late read", async () => {
  await show();
  let finish!: (response: Response) => void;
  const pending = new Promise<Response>(resolve => { finish = resolve; });
  fetchMock.mockReturnValueOnce(pending);
  await act(async () => { fireEvent.focus(window); });
  const readSignal = fetchMock.mock.calls[1][1]?.signal;
  fetchMock.mockResolvedValueOnce(Response.json({ code }));
  fireEvent.click(screen.getByText("Show reference ID"));
  expect(await screen.findByText(code)).toBeVisible();
  expect(readSignal?.aborted).toBe(true);
  await act(async () => { finish(Response.json({ ...list, items: [] })); });
  fireEvent.focus(window);
  expect(screen.getByText(code)).toBeVisible();
  expect(fetchMock).toHaveBeenCalledTimes(3);
  fireEvent.click(screen.getByText("Dismiss"));
  fireEvent.click(screen.getByText("Retire"));
  fireEvent.focus(window);
  expect(screen.getByText("Confirm retirement")).toBeVisible();
  expect(fetchMock).toHaveBeenCalledTimes(3);
});

it("requires deliberate confirmation for another active assignment to the same pair", async () => {
  await show();
  fireEvent.change(screen.getByLabelText("Custodian"), { target: { value: custodianMembershipId } });
  fireEvent.change(screen.getByLabelText("Reviewer"), { target: { value: reviewerMembershipId } });
  const add = screen.getByText("Add external reference");
  expect(add).toBeDisabled();
  fireEvent.click(add);
  expect(fetchMock).toHaveBeenCalledTimes(1);
  fireEvent.click(screen.getByLabelText(/separate reference/));
  expect(add).toBeEnabled();
});

const coverage = ["Inspection", "Training"].map(requirementCode =>
  ({ requirementCode, minimumReviews: 1, currentReviews: 0, covered: false }));

it.each(["ManualLookup", "ApprovedPortal"])("requires explicit acceptance and shows partial coverage for %s", async mode => {
  const pending = { ...item, requirementCodes: ["Inspection", "Training"], state: "MappingConfirmed",
    canConfirmMapping: false, canReview: true, canPreparePortal: mode === "ApprovedPortal" };
  const data = { ...list, mode, coverage, canCreate: false, items: [pending] };
  await show(data);
  expect(screen.getByText(/0 of 2 requirements/)).toBeVisible();
  fireEvent.change(screen.getByLabelText("Review outcome"), { target: { value: "Reviewed" } });
  const due = new Date(Date.now() + 604800000).toISOString().slice(0, 10);
  fireEvent.change(screen.getByLabelText(/Next review date/), { target: { value: due } });
  const record = screen.getByText("Record review");
  expect(record).toBeDisabled();
  fireEvent.click(screen.getByLabelText("Inspection records"));
  expect(record).toBeEnabled();
  const reviewed = { ...pending, revision: 2, state: "Reviewed", canReview: false, canReveal: false,
    canPreparePortal: false, acceptedRequirementCodes: ["Inspection"], reviewDueAt: due };
  fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 })).mockResolvedValueOnce(Response.json({
    ...data, items: [reviewed], coverage: [{ ...coverage[0], currentReviews: 1, covered: true }, coverage[1]]
  }));
  fireEvent.click(record);
  await screen.findByText(/1 of 2 requirements covered/);
  expect(screen.getByText("Training records · Outstanding")).toBeVisible();
  expect(screen.getByText("Inspection records · Covered")).toBeVisible();
  expect(JSON.parse(String(fetchMock.mock.calls[1][1]?.body))).toEqual({
    policyBinding, revision: 1, outcome: "Reviewed", reviewDueAt: due, acceptedRequirementCodes: ["Inspection"]
  });
});

it("classifies a legacy mapping deliberately and preserves the attestation", async () => {
  await show({ ...list, coverage, canCreate: false });
  expect(screen.getByText(/Unclassified/)).toBeVisible();
  const confirm = screen.getByText("Confirm mapping");
  expect(confirm).toBeDisabled();
  fireEvent.click(screen.getByLabelText("Training records"));
  fireEvent.click(screen.getByLabelText(/confirmed exactly one/));
  fetchMock.mockResolvedValueOnce(new Response(null, { status: 409 }));
  fireEvent.click(confirm);
  await screen.findByText(/Could not verify/);
  expect(JSON.parse(String(fetchMock.mock.calls[1][1]?.body))).toEqual({
    policyBinding, revision: 1, requirementCodes: ["Training"]
  });
  expect(screen.queryByText(/Unclassified/)).toBeNull();
});

it.each([
  { rows: [{ ...coverage[0], requirementCode: "untrusted" }] },
  { rows: [coverage[0], coverage[0]] },
  { rows: [{ ...coverage[0], covered: true, currentReviews: 1 }] }
])("hides actions for inconsistent coverage %#", async ({ rows }) => {
  vi.stubGlobal("fetch", fetchMock.mockResolvedValueOnce(Response.json({ ...list, coverage: rows })));
  render(<CustomerHeldEvidence contractClauseId={id} obligationId="example" />);
  fireEvent.click(screen.getByText("Load references"));
  await screen.findByText(/Could not verify/);
  expect(screen.queryByText("Show reference ID")).toBeNull();
});
