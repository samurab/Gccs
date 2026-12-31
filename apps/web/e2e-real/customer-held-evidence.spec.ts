import { expect, test, type BrowserContext, type Page } from "@playwright/test";

// Opt in only with a disposable, preconfigured local fixture. Initial approval remains operator-only. Keep administration disabled for this fixture.
// Seed the two standard development tenants, create one synthetic contract per tenant using the
// obligation-assignment fixture, and acknowledge No-CUI and EvidenceUpload for both operators.
// The first obligation on each contract must have the synthetic policy specified below.
test.use({ trace: "off", screenshot: "off", video: "off", serviceWorkers: "block" });
test.skip(process.env.FEDRIL_LOCAL_REFERENCE_FIXTURE !== "1", "Requires disposable synthetic policy fixtures");

for (const [index, tenant] of ["alpha", "beta"].entries()) {
  const manual = index === 0;
  test(`customer-held evidence · ${manual ? "manual lookup" : "approved portal"} with separate actors`,
    async ({ browser, context, baseURL }) => {
      const api = process.env.PLAYWRIGHT_API_URL ?? "http://127.0.0.1:5063";
      if (![api, baseURL].every(origin => /^http:\/\/127\.0\.0\.1:\d+$/.test(origin ?? ""))) {
        throw new Error("Requires loopback-only servers.");
      }
      let egress = 0;
      const restrictEgress = (actorContext: BrowserContext) => actorContext.route("**/*", route => {
        if ([baseURL, api].includes(new URL(route.request().url()).origin)) return route.continue();
        egress++;
        return route.abort();
      });

      async function signIn(actorContext: BrowserContext, manager: boolean) {
        await restrictEgress(actorContext);
        const page = await actorContext.newPage();
        await page.addInitScript(settings => {
          for (const [key, value] of Object.entries(settings)) localStorage.setItem("gccs." + key, value);
        }, {
          selectedTenantId: "11111111-1111-1111-1111-11111111111" + (index + 1),
          developmentRole: manager ? "Compliance Manager" : "Admin",
          developmentUserId: "22222222-2222-2222-2222-2222222222" + (22 + 10 * index + Number(manager)),
          developmentUserEmail: tenant + (manager ? ".compliancemanager" : ".tenantadmin") + "@gccs.local"
        });
        await page.goto("/app");
        await page.getByRole("link", { name: /Obligations/ }).click();
        await page.locator(".ui-task-card").filter({ hasText: "Synthetic-local-" + tenant })
          .first().getByRole("button", { name: "View details" }).click();
        await page.getByText("Load references").click();
        await expect(page.getByText("References loaded.")).toBeVisible();
        return page;
      }

      async function reveal(page: Page) {
        const panel = page.getByRole("region", { name: "Customer-held evidence" });
        const reference = panel.locator("article").last();
        await reference.getByText("Show reference ID").click();
        await expect(reference.locator("code")).toHaveCount(1);
        const value = await reference.locator("code").textContent();
        await reference.getByText("Dismiss").click();
        if (manual) {
          await expect(panel.locator("a")).toHaveCount(0);
          await expect(panel.getByText("Open customer portal")).toHaveCount(0);
        } else {
          await reference.getByText("Open customer portal").click();
          await expect(reference.getByRole("link")).toHaveAttribute("href",
            "https://synthetic.sharepoint.us/sites/lookup/SitePages/Index.aspx");
          await reference.getByText("Dismiss").click();
        }
        return value;
      }

      const custodian = await signIn(context, true);
      const person = "Tenant " + (manual ? "Alpha" : "Beta");
      await custodian.getByRole("combobox", { name: "Custodian", exact: true }).selectOption({ label: person + " ComplianceManager" });
      await custodian.getByRole("combobox", { name: "Reviewer", exact: true }).selectOption({ label: person + " TenantAdmin" });
      await custodian.getByText("Add external reference").click();
      await expect(custodian.getByText("Reference updated.")).toBeVisible();
      const code = await reveal(custodian);
      const active = custodian.locator(".customer-held article").last();
      await active.getByRole("checkbox").check();
      await active.getByText("Confirm mapping").click();
      await expect(active).toContainText("Mapping Confirmed");
      await expect(active.getByText("Record review")).toHaveCount(0);
      await custodian.close();

      const reviewerContext = await browser.newContext({ baseURL, serviceWorkers: "block" });
      try {
        const reviewer = await signIn(reviewerContext, false);
        expect(!!code && code === await reveal(reviewer)).toBe(true);
        const review = reviewer.locator(".customer-held article").last();
        await review.getByLabel("Review outcome").selectOption("Reviewed");
        await review.getByLabel(/Next review date/).fill(new Date(Date.now() + 604800000).toISOString().slice(0, 10));
        await review.getByText("Record review").click();
        await expect(review).toContainText("Review due");
        await review.getByText("Retire", { exact: true }).click();
        await review.getByText("Confirm retirement").click();
        await expect(review).toContainText("Retired");
        await expect(review.locator("button,a")).toHaveCount(0);
      } finally {
        await reviewerContext.close();
      }
      expect(egress).toBe(0);
    });
}
