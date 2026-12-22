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
    await waitFor(() => expect(api.apiFetch).toHaveBeenCalledWith(expect.stringContaining("/draft/priorities"), expect.objectContaining({ body: JSON.stringify({ playerIds: ["1"] }) })));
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
});
