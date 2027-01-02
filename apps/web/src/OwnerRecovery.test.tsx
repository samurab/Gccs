import { afterEach, expect, test, vi } from "vitest";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { OwnerRecovery } from "./OwnerRecovery";

const auth = vi.hoisted(() => ({ activeAuthenticationPlane: "workforce", isMsalConfigured: true,
  getFreshAccessToken: vi.fn(async () => "synthetic") }));
vi.mock("./authSession", () => auth);
vi.mock("./runtimeConfig", () => ({ getApiBaseUrl: () => "https://api.invalid" }));
const id = "00000000-0000-4000-8000-000000000001";
afterEach(() => { cleanup(); vi.unstubAllGlobals(); auth.activeAuthenticationPlane = "workforce"; });

test("customer can only explicitly confirm a case", async () => {
  auth.activeAuthenticationPlane = "customer";
  const send = vi.fn().mockResolvedValue(new Response(null, { status: 204 }));
  vi.stubGlobal("fetch", send);
  render(<OwnerRecovery />);
  expect(screen.queryByText("Request recovery")).toBeNull();
  fireEvent.change(screen.getByLabelText("Case ID"), { target: { value: id } });
  expect(send).not.toHaveBeenCalled();
  fireEvent.click(screen.getByText("Confirm customer identity"));
  await screen.findByText(/Customer confirmed/);
  expect(send).toHaveBeenCalledWith("https://api.invalid/api/me/identity-links/confirm",
    expect.objectContaining({ body: JSON.stringify({ caseId: id, singleOperator: true }), redirect: "error" }));
  expect(auth.getFreshAccessToken).toHaveBeenCalledWith(true);
});

test("workforce challenges fail closed and editing the case clears approval", async () => {
  const send = vi.fn().mockResolvedValueOnce(new Response(null, { status: 404 }))
    .mockResolvedValueOnce(Response.json({ challenge: "FeDril-Owner-v1|" + id + "|synthetic" }));
  vi.stubGlobal("fetch", send);
  render(<OwnerRecovery />);
  const input = screen.getByLabelText("Case ID");
  fireEvent.change(input, { target: { value: id } });
  fireEvent.click(screen.getByText("Get signing challenge"));
  await screen.findByText(/Recovery unavailable/);
  expect(screen.queryByText("Approve Owner access")).toBeNull();
  fireEvent.click(screen.getByText("Get signing challenge"));
  await screen.findByLabelText("Device signature");
  fireEvent.change(input, { target: { value: "" } });
  expect(screen.queryByText("Approve Owner access")).toBeNull();
  expect(send).toHaveBeenCalledTimes(2);
});
