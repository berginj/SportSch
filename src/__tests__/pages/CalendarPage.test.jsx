import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import CalendarPage from "../../pages/CalendarPage";
import * as api from "../../lib/api";

vi.mock("../../lib/api", () => ({
  apiFetch: vi.fn(),
}));

vi.mock("../../lib/telemetry", () => ({
  trackEvent: vi.fn(),
}));

vi.mock("@daypilot/daypilot-lite-react", () => ({
  DayPilotScheduler: function DayPilotSchedulerMock({ events = [], onEventClick }) {
    return (
      <div data-testid="daypilot-scheduler">
        {events.map((event) => (
          <button key={event.id} type="button" onClick={() => onEventClick?.({ e: { data: event } })}>
            {event.text}
          </button>
        ))}
      </div>
    );
  },
  DayPilotMonth: function DayPilotMonthMock({ events = [], onEventClick }) {
    return (
      <div data-testid="daypilot-month">
        {events.map((event) => (
          <button key={event.id} type="button" onClick={() => onEventClick?.({ e: { data: event } })}>
            {event.text}
          </button>
        ))}
      </div>
    );
  },
}));

vi.mock("../../components/LeaguePicker", () => ({
  default: function LeaguePicker() {
    return <div data-testid="league-picker" />;
  },
}));

vi.mock("../../components/StatusCard", () => ({
  default: function StatusCard() {
    return null;
  },
}));

vi.mock("../../components/Toast", () => ({
  default: function Toast() {
    return null;
  },
}));

vi.mock("../../components/Dialogs", () => ({
  ConfirmDialog: function ConfirmDialog() {
    return null;
  },
  PromptDialog: function PromptDialog() {
    return null;
  },
}));

vi.mock("../../lib/useDialogs", () => ({
  useConfirmDialog: () => ({
    confirmState: null,
    requestConfirm: vi.fn(),
    handleConfirm: vi.fn(),
    handleCancel: vi.fn(),
  }),
  usePromptDialog: () => ({
    promptState: null,
    promptValue: "",
    setPromptValue: vi.fn(),
    requestPrompt: vi.fn(),
    handleConfirm: vi.fn(),
    handleCancel: vi.fn(),
  }),
}));

function mockCalendarApi({
  events = [],
  slots = [
    {
      slotId: "slot-1",
      division: "U12",
      gameDate: "2026-04-07",
      startTime: "18:00",
      endTime: "20:00",
      fieldKey: "FIELD-1",
      displayName: "Field 1",
      gameType: "game",
      status: "Confirmed",
      homeTeamId: "TEAM-1",
      awayTeamId: "",
      confirmedTeamId: "TEAM-2",
      isAvailability: false,
    },
  ],
  divisions = [
    { code: "U12", name: "Under 12" },
    { code: "U10", name: "Under 10" },
  ],
} = {}) {
  api.apiFetch.mockImplementation((path) => {
    const url = String(path || "");
    const parsedUrl = new URL(url, "https://example.test");
    const division = (parsedUrl.searchParams.get("division") || "").trim();
    const activeStatuses = new Set(
      ((parsedUrl.searchParams.get("status") || "").trim())
        .split(",")
        .map((value) => value.trim())
        .filter(Boolean)
    );
    if (url === "/api/league") {
      return Promise.resolve({
        season: {
          springStart: "2026-04-01",
          springEnd: "2026-06-30",
        },
      });
    }
    if (url === "/api/divisions") {
      return Promise.resolve(divisions);
    }
    if (url === "/api/fields") {
      return Promise.resolve([{ fieldKey: "FIELD-1", displayName: "Field 1" }]);
    }
    if (url.startsWith("/api/events?")) {
      if (Array.isArray(events)) return Promise.resolve(events);
      return Promise.resolve(events[division] || events.default || []);
    }
    if (url.startsWith("/api/slots?")) {
      const slotList = Array.isArray(slots) ? slots : (slots[division] || slots.default || []);
      const filteredSlots = !activeStatuses.size
        ? slotList
        : slotList.filter((slot) => activeStatuses.has((slot?.status || "").trim()));
      return Promise.resolve({
        items: filteredSlots,
        continuationToken: "",
        hasMore: false,
        pageSize: filteredSlots.length,
      });
    }
    throw new Error(`Unexpected apiFetch call: ${url}`);
  });
}

