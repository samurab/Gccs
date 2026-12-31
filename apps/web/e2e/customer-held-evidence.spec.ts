import { readFileSync } from "node:fs";
import { expect, test } from "@playwright/test";

test.use({ trace: "off", screenshot: "off", video: "off", serviceWorkers: "block" });

const portal = "https://synthetic.sharepoint.us/sites/lookup/SitePages/Index.aspx";
const codes = ["3c14e4c0-4b19-45d7-8795-348c0adff470", "3c14e4c0-4b19-45d7-8795-348c0adff471"];
const obligation = {
  id: "example", contractId: "11111111-1111-1111-1111-111111111111", contractNumber: "Local-1",
  contractTitle: "Local test", contractClauseId: "22222222-2222-2222-2222-222222222222",
  clauseNumber: "1", obligationId: "local", source: "Example", sourceUrl: "/",
  title: "Synthetic obligation", plainEnglishSummary: "Verify", requiredAction: "Check",
  ownerFunction: "Operations", riskLevel: "High", status: "Open", statusCode: "open",
  dueAt: "2030-06-01", module: "Cybersecurity", evidenceExamples: [], confidence: "high",
  lastReviewedAt: "2026-01-01", linkedTasks: [], linkedEvidence: []
};

for (const mode of ["ManualLookup", "ApprovedPortal"]) {
  test(`${mode} uses only deliberate, isolated disclosures`, async ({ page, context, baseURL }) => {
    if (!baseURL || new URL(baseURL).hostname !== "127.0.0.1") throw new Error("Loopback test only");
    const items = codes.map((_, i) => ({
      id: `33333333-3333-4333-8333-33333333333${i}`, revision: 1, state: "PendingMapping",
      custodianMembershipId: "44444444-4444-4444-8444-444444444444",
      reviewerMembershipId: "55555555-5555-4555-8555-555555555555",
      reviewDueAt: null, canReveal: true, canConfirmMapping: true, canPreparePortal: mode === "ApprovedPortal",
      requirementCodes: ["Inspection"], acceptedRequirementCodes: [],
      canReview: false, canRetire: false
    }));
    let reviewerView = false;
    let accepted = false;
    const due = new Date(Date.now() + 604800000).toISOString().slice(0, 10);
    let creations = 0;
    let prepared = 0;
    let visits = 0;
    let unexpected = 0;
    let unsafeHeaders = false;
    let clipboardCalls = 0;
    await context.exposeFunction("reportClipboard", () => { clipboardCalls++; });
    await context.addInitScript(() => {
      Object.defineProperty(navigator, "clipboard", { value: { writeText: Reflect.get(window, "reportClipboard") } });
    });
    await context.route("**/*", async route => {
      const request = route.request();
      const url = new URL(request.url());
      if (url.href === portal && mode === "ApprovedPortal") {
        visits++;
        const headers = await request.allHeaders();
        unsafeHeaders ||= !!(headers.authorization || headers.cookie || headers.referer ||
          request.postData() || request.method() !== "GET" || !request.isNavigationRequest());
        return route.fulfill({ contentType: "text/html", body: '<link rel="icon" href="data:,"><main>Local portal fixture</main>' });
      }
      if (url.origin === baseURL && !url.pathname.startsWith("/api/")) return route.continue();
      if (!["localhost", "127.0.0.1"].includes(url.hostname) || !url.pathname.startsWith("/api/")) {
        unexpected++;
        return route.abort();
      }
      const path = url.pathname;
      if (path === "/api/me/access") return route.fulfill({ json: {
        tenantId: obligation.contractId, userId: items[0].custodianMembershipId, roles: ["Admin"],
        userEmail: "local@example.com", permissions: ["ViewContracts", "ViewObligations", "ViewEvidence", "ManageEvidence"],
        rolePermissionMatrix: {}
      } });
      if (path === "/api/compliance/overview") return route.fulfill({ json: {
        productPromise: "Example", mvpDataPosture: "No-CUI", priorityObligations: [], alerts: [], modules: []
      } });
      if (path === "/api/development/testing-context") return route.fulfill({ json: { tenants: [], roles: [], personas: [] } });
      if (path === "/api/contract-obligations") return route.fulfill({ json: [obligation] });
      if (path.endsWith("/local")) return route.fulfill({ json: obligation });
      if (path.endsWith("/external-references")) {
        if (request.method() === "POST") {
          expect(request.postDataJSON().requirementCodes).toEqual(["Inspection"]);
          creations++;
          return route.fulfill({ status: 204 });
        }
        return route.fulfill({ json: {
          coverage: [{ requirementCode: "Inspection", minimumReviews: 1, currentReviews: Number(accepted), covered: accepted }],
          mode, items: reviewerView ? [{ ...items[0], revision: accepted ? 3 : 2,
            state: accepted ? "Reviewed" : "MappingConfirmed", canConfirmMapping: false,
            canReview: !accepted, canReveal: !accepted, canPreparePortal: !accepted && mode === "ApprovedPortal",
            reviewDueAt: accepted ? due : null, acceptedRequirementCodes: accepted ? ["Inspection"] : []
          }, items[1]] : items.slice(0, 1 + creations), policyBinding: "A".repeat(64),
          policyExpiresAt: new Date(Date.now() + 3600000).toISOString(), canCreate: true,
          custodians: [{ membershipId: items[0].custodianMembershipId, displayName: "Member A" }],
          reviewers: [{ membershipId: items[0].reviewerMembershipId, displayName: "Member B" }]
        } });
      }
      if (reviewerView && path === `/api/external-references/${items[0].id}/review`) {
        expect(request.postDataJSON()).toEqual({ revision: 2, policyBinding: "A".repeat(64),
          outcome: "Reviewed", reviewDueAt: due, acceptedRequirementCodes: ["Inspection"] });
        accepted = true;
        return route.fulfill({ status: 204 });
      }
      if (path.endsWith("/reveal-code")) return route.fulfill({ json: { code: codes[items.findIndex(item => path.includes(item.id))] } });
      if (path.endsWith("/prepare-portal")) {
        prepared++;
        return route.fulfill({ json: { url: portal, expiresAt: new Date(Date.now() + 30000).toISOString() } });
      }
      if (path.startsWith("/api/external-references/")) unexpected++;
      return route.fulfill({ json: [] });
    });

    await page.goto("/app");
    await page.getByRole("link", { name: /Obligations/ }).click({ timeout: 7000 });
    await page.getByRole("button", { name: "View details" }).click({ timeout: 5000 });
    await page.getByText("Load references").click();
    const panel = page.getByRole("region", { name: "Customer-held evidence" });
    const add = panel.getByRole("button", { name: "Add external reference" });
    await expect(add).toBeDisabled();
    await panel.getByLabel("Custodian").selectOption({ label: "Member A" });
    await expect(add).toBeDisabled();
    await panel.getByLabel("Reviewer").selectOption({ label: "Member B" });
    await expect(add).toBeDisabled();
    await panel.getByLabel(/separate reference/).check();
    await expect(add).toBeDisabled();
    await expect(panel.getByText(/0 of 1 requirements/)).toBeVisible();
    await panel.getByLabel("Inspection records", { exact: true }).check();
    await add.dblclick({ delay: 100 });
    await expect(panel.getByText("Reference updated.")).toBeVisible();
    await expect(panel.getByRole("heading", { name: /Pending Mapping/ })).toHaveCount(2);
    await expect(panel.getByLabel("Custodian")).toHaveValue("");
    await expect(panel.getByLabel("Reviewer")).toHaveValue("");
    await expect(add).toBeDisabled();
    await expect(panel.locator("select:user-invalid")).toHaveCount(0);
    expect(creations).toBe(1);
    const triggers = panel.getByText("Show reference ID");
    await triggers.first().focus();
    await page.keyboard.press("Enter");
    await expect(panel.locator("code")).toHaveCount(1);
    expect((await panel.locator("code").textContent()) === codes[0]).toBe(true);
    await page.keyboard.press("Escape");
    await expect(panel.locator("code")).toHaveCount(0);
    await expect(panel.locator("a,iframe,input[type=file]")).toHaveCount(0);
    await expect(page.locator('link[href*="sharepoint"]')).toHaveCount(0);
    const open = panel.getByText("Open customer portal");
    if (mode === "ManualLookup") {
      await expect(open).toHaveCount(0);
      expect(prepared).toBe(0);
      expect(context.pages()).toHaveLength(1);
      expect(visits).toBe(0);
    } else {
      for (let i = 0; i < items.length; i++) {
        await open.nth(i).click();
        const link = panel.getByRole("link");
        await expect(link).toHaveAttribute("href", portal);
        expect(visits).toBe(0);
        if (!i) {
          await panel.getByText("Dismiss").click();
          await expect(link).toHaveCount(0);
        }
      }
      const popup = context.waitForEvent("page");
      await panel.getByRole("link").click();
      const customer = await popup;
      await expect(customer.getByText("Local portal fixture")).toBeVisible();
      expect(await customer.evaluate(() => window.opener === null && document.referrer === "")).toBe(true);
      expect(prepared).toBe(2);
      expect(visits).toBe(1);
      expect(unsafeHeaders).toBe(false);
    }
    // Simulate retirement by the other operator while this window is in the background.
    items[1] = { ...items[1], revision: 2, state: "Retired", canReveal: false,
      canConfirmMapping: false, canPreparePortal: false };
    await page.evaluate(() => window.dispatchEvent(new Event("focus")));
    const retired = panel.getByRole("article").nth(1);
    await expect(retired).toContainText("Retired");
    await expect(retired.locator("button,a,input")).toHaveCount(0);
    await expect(panel.getByRole("article").first()).toContainText("Pending Mapping");
    expect(creations).toBe(1);
    reviewerView = true;
    await panel.getByText("Reload references").click();
    const review = panel.getByRole("article").first();
    await review.getByLabel("Review outcome").selectOption("Reviewed");
    await review.getByLabel(/Next review date/).fill(due);
    await expect(review.getByText("Record review")).toBeDisabled();
    await review.getByLabel("Inspection records").check();
    await review.getByText("Record review").click();
    await expect(panel.getByText(/1 of 1 requirements covered/)).toBeVisible();
    await expect(review).toContainText("Currently accepted · Inspection records");
    const leaked = await page.evaluate(markers => markers.some(value =>
      JSON.stringify([localStorage, sessionStorage, history.state, location.href]).includes(value)), [...codes, portal]);
    expect(leaked).toBe(false);
    expect(clipboardCalls).toBe(0);
    expect(unexpected).toBe(0);
  });
}

