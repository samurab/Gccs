import { expect, test, type Page } from "@playwright/test";
import { acknowledgeCurrentNotice } from "./notices";

const apiURL = process.env.PLAYWRIGHT_API_URL ?? "http://127.0.0.1:5063";
const tenantId = "11111111-1111-1111-1111-111111111111";

const admin = {
  "X-Gccs-Dev-Auth": "true",
  "X-Gccs-Dev-Tenant": tenantId,
  "X-Gccs-Tenant": tenantId,
  "X-Gccs-Dev-User": "22222222-2222-2222-2222-222222222222",
  "X-Gccs-Dev-Email": "alpha.tenantadmin@gccs.local",
  "X-Gccs-Dev-Role": "Admin"
};

const readOnlyPersonas = [
  {
    role: "Auditor",
    userId: "22222222-2222-2222-2222-222222222225",
    email: "alpha.readonlyauditor@gccs.local"
  },
  {
    role: "Contributor",
    userId: "22222222-2222-2222-2222-222222222224",
    email: "alpha.contributor@gccs.local"
  }
];

for (const persona of readOnlyPersonas) {
  test(`${persona.role} can view report history but cannot generate reports through UI or API`, async ({
    page,
    request
  }) => {
    const setupHeaders = {
      "X-Gccs-Dev-Auth": "true",
      "X-Gccs-Dev-Tenant": tenantId,
      "X-Gccs-Tenant": tenantId,
      "X-Gccs-Dev-User": "22222222-2222-2222-2222-222222222222",
      "X-Gccs-Dev-Email": "alpha.admin@gccs.local",
      "X-Gccs-Dev-Role": "Admin"
    };
    await acknowledgeCurrentNotice(request, apiURL, setupHeaders, "ReportGeneration");
    const setupReportResponse = await request.post(`${apiURL}/api/reports/compliance-status`, {
      headers: { ...setupHeaders, "Idempotency-Key": crypto.randomUUID() },
      data: { classification: { classification: "Unclassified" } }
    });
    expect(setupReportResponse.status()).toBe(201);

    await page.addInitScript(
      ({ selectedTenantId, role, userId, email }) => {
        window.localStorage.setItem("gccs.selectedTenantId", selectedTenantId);
        window.localStorage.setItem("gccs.developmentRole", role);
        window.localStorage.setItem("gccs.developmentUserId", userId);
        window.localStorage.setItem("gccs.developmentUserEmail", email);
      },
      {
        selectedTenantId: tenantId,
        role: persona.role,
        userId: persona.userId,
        email: persona.email
      }
    );

    await page.goto("/app");
    await page.getByRole("link", { name: /Reports/ }).click();

    await expect(page.getByRole("heading", { name: "Reports and audit packages" })).toBeVisible();
    await expect(
      page.getByText("Your role can view existing reports but cannot generate new reports or evidence packages.")
    ).toBeVisible();
    await expect(page.getByRole("button", { name: "Generate status" })).toHaveCount(0);
    await expect(page.getByRole("button", { name: "Generate readiness" })).toHaveCount(0);
    await expect(page.getByRole("button", { name: "Generate supplier report" })).toHaveCount(0);
    await expect(page.getByRole("button", { name: "Generate package" })).toHaveCount(0);

    const headers = {
      "X-Gccs-Dev-Auth": "true",
      "X-Gccs-Dev-Tenant": tenantId,
      "X-Gccs-Tenant": tenantId,
      "X-Gccs-Dev-User": persona.userId,
      "X-Gccs-Dev-Email": persona.email,
      "X-Gccs-Dev-Role": persona.role
    };
    await acknowledgeCurrentNotice(request, apiURL, headers, "ReportGeneration");
    const reportHistoryBefore = await request.get(`${apiURL}/api/reports/recent`, { headers });
    expect(reportHistoryBefore.status()).toBe(200);
    const reportHistory = await reportHistoryBefore.json();
    const initialReportCount = reportHistory.length;
    expect(initialReportCount).toBeGreaterThan(0);
    const firstReport = reportHistory[0];
    const reportDetailResponse = await request.get(`${apiURL}/api/reports/${firstReport.id}`, { headers });
    expect(reportDetailResponse.status()).toBe(200);
    expect((await reportDetailResponse.json()).id).toBe(firstReport.id);

    const recentReportsSection = page.getByRole("heading", { name: "Recent generated reports" }).locator("..");
    await recentReportsSection.getByTestId("report-card").first().click();
    const reportDetail = page.getByLabel("Generated report detail");
    await expect(reportDetail).toBeVisible();
    await expect(reportDetail).toContainText(firstReport.id);
    await expect(reportDetail.getByRole("button", { name: "Archive report" })).toHaveCount(0);

    const archiveResponse = await request.post(`${apiURL}/api/reports/${firstReport.id}/archive`, {
      headers,
      data: { reason: "Read-only personas cannot archive reports." }
    });
    expect(archiveResponse.status()).toBe(403);
    expect(await archiveResponse.text()).toContain("permission_denied");

    const generationPaths = [
      "/api/reports/compliance-status",
      "/api/reports/cmmc-readiness?assessmentId=aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa3",
      "/api/reports/subcontractor-compliance",
      "/api/reports/evidence-packages"
    ];

    for (const path of generationPaths) {
      const response = await request.post(`${apiURL}${path}`, {
        headers: { ...headers, "Idempotency-Key": crypto.randomUUID() },
        data: path.endsWith("evidence-packages")
          ? {
              title: "Unauthorized package",
              classification: { classification: "Unclassified" },
              obligationIds: [],
              contractIds: [],
              controlIds: ["AC.L1-3.1.1"],
              subcontractorIds: [],
              includeDraftOrRejectedEvidence: false
            }
          : { classification: { classification: "Unclassified" } }
      });
      expect(response.status(), `${persona.role} ${path}`).toBe(403);
      expect(await response.text()).toContain("permission_denied");
    }

    const reportHistoryAfter = await request.get(`${apiURL}/api/reports/recent`, { headers });
    expect(reportHistoryAfter.status()).toBe(200);
    expect((await reportHistoryAfter.json()).length).toBe(initialReportCount);
  });
}

