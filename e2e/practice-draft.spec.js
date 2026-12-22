import { test, expect } from "@playwright/test";
import { mkdir } from "node:fs/promises";
import path from "node:path";
import process from "node:process";

async function capture(page, name, project) {
  const dir = process.env.SPORTSCH_SCREENSHOT_DIR || "test-results";
  await mkdir(dir, { recursive: true });
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.screenshot({ path: path.join(dir, `${name}-${project}.png`), animations: "disabled", fullPage: true });
}

test("practice signup and draft navigation fit mobile and desktop", async ({ page, context }, testInfo) => {
  await context.addInitScript(() => localStorage.setItem("gameswap_leagueId", "league"));
  const me = { userId: "coach", email: "coach@example.test", memberships: [{ leagueId: "league", role: "Coach", team: { division: "D", teamId: "A" } }] };
  await page.route("**/api/**", route => {
    const path = new URL(route.request().url()).pathname;
    const data = path === "/api/me" ? me
      : path === "/api/divisions" ? [{ code: "D", name: "Division D" }]
      : path === "/api/coach/dashboard" ? { team: { teamId: "A", division: "D", name: "Team A" }, upcomingGames: [], openOffersInDivision: 0, myOpenOffers: 0 }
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
  await expect(page.getByText("No roster published yet. The commissioner will import it before the draft starts.")).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  await page.getByRole("button", { name: "Home" }).click();
  await expect(page.getByRole("heading", { name: "Coach Dashboard" })).toBeVisible();
  await expect(page.getByText("Team A", { exact: true })).toBeVisible();
  await page.screenshot({ path: `test-results/coach-home-${testInfo.project.name}.png`, animations: "disabled" });
  if (page.viewportSize().width < 500) {
    const nav = await page.locator(".topnav").boundingBox();
    expect(nav.height).toBeLessThan(130);
    expect(await page.getByRole("button", { name: "Calendar" }).count()).toBeGreaterThan(0);
  }
  await page.locator(".topnav").getByRole("button", { name: "Practice", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Practice", exact: true })).toBeVisible();
  await expect(page.getByRole("navigation", { name: "Practice workflows" }).getByRole("link", { name: "Book current space" })).toHaveAttribute("aria-current", "page");
  await page.getByRole("link", { name: "Rank practice preferences" }).click();
  await expect(page.getByRole("heading", { name: "Practice signup" })).toBeVisible();
  const preferenceLink = page.getByRole("navigation", { name: "Practice workflows" }).getByRole("link", { name: "Rank practice preferences" });
  await expect(preferenceLink).toHaveAttribute("aria-current", "page");
  await preferenceLink.focus();
  expect(await preferenceLink.evaluate(el => el === document.activeElement)).toBe(true);
  await page.screenshot({ path: `test-results/practice-signup-${testInfo.project.name}.png`, animations: "disabled" });
  await page.getByRole("link", { name: "Open player draft for this season" }).click();
  await expect(page.getByLabel("Season")).toHaveValue("Spring 2026");
  expect(new URL(page.url()).searchParams.get("draftSeason")).toBe("Spring 2026");
  await page.screenshot({ path: `test-results/draft-${testInfo.project.name}.png`, animations: "disabled" });
  expect(await page.evaluate(() => window.scrollY)).toBe(0);
  await page.goBack();
  await expect(page.getByRole("heading", { name: "Practice signup" })).toBeVisible();
});

test("signed-out raw Azure HTML is replaced with accessible sign-in actions", async ({ page }) => {
  await page.route("**/api/me", route => route.fulfill({ status: 401, contentType: "text/html", body: "<!DOCTYPE html><html><body><h1>401 Unauthorized</h1></body></html>" }));
  await page.goto("/#home");
  await expect(page.getByRole("heading", { name: "Sports Scheduler" })).toBeVisible();
  await expect(page.getByText("401 Unauthorized")).toHaveCount(0);
  await expect(page.getByRole("link", { name: "Sign in with Microsoft" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Sign in with Google" })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  await page.emulateMedia({ colorScheme: "dark" });
  await page.reload();
  await expect(page.getByRole("link", { name: "Sign in with Microsoft" })).toBeVisible();
  const contrast = await page.getByRole("link", { name: "Sign in with Microsoft" }).evaluate(el => {
    const style = getComputedStyle(el);
    const luminance = color => {
      const channels = color.match(/\d+/g).slice(0, 3).map(n => Number(n) / 255).map(n => n <= .04045 ? n / 12.92 : ((n + .055) / 1.055) ** 2.4);
      return channels[0] * .2126 + channels[1] * .7152 + channels[2] * .0722;
    };
    const fg = luminance(style.color), bg = luminance(style.backgroundColor);
    return (Math.max(fg, bg) + .05) / (Math.min(fg, bg) + .05);
  });
  expect(contrast).toBeGreaterThan(4.5);
});

test("invited coach sees predicted weekly Ponytail options before team assignment", async ({ page, context }, testInfo) => {
  await context.addInitScript(() => localStorage.setItem("gameswap_leagueId", "AGSA"));
  const me = { userId: "coach", email: "coach@example.test", memberships: [{ leagueId: "AGSA", role: "Coach", team: { division: "AAA" } }] };
  let saved = [];
  const options = [
    { id: "s1", fieldId: "barcroft/field-3", fieldName: "Barcroft #3", date: "2027-04-17", startsOn: "2027-04-13", endsOn: "2027-06-09", recursWeekly: true, startTime: "09:00", endTime: "10:30" },
    { id: "s2", fieldId: "barcroft/field-3", fieldName: "Barcroft #3", date: "2027-04-17", startsOn: "2027-04-13", endsOn: "2027-06-09", recursWeekly: true, startTime: "10:30", endTime: "12:00" },
    { id: "s3", fieldId: "highview/field", fieldName: "Highview", date: "2027-03-21", startsOn: "2027-03-15", endsOn: "2027-06-09", recursWeekly: true, startTime: "09:30", endTime: "11:00" },
    { id: "s4", fieldId: "tuckahoe/field-7", fieldName: "Tuckahoe #2", date: "2027-03-21", startsOn: "2027-03-15", endsOn: "2027-06-09", recursWeekly: true, startTime: "12:00", endTime: "13:30" },
  ];
  await page.route("**/api/**", route => {
    const url = new URL(route.request().url());
    const data = url.pathname === "/api/me" ? me
      : url.pathname === "/api/invites/accept" ? { role: "Coach" }
      : url.pathname === "/api/practice-signup" ? (() => { if (route.request().method() === "PUT") saved = route.request().postDataJSON().optionIds; return { predicted: true, seasonLabel: "Spring 2027", seasons: ["Spring 2027"], division: "AAA", teamId: me.memberships[0].team.teamId || "", source: "League field availability allocations", options, optionIds: saved, teams: [] }; })()
      : [];
    return route.fulfill({ json: { data } });
  });
  await page.goto("/?inviteId=invite&leagueId=AGSA#practice-signup");
  await page.getByRole("button", { name: "Open practice preferences" }).click();
  await expect(page.getByRole("heading", { name: "Practice signup" })).toBeVisible();
  await expect(page.getByText(/PREDICTED practice slots: anticipated from the last two years/)).toBeVisible();
  await expect(page.getByText(/Final assignments come after the county grid is confirmed/)).toBeVisible();
  await expect(page.getByText(/No team assigned yet/)).toBeVisible();
  await expect(page.getByText("Barcroft #3", { exact: true }).first()).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  await capture(page, "predicted-practice", testInfo.project.name);
  await page.getByRole("button", { name: "Add option" }).first().click();
  await page.getByRole("button", { name: "Add option" }).first().click();
  await expect(page.getByRole("button", { name: "Save ranked preferences" })).toBeEnabled();
  me.memberships[0].team.teamId = "Porcupine Pirates";
  await page.reload();
  await expect(page.getByRole("heading", { name: "Practice signup" })).toBeVisible();
  await expect(page.getByText(/No team assigned yet/)).toHaveCount(0);
  await page.getByRole("button", { name: "Add option" }).first().click();
  await page.getByRole("button", { name: "Add option" }).first().click();
  await page.getByRole("button", { name: "Save ranked preferences" }).click();
  await expect(page.getByText("Preferences saved. No space has been reserved.")).toBeVisible();
  await capture(page, "predicted-practice-assigned", testInfo.project.name);
});
