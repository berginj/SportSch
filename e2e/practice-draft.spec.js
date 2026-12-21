import { test, expect } from "@playwright/test";

test("practice signup and draft navigation fit mobile and desktop", async ({ page, context }) => {
  await context.addInitScript(() => localStorage.setItem("gameswap_leagueId", "league"));
  const me = { userId: "coach", email: "coach@example.test", memberships: [{ leagueId: "league", role: "Coach", team: { division: "D", teamId: "A" } }] };
  await page.route("**/api/**", route => {
    const path = new URL(route.request().url()).pathname;
    const data = path === "/api/me" ? me
      : path === "/api/divisions" ? [{ code: "D", name: "Division D" }]
      : path === "/api/practice-signup" ? { seasonLabel: "Spring 2026", seasons: ["Spring 2026"], options: [{ id: "1", fieldName: "Historical Field", date: "2026-04-01", startTime: "09:00", endTime: "10:30" }], optionIds: [], teams: [] }
      : path === "/api/draft" ? { status: "setup", teams: [], availableTeams: [], players: [], picks: [], priorities: [], rounds: 1 }
      : [];
    return route.fulfill({ json: { data } });
  });
  await page.goto("/#practice-signup");
  await expect(page.getByRole("heading", { name: "Practice signup" })).toBeVisible();
  await expect(page.getByText("Historical Field", { exact: true })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  await page.getByRole("button", { name: "Draft" }).click();
  await expect(page.getByRole("heading", { name: "Player draft" })).toBeVisible();
  await page.getByLabel("Season").fill("Spring");
  await expect(page.getByText("No roster imported yet.")).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
});