test("report history sees a second session's snapshot without creating another report", async ({ page, request }) => {
  await acknowledgeCurrentNotice(request, apiURL, admin, "ReportGeneration");
  await page.addInitScript(({ tenantId, viewer }) => {
    localStorage.setItem("gccs.selectedTenantId", tenantId);
    localStorage.setItem("gccs.developmentRole", viewer.role);
    localStorage.setItem("gccs.developmentUserId", viewer.userId);
    localStorage.setItem("gccs.developmentUserEmail", viewer.email);
  }, { tenantId, viewer: readOnlyPersonas[0] });
  const writes: string[] = [];
  page.on("request", req => {
    if (req.method() === "POST" && req.url().includes("/api/reports/")) writes.push(req.url());
  });
  await page.clock.install();
  const readHistory = () => page.waitForResponse(response => response.url().includes("/api/reports/recent?"));
  const initial = readHistory();
  await page.goto("/app#/reports");
  expect((await initial).status()).toBe(200);
  const result = await request.post(`${apiURL}/api/reports/cmmc-readiness?assessmentId=aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1`, {
    headers: { ...admin, "Idempotency-Key": crypto.randomUUID() }, data: { classification: { classification: "Unclassified" } }
  });
  expect(result.status()).toBe(201);
  const created = await result.json();
  const refreshed = readHistory();
  await page.clock.fastForward(31_000);
  const history = await (await refreshed).json();
  expect(history[0].id).toBe(created.id);
  const cards = page.getByRole("heading", { name: "Recent generated reports" }).locator("..").getByTestId("report-card");
  await expect(cards).toHaveCount(history.length);
  await cards.first().click();
  await expect(page.getByLabel("Generated report detail")).toContainText(created.id);
  await page.getByRole("button", { name: "Refresh history" }).click();
  await expect(page.getByLabel("Generated report detail")).toContainText(created.id);
  expect(writes).toEqual([]);
});

