import { useEffect, useRef, useState } from "react";
import { parsePolicy, type PolicySummary, ReferenceDenied, requestReference } from "./lib/customerHeldEvidence";
import "./customerHeldEvidence.css";

const path = "/api/external-references/administration";
const labels = { request: "Request 30-day renewal", approve: "Approve renewal", withdraw: "Withdraw request", suspend: "Suspend integration" };
type Decision = keyof typeof labels;
const timestamp = (value: string) => new Date(value).toISOString().slice(0, 16).replace("T", " ") + " UTC";

export function EvidenceAdministration() {
  const [view, setView] = useState<PolicySummary>();
  const [message, setMessage] = useState("");
  const [approved, setApproved] = useState(false);
  const [checkedAt, setCheckedAt] = useState(0);
  const [busy, setBusy] = useState(false);
  const [decision, setDecision] = useState<Decision>();
  const active = useRef<AbortController | null>(null);
  useEffect(() => () => active.current?.abort(), []);

  // Invalidate time-sensitive actions when the decision window or policy expires.
  useEffect(() => {
    if (!view) return;
    const opensAt = view.expiresAt && Date.parse(view.expiresAt) - 7 * 86400000;
    const deadlines = [view.status === "Active" && view.expiresAt, view.pending?.decisionDeadline]
      .filter((date): date is string => !!date).map(Date.parse);
    if (opensAt && opensAt > checkedAt) deadlines.push(opensAt);
    if (!deadlines.length) return;
    const timer = window.setTimeout(() => {
      setDecision(undefined);
      setView(undefined);
      setApproved(false);
      setMessage("Refresh to check the latest authorization and deadlines.");
    }, Math.min(86400000, Math.max(0, Math.min(...deadlines) - Date.now())));
    return () => window.clearTimeout(timer);
  }, [view, checkedAt]);

  async function load(action?: Decision) {
    if (active.current) return;
    const controller = new AbortController();
    active.current = controller;
    const { signal } = controller;
    setBusy(true);
    setApproved(false);
    setDecision(undefined);
    setMessage(action ? "Saving decision…" : "Checking authorization…");
    setView(undefined);
    try {
      if (action) {
        const body = { binding: view?.binding, ...((action === "approve" || action === "withdraw") && { requestId: view?.pending?.id }) };
        await requestReference(path + "/" + action, signal, body);
        if (!signal.aborted) window.dispatchEvent(new Event("fedril:renewal-changed"));
      }
      const policy = parsePolicy(await requestReference(path, signal));
      if (signal.aborted) return;
      setCheckedAt(Date.now());
      setView(policy);
      setApproved(action === "approve");
      setMessage(action === "approve" ? "Renewal approved. New expiration " + timestamp(view!.pending!.proposedExpiry)
        : action === "request" ? "Renewal requested. A different administrator must approve."
        : action === "withdraw" ? "Request withdrawn. The existing expiration is unchanged."
        : action === "suspend" ? "Integration suspended." : "");
    } catch (error) {
      if (!signal.aborted) setMessage(error instanceof ReferenceDenied
        ? "Evidence administration is unavailable for this account or policy."
        : "Could not verify the current state. Refresh before trying again.");
    } finally {
      active.current = null;
      if (!signal.aborted) setBusy(false);
    }
  }

  const opensAt = view?.expiresAt ? Date.parse(view.expiresAt) - 7 * 86400000 : 0;
  const tooEarly = opensAt > checkedAt;
  return <section className="route-panel customer-held evidence-admin" aria-label="Customer-held evidence administration">
    <div className="route-panel__intro">
      <h2>Customer-held evidence administration</h2>
      <p>No-CUI only. Keep documents, mapping details and approval records in your workspace.</p>
    </div>
    <div className="reference-actions">
      <button type="button" disabled={busy} onClick={() => void load()}>
        {view ? "Refresh authorization" : "Check authorization"}
      </button>
      <span className={approved ? "renewal-success" : undefined} role="status">{message}</span>
    </div>
    {view && <>
      <div className="policy-summary">
        <div>Authorization<strong>{view.status} · Revision {view.revision}</strong></div>
        {view.mode && <div>Method<strong>{view.mode === "ManualLookup" ? "Manual lookup" : "Approved portal configured"}</strong></div>}
        {view.expiresAt && <div>Expires<strong>{timestamp(view.expiresAt)}</strong></div>}
        {view.mode && <div>References needing reconfirmation<strong>{view.reconfirmationCount}</strong></div>}
      </div>
      {view.status === "Suspended" ? <p>Contact the authorized operator to review reactivation.</p> : <>
        {view.status === "Expired" ? <p role="status">Expired. Evidence access is paused until renewal.</p> :
          view.expiresAt && Date.parse(view.expiresAt) - checkedAt <= 7 * 86400000 &&
          <p role="status">Authorization expires within seven days.</p>}
        <p>Renewal keeps the same method, scope and requirements. Existing references need reconfirmation and review.</p>
        {tooEarly && <p>Renewal opens seven days before expiration, on {timestamp(new Date(opensAt).toISOString())}.
          {view.pending && " This early request cannot be approved. The requester can withdraw it."}</p>}
        {view.pending && <div>
          <strong>Renewal pending · Proposed expiry {timestamp(view.pending.proposedExpiry)}</strong>
          <p>Requested by <bdi>{view.pending.requesterName}</bdi></p>
          <p>Decision due {timestamp(view.pending.decisionDeadline)}. {tooEarly ? "" : view.pending.requestedByMe
            ? "Another Owner or Admin must approve your request."
            : !view.canApprove ? "Approval is unavailable. Check the requester’s current access." : ""}</p>
        </div>}
        <div className="reference-actions">
          {!decision && <>
            {view.canRequest && <button onClick={() => setDecision("request")} type="button">{labels.request}</button>}
            {view.canApprove && <button onClick={() => setDecision("approve")} type="button">{labels.approve}</button>}
            {view.pending?.canWithdraw && <button onClick={() => setDecision("withdraw")} type="button">Withdraw request</button>}
          </>}
          {decision && <>
            <p>{decision === "suspend" ? "Suspension immediately stops this tenant’s evidence workflow and cancels pending renewal. An operator must restore access."
              : decision === "withdraw" ? "Withdraw your pending request? Your current authorization and its expiration will stay unchanged."
              : decision === "request" ? "Add 30 days to the later of the current expiry or now. A different administrator must approve within 24 hours."
              : "Confirm that you independently verified the unchanged scope, transfer approval and proposed expiry."}</p>
            <button type="button" onClick={() => void load(decision)}>Confirm · {labels[decision]}</button>
            <button type="button" onClick={() => setDecision(undefined)}>Cancel</button>
          </>}
        </div>
        {view.canSuspend && decision !== "suspend" && <div className="reference-actions suspension-actions">
          <button type="button" onClick={() => setDecision("suspend")} disabled={!!decision}>Suspend integration</button>
          <span>{decision ? "Cancel the current confirmation to suspend." : "Stops evidence access immediately. Operator assistance is needed to restore it."}</span>
        </div>}
      </>}
      <details><summary>Administration history · Last 20 actions</summary>
        {!view.history.length && <p>No administration actions recorded.</p>}
        <ol>{view.history.map((event, index) => <li key={index}>
          {timestamp(event.occurredAt)} · {event.action} by <bdi>{event.actorName}</bdi>{event.expiresAt && " · Expiry " + timestamp(event.expiresAt)}
        </li>)}</ol>
      </details>
    </>}
  </section>;
}
