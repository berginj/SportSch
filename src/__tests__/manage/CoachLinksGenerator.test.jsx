import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import CoachLinksGenerator from "../../manage/CoachLinksGenerator";
import * as api from "../../lib/api";

vi.mock("../../lib/api", () => ({
  apiFetch: vi.fn(),
}));

vi.mock("../../components/Toast", () => ({
  default: function Toast() {
    return null;
  },
}));

const teams = [
  { teamId: "TIGERS", name: "Tigers", division: "10U" },
  { teamId: "LIONS", name: "Lions", division: "10U" },
];

const origin = window.location.origin;
const fullLink = (teamId) => `${origin}/?leagueId=league-1&teamId=${teamId}#coach-setup`;

function mockApi(shortenResponse) {
  api.apiFetch.mockImplementation(async (path) => {
    if (path === "/api/teams") return teams;
    if (path === "/api/share-links/shorten") {
      if (shortenResponse instanceof Error) throw shortenResponse;
      return shortenResponse;
    }
    throw new Error(`Unexpected ${path}`);
  });
}

describe("CoachLinksGenerator short links", () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it("shows full links until short links are requested, then swaps in Bitly links", async () => {
    mockApi({
      configured: true,
      items: [
        { url: fullLink("TIGERS"), shortUrl: "https://bit.ly/tigers", shortened: true },
        { url: fullLink("LIONS"), shortUrl: "https://bit.ly/lions", shortened: true },
      ],
    });
    render(<CoachLinksGenerator leagueId="league-1" />);

    expect(await screen.findByDisplayValue(fullLink("TIGERS"))).toBeInTheDocument();
    expect(api.apiFetch).not.toHaveBeenCalledWith("/api/share-links/shorten", expect.anything());

    fireEvent.click(screen.getByRole("button", { name: "Create Short Links" }));

    expect(await screen.findByDisplayValue("https://bit.ly/tigers")).toBeInTheDocument();
    expect(screen.getByDisplayValue("https://bit.ly/lions")).toBeInTheDocument();
    const call = api.apiFetch.mock.calls.find(([path]) => path === "/api/share-links/shorten");
    expect(call[1].leagueId).toBe("league-1");
    expect(JSON.parse(call[1].body).urls).toEqual([fullLink("TIGERS"), fullLink("LIONS")]);
  });

  it("keeps full links and explains when Bitly is not configured", async () => {
    mockApi({
      configured: false,
      items: [
        { url: fullLink("TIGERS"), shortUrl: null, shortened: false, reason: "BITLY_NOT_CONFIGURED" },
        { url: fullLink("LIONS"), shortUrl: null, shortened: false, reason: "BITLY_NOT_CONFIGURED" },
      ],
    });
    render(<CoachLinksGenerator leagueId="league-1" />);
    await screen.findByDisplayValue(fullLink("TIGERS"));

    fireEvent.click(screen.getByRole("button", { name: "Create Short Links" }));

    expect(await screen.findByText(/not configured for this deployment/i)).toBeInTheDocument();
    expect(screen.getByDisplayValue(fullLink("TIGERS"))).toBeInTheDocument();
  });

  it("uses short links where available and reports partial Bitly failures", async () => {
    mockApi({
      configured: true,
      items: [
        { url: fullLink("TIGERS"), shortUrl: "https://bit.ly/tigers", shortened: true },
        { url: fullLink("LIONS"), shortUrl: null, shortened: false, reason: "BITLY_UNAVAILABLE" },
      ],
    });
    render(<CoachLinksGenerator leagueId="league-1" />);
    await screen.findByDisplayValue(fullLink("TIGERS"));

    fireEvent.click(screen.getByRole("button", { name: "Create Short Links" }));

    expect(await screen.findByText(/1 of 2 links could not be shortened/i)).toBeInTheDocument();
    expect(screen.getByDisplayValue("https://bit.ly/tigers")).toBeInTheDocument();
    expect(screen.getByDisplayValue(fullLink("LIONS"))).toBeInTheDocument();
  });

  it("shows an error and keeps full links when the shorten request fails", async () => {
    mockApi(new Error("Service down"));
    render(<CoachLinksGenerator leagueId="league-1" />);
    await screen.findByDisplayValue(fullLink("TIGERS"));

    fireEvent.click(screen.getByRole("button", { name: "Create Short Links" }));

    await waitFor(() => expect(screen.getByText(/Could not create short links: Service down/)).toBeInTheDocument());
    expect(screen.getByDisplayValue(fullLink("LIONS"))).toBeInTheDocument();
  });
});