function renderCalendarPage({
  me = {
    memberships: [{ leagueId: "league-1", role: "Coach", team: { division: "U12", teamId: "TEAM-1" } }],
  },
} = {}) {
  return render(<CalendarPage me={me} leagueId="league-1" setLeagueId={vi.fn()} />);
}

async function expandWeekCards() {
  await screen.findByTestId("daypilot-scheduler");
}

describe("CalendarPage", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    window.location.search = "";
    window.location.hash = "";
    window.history.replaceState({}, "", "/");
    localStorage.getItem.mockImplementation((key) => {
      if (key === "calendar-use-new-view") return "true";
      return null;
    });
    mockCalendarApi();
  });

  it("does not open the edit modal from week cards for non-admin users", async () => {
    renderCalendarPage();

    const matchup = await screen.findByText("TEAM-1 vs TEAM-2");
    fireEvent.click(matchup);

    expect(screen.queryByRole("dialog", { name: /Edit scheduled game/i })).not.toBeInTheDocument();
  });

  it("shows result count and active filters and resets to the season defaults", async () => {
    window.history.replaceState({}, "", "/?division=U12&showEvents=0#calendar");
    window.location.search = "?division=U12&showEvents=0";
    renderCalendarPage();
    expect(await screen.findByText("1 result")).toBeInTheDocument();
    expect(screen.getByLabelText("Active filters")).toHaveTextContent("Events hidden");
    fireEvent.click(screen.getAllByRole("button", { name: "Reset filters" })[0]);
    expect(screen.getByLabelText("Events")).toBeChecked();
    expect(screen.queryByLabelText("Active filters")).not.toBeInTheDocument();
    window.location.search = "";
  });

  it("defaults to SportsEngine and allows explicit GameChanger team selection", async () => {
    window.history.replaceState({}, "", "/?status=Confirmed#calendar");
    window.location.search = "?status=Confirmed";
    renderCalendarPage({ me: { memberships: [{ leagueId: "league-1", role: "LeagueAdmin" }] } });
    await screen.findByText("1 result");
    expect(screen.getByLabelText("Export format")).toHaveValue("sportsengine");
    fireEvent.change(screen.getByLabelText("Export format"), { target: { value: "gamechanger" } });
    expect(screen.getByText(/GameChanger is a file import/)).toBeInTheDocument();
    expect(screen.getByLabelText("GameChanger team")).toHaveValue("");
    fireEvent.change(screen.getByLabelText("GameChanger team"), { target: { value: "TEAM-1" } });
    expect(screen.getByLabelText("GameChanger team")).toHaveValue("TEAM-1");
    window.location.search = "";
  });

  it("shows eventDate events in week cards", async () => {
    mockCalendarApi({
      events: [
        {
          eventId: "event-1",
          title: "Skills Clinic",
          type: "Practice",
          eventDate: "2026-04-08",
          startTime: "17:30",
          endTime: "19:00",
          location: "Field 1",
          notes: "Bring catching gear.",
        },
      ],
      slots: [],
    });

    renderCalendarPage();

    expect(await screen.findByText("Practice: Skills Clinic")).toBeInTheDocument();
    expect(screen.getAllByText(/17:30-19:00/).length).toBeGreaterThan(0);
  });

  it("shows accept actions for coaches on open week-card slots", async () => {
    mockCalendarApi({
      slots: [
        {
          slotId: "slot-open-1",
          division: "U12",
          gameDate: "2026-04-07",
          startTime: "18:00",
          endTime: "20:00",
          fieldKey: "FIELD-1",
          displayName: "Field 1",
          gameType: "game",
          status: "Open",
          offeringTeamId: "TEAM-1",
          isAvailability: false,
        },
      ],
    });

    renderCalendarPage({
      me: {
        memberships: [{ leagueId: "league-1", role: "Coach", team: { division: "U12", teamId: "TEAM-9" } }],
      },
    });

    fireEvent.click(await screen.findByRole("button", { name: /TEAM-1 vs TBD \| U12 \| Open/i }));
    expect(await screen.findByRole("button", { name: "Accept" })).toBeInTheDocument();
  });

  it("reloads calendar data when a server-backed filter changes", async () => {
    mockCalendarApi({
      slots: {
        default: [
          {
            slotId: "slot-1",
            division: "U12",
            gameDate: "2026-04-07",
            startTime: "18:00",
            endTime: "20:00",
            fieldKey: "FIELD-1",
            displayName: "Field 1",
            gameType: "game",
            status: "Confirmed",
            homeTeamId: "TEAM-1",
            awayTeamId: "TEAM-2",
            isAvailability: false,
          },
        ],
        U10: [
          {
            slotId: "slot-2",
            division: "U10",
            gameDate: "2026-04-07",
            startTime: "18:30",
            endTime: "20:00",
            fieldKey: "FIELD-1",
            displayName: "Field 1",
            gameType: "game",
            status: "Confirmed",
            homeTeamId: "TEAM-3",
            awayTeamId: "TEAM-4",
            isAvailability: false,
          },
        ],
      },
    });

    renderCalendarPage();

    await expandWeekCards();

    expect(await screen.findByText("TEAM-1 vs TEAM-2")).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Division"), { target: { value: "U10" } });

    expect(await screen.findByText("TEAM-3 vs TEAM-4")).toBeInTheDocument();
  });

  it("preserves explicit disabled filters on reload and writes them to the URL", async () => {
    window.history.replaceState({}, "", "/?division=U12&showSlots=0&showEvents=0#calendar");
    window.location.search = "?division=U12&showSlots=0&showEvents=0";
    const replaceStateSpy = vi.spyOn(window.history, "replaceState");
    renderCalendarPage();
    await waitFor(() => expect(screen.getByLabelText("Slots")).not.toBeChecked());
    expect(screen.getByLabelText("Events")).not.toBeChecked();
    expect(replaceStateSpy.mock.calls.some((call) => String(call[2]).includes("showSlots=0") && String(call[2]).includes("showEvents=0"))).toBe(true);
    window.location.search = "";
  });

  it("filters the current page view by team without reloading data", async () => {
    mockCalendarApi({
      slots: [
        {
          slotId: "slot-team-1",
          division: "U12",
          gameDate: "2026-04-07",
          startTime: "18:00",
          endTime: "20:00",
          fieldKey: "FIELD-1",
          displayName: "Field 1",
          gameType: "game",
          status: "Confirmed",
          homeTeamId: "TEAM-1",
          awayTeamId: "TEAM-2",
          isAvailability: false,
        },
        {
          slotId: "slot-team-2",
          division: "U12",
          gameDate: "2026-04-08",
          startTime: "18:00",
          endTime: "20:00",
          fieldKey: "FIELD-1",
          displayName: "Field 1",
          gameType: "game",
          status: "Confirmed",
          homeTeamId: "TEAM-3",
          awayTeamId: "TEAM-4",
          isAvailability: false,
        },
      ],
    });

    renderCalendarPage();

    await expandWeekCards();

    expect((await screen.findAllByText(/TEAM-1 vs TEAM-2/)).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/TEAM-3 vs TEAM-4/).length).toBeGreaterThan(0);

    fireEvent.change(screen.getByLabelText("Team"), { target: { value: "TEAM-1" } });

    expect((await screen.findAllByText(/TEAM-1 vs TEAM-2/)).length).toBeGreaterThan(0);
    expect(screen.queryAllByText(/TEAM-3 vs TEAM-4/)).toHaveLength(0);
  });

  it("offers a coach quick view for My Team", async () => {
    mockCalendarApi({
      slots: [
        {
          slotId: "slot-team-1",
          division: "U12",
          gameDate: "2026-04-07",
          startTime: "18:00",
          endTime: "20:00",
          fieldKey: "FIELD-1",
          displayName: "Field 1",
          gameType: "game",
          status: "Confirmed",
          homeTeamId: "TEAM-1",
          awayTeamId: "TEAM-2",
          isAvailability: false,
        },
        {
          slotId: "slot-team-2",
          division: "U12",
          gameDate: "2026-04-08",
          startTime: "18:00",
          endTime: "20:00",
          fieldKey: "FIELD-1",
          displayName: "Field 1",
          gameType: "game",
          status: "Confirmed",
          homeTeamId: "TEAM-3",
          awayTeamId: "TEAM-4",
          isAvailability: false,
        },
      ],
    });

    renderCalendarPage();

    await expandWeekCards();

    expect((await screen.findAllByText(/TEAM-1 vs TEAM-2/)).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/TEAM-3 vs TEAM-4/).length).toBeGreaterThan(0);

    fireEvent.click(screen.getByRole("button", { name: "My Team" }));

    expect((await screen.findAllByText(/TEAM-1 vs TEAM-2/)).length).toBeGreaterThan(0);
    expect(screen.queryAllByText(/TEAM-3 vs TEAM-4/)).toHaveLength(0);
  });

  it("defaults league admins to open slots when the calendar URL has no filters", async () => {
    mockCalendarApi({
      events: [
        {
          eventId: "event-1",
          title: "Skills Clinic",
          type: "Practice",
          eventDate: "2026-04-08",
          startTime: "17:30",
          endTime: "19:00",
          location: "Field 1",
        },
      ],
      slots: [
        {
          slotId: "slot-open-1",
          division: "U12",
          gameDate: "2026-04-07",
          startTime: "18:00",
          endTime: "20:00",
          fieldKey: "FIELD-1",
          displayName: "Field 1",
          gameType: "game",
          status: "Open",
          offeringTeamId: "TEAM-1",
          isAvailability: false,
        },
        {
          slotId: "slot-confirmed-1",
          division: "U12",
          gameDate: "2026-04-08",
          startTime: "18:00",
          endTime: "20:00",
          fieldKey: "FIELD-1",
          displayName: "Field 1",
          gameType: "game",
          status: "Confirmed",
          homeTeamId: "TEAM-3",
          awayTeamId: "TEAM-4",
          isAvailability: false,
        },
      ],
    });

    renderCalendarPage({
      me: {
        memberships: [{ leagueId: "league-1", role: "LeagueAdmin" }],
      },
    });

    await expandWeekCards();

    expect((await screen.findAllByText(/TEAM-1 vs TBD/)).length).toBeGreaterThan(0);
    expect(screen.queryAllByText(/TEAM-3 vs TEAM-4/)).toHaveLength(0);
    expect(screen.queryByText(/^Practice: Skills Clinic/)).not.toBeInTheDocument();

    const apiPaths = api.apiFetch.mock.calls.map(([path]) => String(path || ""));
    expect(apiPaths.some((path) => path.startsWith("/api/events?"))).toBe(false);
    expect(apiPaths.some((path) => path.startsWith("/api/slots?") && path.includes("status=Open"))).toBe(true);
  });

  it("lets admins replace the default open-slot view with explicit filters", async () => {
    mockCalendarApi({
      events: [
        {
          eventId: "event-1",
          title: "Skills Clinic",
          type: "Practice",
          eventDate: "2026-04-08",
          startTime: "17:30",
          endTime: "19:00",
          location: "Field 1",
        },
      ],
      slots: [
        {
          slotId: "slot-open-1",
          division: "U12",
          gameDate: "2026-04-07",
          startTime: "18:00",
          endTime: "20:00",
          fieldKey: "FIELD-1",
          displayName: "Field 1",
          gameType: "game",
          status: "Open",
          offeringTeamId: "TEAM-1",
          isAvailability: false,
        },
        {
          slotId: "slot-confirmed-1",
          division: "U12",
          gameDate: "2026-04-08",
          startTime: "18:00",
          endTime: "20:00",
          fieldKey: "FIELD-1",
          displayName: "Field 1",
          gameType: "game",
          status: "Confirmed",
          homeTeamId: "TEAM-3",
          awayTeamId: "TEAM-4",
          isAvailability: false,
        },
      ],
    });

    renderCalendarPage({
      me: {
        memberships: [{ leagueId: "league-1", role: "LeagueAdmin" }],
      },
    });

    await expandWeekCards();

    expect((await screen.findAllByText(/TEAM-1 vs TBD/)).length).toBeGreaterThan(0);
    expect(screen.queryAllByText(/TEAM-3 vs TEAM-4/)).toHaveLength(0);
    expect(screen.queryByText(/^Practice: Skills Clinic/)).not.toBeInTheDocument();

    fireEvent.click(screen.getByLabelText("Events"));
    fireEvent.click(screen.getByLabelText("Confirmed"));
    fireEvent.click(screen.getByLabelText("Open"));

    expect((await screen.findAllByText(/TEAM-3 vs TEAM-4/)).length).toBeGreaterThan(0);
    expect(screen.queryAllByText(/TEAM-1 vs TBD/)).toHaveLength(0);
    expect(screen.getByRole("button", { name: /^Practice: Skills Clinic/ })).toBeInTheDocument();
    expect(screen.getByLabelText("Events")).toBeChecked();
    expect(screen.getByLabelText("Confirmed")).toBeChecked();
    expect(screen.getByLabelText("Open")).not.toBeChecked();
  });
});
