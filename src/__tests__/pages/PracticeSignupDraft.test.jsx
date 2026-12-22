import { beforeEach, describe, expect, it, vi } from "vitest";
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import PracticeSignupPage from "../../pages/PracticeSignupPage";
import DraftPage from "../../pages/DraftPage";
import * as api from "../../lib/api";

vi.mock("../../lib/api", () => ({ apiFetch: vi.fn() }));

const me = { memberships: [{ leagueId: "league", role: "Coach", team: { division: "D", teamId: "A" } }] };
const options = [
  { id: "1", fieldName: "Field One", date: "2026-04-01", startTime: "09:00", endTime: "10:30" },
  { id: "2", fieldName: "Field Two", date: "2026-04-02", startTime: "09:00", endTime: "10:30" },
  { id: "3", fieldName: "Field Three", date: "2026-04-03", startTime: "09:00", endTime: "10:30" },
  { id: "4", fieldName: "Field Four", date: "2026-04-04", startTime: "09:00", endTime: "10:30" },
];
const signup = { seasonLabel: "Spring 2026", seasons: ["Spring 2026"], division: "D", teamId: "A", source: "county.xlsx", asOf: "2026-04-01", options, optionIds: [], teams: [] };
const draft = { season: "Spring", division: "D", status: "active", teams: [{ teamId: "A", name: "Team A" }, { teamId: "B", name: "Team B" }], availableTeams: [], players: [{ playerId: "1", name: "One", rank: 1 }, { playerId: "2", name: "Two", rank: 2 }], picks: [], priorities: [], rounds: 1, current: { overall: 1, round: 1, pickInRound: 1, teamId: "A" }, next: { overall: 2, round: 1, pickInRound: 2, teamId: "B" }, coachTeamId: "A", canManage: false };

beforeEach(() => {
  api.apiFetch.mockReset();
  window.history.replaceState({}, "", "/");
  window.location.search = "";
  window.location.hash = "";
  localStorage.getItem.mockReturnValue(null);
  localStorage.setItem.mockClear();
});