// Keep the reload-heavy retry scenarios separate from the shared Alpha setup
// traffic. Use the same seeded Beta administrator for every attempt and replay.
const retryTenantId = "11111111-1111-1111-1111-111111111112";
const retryAdmin = {
  ...admin,
  "X-Gccs-Dev-Tenant": retryTenantId,
  "X-Gccs-Tenant": retryTenantId,
  "X-Gccs-Dev-User": "22222222-2222-2222-2222-222222222232",
  "X-Gccs-Dev-Email": "beta.tenantadmin@gccs.local"
};

test("CMMC retries after a lost response and parallel sends reuse one snapshot per operation", async ({ page, request }) => {
  await acknowledgeCurrentNotice(request, apiURL, retryAdmin, "ReportGeneration");
  const endpoint = `${apiURL}/api/reports/cmmc-readiness?assessmentId=bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1`;
  const key = crypto.randomUUID();
  const send = () => request.post(endpoint, {
    headers: { ...retryAdmin, "Idempotency-Key": key },
    data: { classification: { classification: "Unclassified" } }
  });
  const concurrent = await Promise.all([send(), send(), send()]);
  expect(concurrent.map(response => response.status())).toEqual([201, 201, 201]);
  expect(concurrent.map(response => response.headers()["idempotency-replayed"]).sort()).toEqual(["false", "true", "true"]);
  const reports = await Promise.all(concurrent.map(response => response.json()));
  expect(new Set(reports.map(row => row.id)).size).toBe(1);

  await exerciseLostResponse(page, endpoint, "Generate readiness");
});

for (const [route, label] of [
  ["compliance-status", "Generate status"],
  ["subcontractor-compliance", "Generate supplier report"],
  ["evidence-packages", "Generate package"]
]) {
  test(route + " recovers the same snapshot after a lost response", async ({ page, request }) => {
    await acknowledgeCurrentNotice(request, apiURL, retryAdmin, "ReportGeneration");
    await exerciseLostResponse(page, apiURL + "/api/reports/" + route, label);
  });
}

async function exerciseLostResponse(page: Page, endpoint: string, label: string) {
  await page.addInitScript(headers => {
    localStorage.setItem("gccs.selectedTenantId", headers["X-Gccs-Dev-Tenant"]);
    localStorage.setItem("gccs.developmentRole", headers["X-Gccs-Dev-Role"]);
    localStorage.setItem("gccs.developmentUserId", headers["X-Gccs-Dev-User"]);
    localStorage.setItem("gccs.developmentUserEmail", headers["X-Gccs-Dev-Email"]);
  }, retryAdmin);
  await page.goto("/app#/reports");
  async function selectInputs() {
    await page.getByLabel("Workflow classification", { exact: true }).selectOption("Unclassified");
    if (label === "Generate package") {
      const controls = page.getByRole("combobox", { name: "Control ID", exact: true });
      await controls.selectOption({ index: 1 });
    }
  }
  await selectInputs();
  const button = page.getByRole("button", { name: label, exact: true });
  const attempts: { key: string; id: string; replay: string }[] = [];
  await page.route(endpoint, async route => {
    const response = await route.fetch();
    expect(response.status(), `Report generation returned HTTP ${response.status()}`).toBe(201);
    const report = await response.json();
    attempts.push({
      key: route.request().headers()["idempotency-key"], id: report.id,
      replay: response.headers()["idempotency-replayed"]
    });
    // The server committed, but the first response never reaches the application.
    if (attempts.length === 1) await route.abort("connectionreset");
    else await route.fulfill({ response });
  });
  await button.dblclick();
  await expect(page.getByText("The API could not be reached.")).toBeVisible();
  await page.reload();
  await selectInputs();
  await button.click();
  const detail = page.getByLabel("Generated report detail");
  await expect(detail).toContainText(attempts[0].id);
  expect(attempts[0].key).toBeTruthy();
  expect(attempts[0].replay).toBe("false");
  expect(attempts[1]).toEqual({ ...attempts[0], replay: "true" });
  await button.click();
  await expect(detail).not.toContainText(attempts[0].id);
  expect(attempts).toHaveLength(3);
  expect(attempts[2].key).not.toBe(attempts[0].key);
  expect(attempts[2].id).not.toBe(attempts[0].id);
  expect(attempts[2].replay).toBe("false");
}
