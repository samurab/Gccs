import { useState } from "react";
import { activeAuthenticationPlane, getFreshAccessToken, isMsalConfigured } from "./authSession";
import { getApiBaseUrl } from "./runtimeConfig";

const steps = {
  request: "Request recorded. Sign in separately with the intended customer account to confirm.",
  confirm: "Customer confirmed. Wait for the security notice, then return to the workforce session.",
  challenge: "Verify the case and sign the challenge on the enrolled device.",
  approve: "Approval recorded. Sign out of the customer session, then sign in again at /app.",
  revoke: "Access revoked for this recovery case."
};

type Step = keyof typeof steps;

export function OwnerRecovery() {
  const customer = activeAuthenticationPlane === "customer";
  const [caseId, setCaseId] = useState("");
  const [challenge, setChallenge] = useState("");
  const [signature, setSignature] = useState("");
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const valid = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(caseId);

  async function submit(step: Step) {
    if (!valid || busy || !isMsalConfigured || customer !== (step === "confirm")) return;
    setBusy(true);
    setMessage("Checking recovery case…");
    try {
      const token = await getFreshAccessToken(true);
      if (!token) throw new Error();
      const path = customer ? "/api/me/identity-links/confirm" : "/api/platform/identity-links/" + step;
      const response = await fetch(getApiBaseUrl() + path, {
        method: "POST", cache: "no-store", redirect: "error", referrerPolicy: "no-referrer",
        headers: { Authorization: "Bearer " + token, "Content-Type": "application/json" },
        body: JSON.stringify({ caseId, singleOperator: true, signature: step === "approve" ? signature : undefined })
      });
      if (step === "challenge" && response.status === 200) {
        const data = await response.json();
        if (typeof data?.challenge !== "string" || data.challenge.length > 512 ||
            !data.challenge.startsWith("FeDril-Owner-v1|" + caseId.toLowerCase() + "|")) throw new Error();
        setChallenge(data.challenge);
      } else if (step === "challenge" || response.status !== 204) {
        if ([401, 403, 404].includes(response.status)) {
          setMessage("Recovery unavailable. Check the account, case, notice delivery and approval window.");
          return;
        }
        throw new Error();
      } else {
        setChallenge("");
      }
      setMessage(steps[step]);
    } catch {
      setMessage("Unable to verify the decision. Check the case history before retrying.");
    } finally {
      setSignature("");
      setBusy(false);
    }
  }

  return <main className="auth-shell">
    <section className="auth-panel owner-recovery" aria-label="Owner recovery">
      <p className="auth-kicker">FeDril · {customer ? "Customer" : "Workforce"}</p>
      <h1>Owner recovery</h1>
      <p>{customer ? "Confirm only if you requested access to your existing Owner workspace." :
        "Use the case ID from your approved recovery plan. Approval gives the customer identity Owner access."}</p>
      <label>Case ID<input autoComplete="off" disabled={busy} value={caseId} onChange={event => {
        setCaseId(event.target.value.trim()); setChallenge(""); setSignature(""); setMessage("");
      }} /></label>
      {customer ? <button className="auth-action" disabled={busy || !valid} onClick={() => submit("confirm")}>Confirm customer identity</button> :
        <>
          <button className="auth-action" disabled={busy || !valid} onClick={() => submit("request")}>Request recovery</button>
          <button className="auth-action" disabled={busy || !valid} onClick={() => submit("challenge")}>Get signing challenge</button>
          {challenge && <>
            <label>Device challenge<textarea readOnly value={challenge} /></label>
            <label>Device signature<input autoComplete="off" value={signature} disabled={busy}
              onChange={event => setSignature(event.target.value.trim())} /></label>
            <button className="auth-action" disabled={busy || signature.length !== 88} onClick={() => submit("approve")}>Approve Owner access</button>
          </>}
          <button className="auth-action" disabled={busy || !valid} onClick={() => {
            if (window.confirm("Revoke this recovery case and end linked access?")) void submit("revoke");
          }}>Revoke recovery</button>
        </>}
      <p role="status">{message}</p>
    </section>
  </main>;
}
