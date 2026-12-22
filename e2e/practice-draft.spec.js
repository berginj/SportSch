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

test("coach sees live draft countdown and roster after a timed pick and completion", async ({ page, context }, testInfo) => {
  await context.addInitScript(() => localStorage.setItem("gameswap_leagueId", "league"));
  const me = { userId: "coach", email: "coach@example.test", memberships: [{ leagueId: "league", role: "Coach", team: { division: "D", teamId: "A" } }] };
  const players = [{ playerId: "1", name: "One", rank: 1, school: "West", position: "Pitcher" }, { playerId: "2", name: "Two", rank: 2, school: "East", position: "Catcher" }];
  let board = { season: "Spring", division: "D", status: "active", teams: [{ teamId: "A", name: "Team A" }, { teamId: "B", name: "Team B" }], availableTeams: [], players, picks: [], priorities: [], rounds: 1, current: { overall: 1, round: 1, pickInRound: 1, teamId: "A" }, next: { overall: 2, round: 1, pickInRound: 2, teamId: "B" }, coachTeamId: "A", canManage: false, turnSeconds: 120 };
  await page.route("**/api/**", route => {
    const url = new URL(route.request().url());
    if (url.pathname === "/api/draft" && route.request().method() === "GET" && !board.picks.length) {
      board = { ...board, serverTime: new Date().toISOString(), turnDeadline: new Date(Date.now() + 120000).toISOString() };
    }
    const data = url.pathname === "/api/me" ? me : url.pathname === "/api/divisions" ? [{ code: "D", name: "Division D" }] : url.pathname === "/api/draft" ? board : [];
    return route.fulfill({ json: { data } });
  });
  await page.goto("/?draftSeason=Spring&draftDivision=D#draft");
  await expect(page.getByRole("heading", { name: "Player draft" })).toBeVisible();
  await expect(page.getByText("Time remaining:")).toBeVisible();
  await expect(page.getByRole("region", { name: "Your team roster" })).toContainText("No players picked");
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  await capture(page, "draft-timer", testInfo.project.name);
  board = { ...board, status: "completed", current: null, next: null, turnDeadline: null, picks: [{ overall: 1, round: 1, teamId: "A", playerId: "1", source: "timeout", reason: "coach-priority", actor: "auto-draft", pickedAt: new Date().toISOString() }, { overall: 2, round: 1, teamId: "B", playerId: "2", source: "manual" }] };
  await expect(page.getByRole("region", { name: "Your team roster" })).toContainText("One", { timeout: 7000 });
  await expect(page.getByRole("region", { name: "Your team roster" })).toContainText("Auto-pick: priority list");
  await expect(page.getByRole("region", { name: "Your team roster" })).not.toContainText("Two");
  await expect(page.getByText("Draft completed.")).toBeVisible();
  await capture(page, "draft-roster-completed", testInfo.project.name);
});

test("draft board remains scrollable within its region and shows snake rounds and live highlights", async ({ page, context }, testInfo) => {
  await context.addInitScript(() => localStorage.setItem("gameswap_leagueId", "league"));
  const me = { userId: "coach", email: "coach@example.test", memberships: [{ leagueId: "league", role: "Coach", team: { division: "D", teamId: "A" } }] };
  const teams = ["A", "B", "C", "D"].map(teamId => ({ teamId, name: `Team ${teamId}` }));
  const players = [{ playerId: "1", name: "One", rank: 1, school: "West", position: "Pitcher", grade: "4", evaluated: true, evaluationRank: 1, tier: "A", unavailableNight: "Mon" }, { playerId: "2", name: "Two", rank: 2, school: "East", position: "Catcher", grade: "5", evaluated: false, tier: "B" }];
  let board = { season: "Spring", division: "D", status: "active", teams, availableTeams: [], players, picks: [{ overall: 1, round: 1, pickInRound: 1, teamId: "A", playerId: "1", source: "timeout", reason: "school-position" }], priorities: [], preferredSchools: [], preferredPositions: [], rounds: 3, current: { overall: 2, round: 1, pickInRound: 2, teamId: "B" }, next: { overall: 3, round: 1, pickInRound: 3, teamId: "C" }, coachTeamId: "A", canManage: false, rules: { gradeBalance: true, evaluationGate: true, tierCaps: { A: 2 }, turnSeconds: 120, firstRoundSeconds: 180 }, gradeCounts: { "4": 3, "5": 2 }, gradeCaps: { "4": 2, "5": 1 }, practiceNights: { A: "Mon" } };
  await page.route("**/api/**", route => {
    const path = new URL(route.request().url()).pathname;
    const data = path === "/api/me" ? me : path === "/api/divisions" ? [{ code: "D", name: "Division D" }] : path === "/api/draft" ? board : [];
    return route.fulfill({ json: { data } });
  });
  await page.goto("/?draftSeason=Spring&draftDivision=D#draft");
  const grid = page.getByRole("table", { name: /Draft picks by round/ });
  await expect(grid).toBeVisible();
  await expect(grid.locator("tbody tr")).toHaveCount(3);
  await expect(grid.locator("tbody tr").nth(0).locator("td").nth(0)).toContainText("West · Pitcher");
  await expect(grid.locator("tbody tr").nth(0).locator("td").nth(0)).toContainText("Grade 4");
  await expect(page.getByText("Warning: your assigned or top-preferred practice night is Mon.")).toBeVisible();
  await expect(grid.locator("tbody tr").nth(0).locator("td").nth(0)).toHaveClass(/draft-grid__latest/);
  await expect(grid.locator("tbody tr").nth(0).locator("td").nth(1)).toHaveClass(/draft-grid__clock/);
  await expect(grid.locator("tbody tr").nth(1).locator("td").nth(0)).toContainText("#8");
  await expect(grid.locator("tbody tr").nth(1).locator("td").nth(3)).toContainText("#5");
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  const scroll = page.getByRole("region", { name: "Scrollable draft board" });
  if (page.viewportSize().width < 500) {
    expect(await scroll.evaluate(el => el.scrollWidth > el.clientWidth)).toBe(true);
    await scroll.evaluate(el => { el.scrollLeft = el.scrollWidth; });
    expect(await scroll.evaluate(el => el.scrollLeft)).toBeGreaterThan(0);
    await scroll.evaluate(el => { el.scrollLeft = 0; });
  }
  await capture(page, "draft-board-grid", testInfo.project.name);
  board = { ...board, picks: [...board.picks, { overall: 2, round: 1, pickInRound: 2, teamId: "B", playerId: null, skipped: true }], current: { overall: 3, round: 1, pickInRound: 3, teamId: "C" } };
  await expect(grid.locator("tbody tr").nth(0).locator("td").nth(1)).toContainText("Skipped", { timeout: 7000 });
  await expect(grid.locator("tbody tr").nth(0).locator("td").nth(1)).toHaveClass(/draft-grid__latest/);
  await expect(grid.locator("tbody tr").nth(0).locator("td").nth(2)).toHaveClass(/draft-grid__clock/);
  await capture(page, "draft-board-grid-live", testInfo.project.name);
});