test("offline synthetic index preserves mappings on empty, partial and conflicting saves", async ({ page }) => {
  await page.setContent(readFileSync("tests/fixtures/customer-held-index.html", "utf8"));
  const workspace = page.getByLabel("Workspace");
  const retained = page.getByLabel(/Reference ID for retained/);
  const current = page.getByLabel(/Reference ID for current/);
  const save = page.getByRole("button", { name: "Set synthetic mappings" });
  const lookup = async (code: string, result: string) => {
    await page.getByLabel("Reference ID", { exact: true }).fill(code);
    await page.getByText("Find exact version").click();
    await expect(page.locator("#result")).toContainText(result);
  };
  await workspace.selectOption("beta");
  await retained.fill(codes[0]);
  await save.click();
  await current.fill(codes[1]);
  await save.dblclick();
  await expect(page.locator("#saved")).toContainText("Synthetic mappings set");
  await expect(save).toBeDisabled();
  await current.fill(" ");
  await save.click();
  await expect(page.locator("#saved")).toContainText("No mappings changed");
  await current.fill(codes[0]);
  await save.click();
  await expect(page.locator("#saved")).toContainText("Conflicting mapping");
  await lookup(codes[0], "Retained version 3.0");
  await lookup(codes[1], "Current version 4.0");
  await workspace.selectOption("alpha");
  await lookup(codes[0], "No unique readable match");
});