describe("practice signup and draft", () => {
  it("ranks 2–3 distinct options, reorders and saves persisted order", async () => {
    let saved = [];
    api.apiFetch.mockImplementation((path, opts) => {
      if (opts?.method === "PUT") { saved = JSON.parse(opts.body).optionIds; return Promise.resolve({ ...signup, optionIds: saved }); }
      return Promise.resolve({ ...signup, optionIds: saved });
    });
    const { unmount } = render(<PracticeSignupPage leagueId="league" me={me} />);
    await screen.findByText("Field One");
    const save = screen.getByRole("button", { name: "Save ranked preferences" });
    expect(save).toBeDisabled();
    expect(screen.getByText(/Choose 2–3 distinct options/)).toBeInTheDocument();
    expect(screen.getByText("Field Four").compareDocumentPosition(save) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    fireEvent.click(screen.getAllByRole("button", { name: "Add option" })[0]);
    expect(save).toBeDisabled();
    fireEvent.click(screen.getAllByRole("button", { name: "Add option" })[0]);
    fireEvent.click(screen.getByRole("button", { name: "Move option 2 up" }));
    fireEvent.click(save);
    await waitFor(() => expect(saved).toEqual(["2", "1"]));
    expect(screen.getByText(/No space has been reserved/)).toBeInTheDocument();
    unmount();
    render(<PracticeSignupPage leagueId="league" me={me} />);
    await waitFor(() => expect(screen.getAllByRole("button", { name: /Remove option/ })).toHaveLength(2));
    expect(screen.getAllByRole("button", { name: /Remove option/ })[0].parentElement).toHaveTextContent("Field Two");
  });

  it("shows clear empty/import errors and admin priority visibility", async () => {
    api.apiFetch.mockResolvedValue({ ...signup, options: [], teams: [{ division: "D", teamId: "A", teamName: "Team A", optionIds: ["1", "2"] }] });
    render(<PracticeSignupPage leagueId="league" me={{ memberships: [{ leagueId: "league", role: "LeagueAdmin" }] }} />);
    expect(await screen.findByText(/No historical availability/)).toBeInTheDocument();
    expect(screen.getByText(/Field Inventory Import/)).toBeInTheDocument();
    expect(screen.getByText("Team A (D)")).toBeInTheDocument();
    expect(screen.getByRole("navigation", { name: "Practice workflows" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Book current space" })).toHaveAttribute("href", "#practice");
    expect(screen.getByRole("link", { name: "Rank practice preferences" })).toHaveAttribute("aria-current", "page");
  });

  it("explains predicted patterns and allows pre-team coach preferences and commissioner conflicts", async () => {
    const predicted = { ...signup, predicted: true, teamId: "", division: "AAA", seasonLabel: "Spring 2027", seasons: ["Spring 2027"], source: "League field availability allocations", options: [{ ...options[0], date: "2027-04-17", endsOn: "2027-06-09", recursWeekly: true }, options[1]], teams: [{ division: "AAA", teamId: "", coachUserId: "coach", coachName: "coach@example.test", optionIds: ["1", "2"] }], conflicts: [{ optionId: "1", teamIds: ["AAA|coach@example.test", "AAA|another@example.test"] }] };
    api.apiFetch.mockResolvedValue(predicted);
    const { unmount } = render(<PracticeSignupPage leagueId="league" me={{ memberships: [{ leagueId: "league", role: "Coach", team: { division: "AAA" } }] }} />);
    expect(await screen.findByText(/PREDICTED practice slots: anticipated from the last two years/)).toBeInTheDocument();
    expect(screen.getByText(/Final assignments come after the county grid is confirmed/)).toBeInTheDocument();
    expect(screen.getByText(/identify conflicts before the draft and give parents early visibility/)).toBeInTheDocument();
    expect(screen.getByText(/No team assigned yet/)).toBeInTheDocument();
    expect(screen.getByText(/Saturdays · 2027-04-17 to 2027-06-09/)).toBeInTheDocument();
    fireEvent.click(screen.getAllByRole("button", { name: "Add option" })[0]);
    fireEvent.click(screen.getAllByRole("button", { name: "Add option" })[0]);
    expect(screen.getByRole("button", { name: "Save ranked preferences" })).toBeEnabled();
    unmount();
    render(<PracticeSignupPage leagueId="league" me={{ memberships: [{ leagueId: "league", role: "LeagueAdmin" }] }} />);
    expect(await screen.findByText(/Conflict:/)).toHaveTextContent("AAA|coach@example.test");
    expect(screen.getByText("coach@example.test (AAA)")).toBeInTheDocument();
    expect(screen.getByText(/team not assigned/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Assign to/ })).not.toBeInTheDocument();
  });

  it("restores draft context from a shareable URL and remembers changes only for that league", async () => {
    window.history.replaceState({}, "", "/?draftSeason=Shared&draftDivision=D#draft");
    window.location.search = "?draftSeason=Shared&draftDivision=D";
    api.apiFetch.mockImplementation(path => path === "/api/divisions" ? Promise.resolve([{ code: "D", name: "Division D" }]) : Promise.resolve({ ...draft, status: "setup", players: [] }));
    const { unmount } = render(<DraftPage leagueId="league" me={me} />);
    expect(await screen.findByText(/The commissioner has not started/)).toBeInTheDocument();
    expect(screen.getByText(/No roster published yet/)).toBeInTheDocument();
    expect(screen.getByLabelText("Season")).toHaveValue("Shared");
    expect(api.apiFetch).toHaveBeenCalledWith("/api/draft?season=Shared&division=D", expect.anything());
    fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Updated" } });
    expect(localStorage.setItem).toHaveBeenCalledWith("gameswap_draft_context:league", JSON.stringify({ season: "Updated", division: "D" }));
    unmount();
    window.history.replaceState({}, "", "/#draft");
    window.location.search = "";
    localStorage.getItem.mockImplementation(key => key === "gameswap_draft_context:league" ? JSON.stringify({ season: "Updated", division: "D" }) : null);
    const second = render(<DraftPage leagueId="league" me={me} />);
    expect(screen.getByLabelText("Season")).toHaveValue("Updated");
    second.unmount();
    render(<DraftPage leagueId="other" me={{ memberships: [] }} />);
    expect(screen.getByLabelText("Season")).toHaveValue("");
    expect(screen.getByLabelText("Division")).toHaveValue("");
  });

  it("shows current and next team, and sends expected pick and private priority", async () => {
    api.apiFetch.mockImplementation((path, opts) => {
      if (path === "/api/divisions") return Promise.resolve([{ code: "D", name: "Division D" }]);
      if (opts?.method === "POST") return Promise.resolve({ ...draft, picks: [{ overall: 1, round: 1, teamId: "A", playerId: "1" }], current: draft.next });
      return Promise.resolve(draft);
    });
    render(<DraftPage leagueId="league" me={me} />);
    fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
    expect(await screen.findByText(/Round 1, pick 1/)).toBeInTheDocument();
    expect(screen.getByText(/Next:/).parentElement).toHaveTextContent("Team B");
    fireEvent.click(screen.getAllByRole("button", { name: "Prioritize" })[0]);
    fireEvent.click(screen.getByRole("button", { name: "Save personal priorities" }));
    await waitFor(() => expect(api.apiFetch).toHaveBeenCalledWith(expect.stringContaining("/draft/priorities"), expect.objectContaining({ body: JSON.stringify({ playerIds: ["1"], schools: [], positions: [] }) })));
    fireEvent.click(screen.getAllByRole("button", { name: "Pick" })[0]);
    expect(screen.getByRole("dialog")).toHaveTextContent("Draft One for Team A");
    expect(api.apiFetch).not.toHaveBeenCalledWith(expect.stringContaining("/draft/picks"), expect.anything());
    fireEvent.click(screen.getByRole("button", { name: "Confirm pick" }));
    await waitFor(() => expect(api.apiFetch).toHaveBeenCalledWith(expect.stringContaining("/draft/picks"), expect.objectContaining({ body: JSON.stringify({ playerId: "1", expectedPick: 1 }) })));
  });

  it("preserves unsaved personal priorities across polling and mutation responses and retries polling failures", async () => {
    vi.useFakeTimers();
    let fail = false;
    api.apiFetch.mockImplementation((path, opts) => {
      if (path === "/api/divisions") return Promise.resolve([{ code: "D", name: "Division D" }]);
      if (opts?.method === "PUT") return Promise.resolve({ ...draft, priorities: ["1", "2"] });
      if (fail) return Promise.reject(new Error("Connection lost"));
      return Promise.resolve({ ...draft, priorities: ["2"] });
    });
    try {
      render(<DraftPage leagueId="league" me={me} />);
      fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
      await act(async () => { await vi.advanceTimersByTimeAsync(0); });
      expect(screen.getByText("#1 Two")).toBeInTheDocument();
      fireEvent.click(screen.getAllByRole("button", { name: "Prioritize" })[0]);
      expect(screen.getByText("#2 One")).toBeInTheDocument();
      fail = true;
      await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
      expect(screen.getByRole("alert")).toHaveTextContent("Connection lost");
      expect(screen.getByText("#2 One")).toBeInTheDocument();
      fail = false;
      fireEvent.click(screen.getByRole("button", { name: "Retry live updates" }));
      await act(async () => { await vi.advanceTimersByTimeAsync(0); });
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
      expect(screen.getByText("#2 One")).toBeInTheDocument();
      fireEvent.click(screen.getByRole("button", { name: "Save personal priorities" }));
      await act(async () => { await vi.advanceTimersByTimeAsync(0); });
      expect(screen.getByText("#1 One")).toBeInTheDocument();
    } finally { vi.useRealTimers(); }
  });

    it("shows the clock and updates the coach roster immediately after manual, polled timeout picks and completion", async () => {
      vi.useFakeTimers();
      const start = Date.now();
      let board = { ...draft, turnDeadline: new Date(start + 120000).toISOString(), serverTime: new Date(start).toISOString(), turnSeconds: 120 };
      api.apiFetch.mockImplementation((path, opts) => {
        if (path === "/api/divisions") return Promise.resolve([{ code: "D", name: "Division D" }]);
        if (opts?.method === "POST") { board = { ...board, picks: [{ overall: 1, round: 1, teamId: "A", playerId: "1", source: "manual" }], current: draft.next }; }
        return Promise.resolve(board);
      });
      try {
        render(<DraftPage leagueId="league" me={me} />);
        fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
        await act(async () => { await vi.advanceTimersByTimeAsync(0); });
        expect(screen.getByText("2:00")).toBeInTheDocument();
        expect(screen.getByRole("region", { name: "Your team roster" })).toHaveTextContent("No players picked for your team yet");
        fireEvent.click(screen.getAllByRole("button", { name: "Pick" })[0]);
        fireEvent.click(screen.getByRole("button", { name: "Confirm pick" }));
        await act(async () => { await vi.advanceTimersByTimeAsync(0); });
        expect(screen.getByRole("region", { name: "Your team roster" })).toHaveTextContent("One");
        board = { ...board, status: "completed", current: null, next: null, turnDeadline: null, picks: [...board.picks, { overall: 2, round: 1, teamId: "A", playerId: "2", source: "timeout", reason: "coach-priority", actor: "auto-draft", pickedAt: new Date(start + 120000).toISOString() }] };
        await act(async () => { await vi.advanceTimersByTimeAsync(2100); });
        const roster = screen.getByRole("region", { name: "Your team roster" });
        expect(roster).toHaveTextContent("Two");
        expect(roster).toHaveTextContent("Auto-pick: priority list");
        expect(roster).toHaveTextContent("timer expired");
        expect(roster).toHaveTextContent("auto-draft");
        expect(roster.querySelector("time")).toHaveAttribute("datetime", new Date(start + 120000).toISOString());
        expect(screen.getByText("Draft completed.")).toBeInTheDocument();
        expect(roster).toHaveTextContent("One");
        expect(screen.queryByText("Time remaining")).not.toBeInTheDocument();
      } finally { vi.useRealTimers(); }
    });

    it("warns the coach near expiry and displays paused remaining time without a live countdown", async () => {
      vi.useFakeTimers();
      const start = Date.now();
      api.apiFetch.mockImplementation(path => path === "/api/divisions" ? Promise.resolve([{ code: "D", name: "Division D" }]) : Promise.resolve({ ...draft, turnDeadline: new Date(start + 30000).toISOString(), serverTime: new Date(start).toISOString() }));
      try {
        const { unmount } = render(<DraftPage leagueId="league" me={me} />);
        fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
        await act(async () => { await vi.advanceTimersByTimeAsync(0); });
        expect(screen.getByText("0:30")).toBeInTheDocument();
        expect(screen.getByText("Your turn is ending soon.")).toBeInTheDocument();
        unmount();
        api.apiFetch.mockImplementation(path => path === "/api/divisions" ? Promise.resolve([]) : Promise.resolve({ ...draft, status: "paused", remainingSeconds: 75, turnDeadline: null }));
        render(<DraftPage leagueId="league" me={me} />);
        fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
        await act(async () => { await vi.advanceTimersByTimeAsync(0); });
        expect(screen.getByText("1:15")).toBeInTheDocument();
        expect(screen.getByText(/resume restores the remaining time/)).toBeInTheDocument();
      } finally { vi.useRealTimers(); }
    });
  it("shows commissioner controls and explicit practice conflicts/assignments", async () => {
    api.apiFetch.mockImplementation((path) => {
      if (path === "/api/divisions") return Promise.resolve([{ code: "D", name: "Division D" }]);
      if (path.includes("/draft/control")) return Promise.resolve({ ...draft, status: "paused" });
      if (path.includes("/practice-signup/assignments")) return Promise.resolve({ ...signup, assignments: [{ optionId: "1", teamId: "A" }] });
      if (path.includes("/draft")) return Promise.resolve(draft);
      return Promise.resolve({ ...signup, teams: [{ division: "D", teamId: "A", teamName: "Team A", optionIds: ["1"] }], conflicts: [{ optionId: "1", teamIds: ["D|A", "D|B"] }], assignments: [] });
    });
    const admin = { memberships: [{ leagueId: "league", role: "LeagueAdmin" }] };
    const { unmount } = render(<PracticeSignupPage leagueId="league" me={admin} />);
    expect(await screen.findByText(/Conflict:/)).toHaveTextContent("D|A, D|B");
    fireEvent.click(screen.getByRole("button", { name: "Assign to Team A" }));
    await waitFor(() => expect(api.apiFetch).toHaveBeenCalledWith(expect.stringContaining("/practice-signup/assignments"), expect.objectContaining({ body: JSON.stringify({ teamId: "A", division: "D", optionId: "1", remove: false }) })));
    unmount();
    render(<DraftPage leagueId="league" me={admin} />);
    fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
    await screen.findByRole("option", { name: "Division D" });
    fireEvent.change(screen.getByLabelText("Division"), { target: { value: "D" } });
    fireEvent.click(await screen.findByRole("button", { name: "Pause draft" }));
    expect(await screen.findByRole("button", { name: "Resume draft" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Skip missed turn" })).toBeInTheDocument();
  });

  it("renders snake board cells, current and latest highlights, and saves private school/position preferences", async () => {
    const board = { ...draft, rounds: 2, teams: [...draft.teams, { teamId: "C", name: "Team C" }], players: [{ playerId: "1", name: "One", rank: 1, school: "West", position: "Pitcher" }, { playerId: "2", name: "Two", rank: 2, school: "East", position: "Catcher" }], picks: [{ overall: 1, round: 1, pickInRound: 1, teamId: "A", playerId: "1", source: "timeout", reason: "school-position" }, { overall: 2, round: 1, pickInRound: 2, teamId: "B", playerId: null, skipped: true }], current: { overall: 3, round: 1, pickInRound: 3, teamId: "C" } };
    api.apiFetch.mockImplementation((path, opts) => {
      if (path === "/api/divisions") return Promise.resolve([{ code: "D", name: "Division D" }]);
      if (opts?.method === "PUT") return Promise.resolve({ ...board, ...JSON.parse(opts.body), preferredSchools: JSON.parse(opts.body).schools, preferredPositions: JSON.parse(opts.body).positions });
      return Promise.resolve(board);
    });
    render(<DraftPage leagueId="league" me={me} />);
    fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
    const grid = await screen.findByRole("table", { name: /Draft picks by round/ });
    expect(grid.rows).toHaveLength(3);
    expect(grid.rows[0].cells).toHaveLength(4);
    expect(grid.rows[1].cells[1]).toHaveTextContent("One");
    expect(grid.rows[1].cells[1]).toHaveTextContent("West · Pitcher");
    expect(grid.rows[1].cells[1]).toHaveTextContent("Auto · position + school");
    expect(grid.rows[1].cells[2]).toHaveTextContent("Skipped");
    expect(grid.rows[1].cells[2]).toHaveClass("draft-grid__latest");
    expect(grid.rows[1].cells[3]).toHaveClass("draft-grid__clock");
    expect(grid.rows[2].cells[1]).toHaveTextContent("#6");
    expect(grid.rows[2].cells[3]).toHaveTextContent("#4");
    expect(screen.getByRole("region", { name: "Scrollable draft board" })).toHaveAttribute("tabindex", "0");
    fireEvent.click(screen.getByRole("checkbox", { name: "West" }));
    fireEvent.click(screen.getByRole("checkbox", { name: "Pitcher" }));
    fireEvent.click(screen.getByRole("button", { name: "Save personal priorities" }));
    await waitFor(() => expect(api.apiFetch).toHaveBeenCalledWith(expect.stringContaining("/draft/priorities"), expect.objectContaining({ body: JSON.stringify({ playerIds: [], schools: ["West"], positions: ["Pitcher"] }) })));
  });

  it("shows fairness, unavailable-night warning and commissioner placement/undo controls", async () => {
    const board = { ...draft, status: "setup", current: null, next: null, rules: { gradeBalance: true, evaluationGate: true, turnSeconds: 120, firstRoundSeconds: 180, tierCaps: { A: 2 } }, gradeCaps: { "4": 2, "5": 1 }, gradeCounts: { "4": 3, "5": 2 }, practiceNights: { A: "Mon" }, players: [{ playerId: "1", name: "One", grade: "4", evaluated: true, evaluationRank: 1, tier: "A", unavailableNight: "Mon" }], picks: [{ overall: 1, round: 1, teamId: "A", playerId: "1", source: "placement", reason: "head: coach child" }] };
    api.apiFetch.mockImplementation((path, opts) => {
      if (path === "/api/divisions") return Promise.resolve([{ code: "D", name: "Division D" }]);
      if (opts?.method === "POST") return Promise.resolve(board);
      return Promise.resolve(board);
    });
    const { unmount } = render(<DraftPage leagueId="league" me={me} />);
    fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
    expect(await screen.findByText(/Grade balance is enforced/)).toBeInTheDocument();
    expect(screen.getByText(/Tier caps: A: 2/)).toBeInTheDocument();
    expect(screen.getByText(/Warning: your assigned or top-preferred practice night is Mon/)).toBeInTheDocument();
    expect(screen.getByRole("table").rows[1].cells[1]).toHaveTextContent("Commissioner placement");
    unmount();
    const admin = { memberships: [{ leagueId: "league", role: "LeagueAdmin" }] };
    render(<DraftPage leagueId="league" me={admin} />);
    fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
    await screen.findByRole("option", { name: "Division D" });
    fireEvent.change(screen.getByLabelText("Division"), { target: { value: "D" } });
    await screen.findByRole("button", { name: "Run draft-order lottery" });
    expect(screen.getByRole("button", { name: "Place coach child" })).toBeDisabled();
    fireEvent.change(screen.getByLabelText("Undo reason"), { target: { value: "incorrect" } });
    fireEvent.click(screen.getByRole("button", { name: "Undo last pick" }));
    await waitFor(() => expect(api.apiFetch).toHaveBeenCalledWith(expect.stringContaining("/draft/control"), expect.objectContaining({ body: JSON.stringify({ action: "undo", expectedPick: 1, reason: "incorrect" }) })));
  });

  it("keeps tier input editable and blocks starting until setup changes are saved", async () => {
    const board = { ...draft, status: "setup", current: null, next: null, availableTeams: draft.teams, rules: { turnSeconds: 120, firstRoundSeconds: 180, gradeBalance: true, evaluationGate: true } };
    api.apiFetch.mockImplementation((path, opts) => {
      if (path === "/api/divisions") return Promise.resolve([{ code: "D", name: "Division D" }]);
      if (opts?.method === "PUT") return Promise.resolve({ ...board, rules: JSON.parse(opts.body).rules });
      return Promise.resolve(board);
    });
    render(<DraftPage leagueId="league" me={{ memberships: [{ leagueId: "league", role: "LeagueAdmin" }] }} />);
    fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
    await screen.findByRole("option", { name: "Division D" });
    fireEvent.change(screen.getByLabelText("Division"), { target: { value: "D" } });
    const start = await screen.findByRole("button", { name: "Start draft" });
    expect(start).toBeEnabled();
    const caps = screen.getByLabelText("Tier caps per team (A=2,B=3)");
    fireEvent.change(caps, { target: { value: "A=2," } });
    expect(caps).toHaveValue("A=2,");
    expect(start).toBeDisabled();
    expect(screen.getByText("Save your order and rules before starting the draft.")).toBeInTheDocument();
    fireEvent.change(caps, { target: { value: "A=2,B=3" } });
    fireEvent.click(screen.getByRole("button", { name: "Save order and rules" }));
    await waitFor(() => expect(api.apiFetch).toHaveBeenCalledWith(expect.stringContaining("/draft?"), expect.objectContaining({ method: "PUT", body: expect.stringContaining('"tierCaps":{"A":2,"B":3}') })));
    expect(start).toBeEnabled();
  });

  it("does not fabricate a live clock and hides commissioner pick controls", async () => {
    api.apiFetch.mockImplementation(path => path === "/api/divisions" ? Promise.resolve([{ code: "D", name: "Division D" }]) : Promise.resolve(draft));
    render(<DraftPage leagueId="league" me={{ memberships: [{ leagueId: "league", role: "LeagueAdmin" }] }} />);
    fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
    await screen.findByRole("option", { name: "Division D" });
    fireEvent.change(screen.getByLabelText("Division"), { target: { value: "D" } });
    expect(await screen.findByText("Waiting for server clock")).toBeInTheDocument();
    expect(screen.queryByText("2:00")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Pick", exact: true })).not.toBeInTheDocument();
  });

  it("preserves unsaved setup changes during a roster import and labels the paused board pick", async () => {
    const board = { ...draft, status: "setup", current: null, next: null, availableTeams: draft.teams, rules: { turnSeconds: 120 } };
    api.apiFetch.mockImplementation((path) => {
      if (path === "/api/divisions") return Promise.resolve([{ code: "D", name: "Division D" }]);
      if (path.includes("/draft/roster")) return Promise.resolve({ imported: 2, errors: [] });
      return Promise.resolve(board);
    });
    const { unmount } = render(<DraftPage leagueId="league" me={{ memberships: [{ leagueId: "league", role: "LeagueAdmin" }] }} />);
    fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
    await screen.findByRole("option", { name: "Division D" });
    fireEvent.change(screen.getByLabelText("Division"), { target: { value: "D" } });
    await screen.findByRole("button", { name: "Start draft" });
    fireEvent.change(screen.getByLabelText("Tier caps per team (A=2,B=3)"), { target: { value: "A=2," } });
    fireEvent.change(screen.getByLabelText("Roster file"), { target: { files: [new File(["playerId,name"], "roster.csv", { type: "text/csv" })] } });
    fireEvent.click(screen.getByRole("button", { name: "Import roster" }));
    expect(await screen.findByText("2 players imported.")).toBeInTheDocument();
    expect(screen.getByLabelText("Tier caps per team (A=2,B=3)")).toHaveValue("A=2,");
    unmount();
    api.apiFetch.mockImplementation(path => path === "/api/divisions" ? Promise.resolve([{ code: "D", name: "Division D" }]) : Promise.resolve({ ...draft, status: "paused", remainingSeconds: 75 }));
    render(<DraftPage leagueId="league" me={me} />);
    fireEvent.change(screen.getByLabelText("Season"), { target: { value: "Spring" } });
    expect(await screen.findByText("Current pick · paused")).toBeInTheDocument();
    expect(screen.getByRole("table").rows[1].cells[1]).toHaveAttribute("aria-label", expect.stringContaining("current pick, paused"));
  });
});