test("commissioner and coach draft states stay usable across viewport widths", async ({ page, context }, testInfo) => {
  await context.addInitScript(() => localStorage.setItem("gameswap_leagueId", "league"));
  const me = { userId: "admin", email: "admin@example.test", memberships: [{ leagueId: "league", role: "LeagueAdmin" }] };
  const teams = ["A", "B", "C", "D"].map(teamId => ({ teamId, name: `Team ${teamId}` }));
  const players = [{ playerId: "1", name: "A player with a longer name for layout checks", grade: "4", evaluated: true, evaluationRank: 1, tier: "A" }, { playerId: "2", name: "Two", grade: "5", tier: "B" }];
  let board = { season: "Spring", division: "D", status: "setup", teams, availableTeams: teams, players, picks: [], priorities: [], rounds: 2, current: null, next: null, rules: { gradeBalance: true, evaluationGate: true, turnSeconds: 120, firstRoundSeconds: 180, tierCaps: { A: 2 } } };
  await page.route("**/api/**", route => {
    const path = new URL(route.request().url()).pathname;
    const data = path === "/api/me" ? me : path === "/api/divisions" ? [{ code: "D", name: "Division D" }] : path === "/api/draft" ? board : [];
    return route.fulfill({ json: { data } });
  });
  await page.goto("/?draftSeason=Spring&draftDivision=D#draft");
  await expect(page.getByRole("heading", { name: "Commissioner setup" })).toBeVisible();
  for (const width of [360, 768, 1280]) {
    await page.setViewportSize({ width, height: 900 });
    const overflow = await page.evaluate(() => [...document.querySelectorAll("body *")].filter(el => el.getBoundingClientRect().right > window.innerWidth + 1 && getComputedStyle(el).position !== "fixed" && !el.closest(".draft-grid-scroll")).map(el => `${el.tagName}.${el.className}`).slice(0, 8));
    expect(overflow, `Page overflow at ${width}px`).toEqual([]);
    if (width === 360) await capture(page, "draft-polish-setup", `${testInfo.project.name}-${width}`);
  }
  await page.setViewportSize({ width: testInfo.project.name === "chromium" ? 1280 : 393, height: 900 });
  await capture(page, "draft-polish-setup", testInfo.project.name);
  await expect(page.getByRole("button", { name: "Pick", exact: true })).toHaveCount(0);
  board = { ...board, status: "paused", current: { overall: 1, round: 1, teamId: "A" }, remainingSeconds: 75, picks: [{ overall: 2, round: 1, teamId: "B", playerId: "1", source: "placement", reason: "head: coach child" }] };
  await page.reload();
  await expect(page.getByText("Clock paused:")).toBeVisible();
  await expect(page.getByText("Current pick (paused):")).toBeVisible();
  await expect(page.getByText("1:15")).toBeVisible();
  await expect(page.getByRole("button", { name: "Resume draft" })).toBeVisible();
  await capture(page, "draft-polish-paused", testInfo.project.name);
  board = { ...board, status: "completed", current: null, remainingSeconds: null };
  await page.reload();
  await expect(page.getByText("Draft completed.")).toBeVisible();
  await capture(page, "draft-polish-completed", testInfo.project.name);
});
