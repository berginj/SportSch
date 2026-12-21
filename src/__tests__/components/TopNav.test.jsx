import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import TopNav from "../../components/TopNav";

vi.mock("../../components/NotificationBell", () => ({ default: () => null }));

function renderNav(role, tab = "home") {
  const setTab = vi.fn();
  render(<TopNav tab={tab} setTab={setTab} leagueId="league-1" me={{ memberships: [{ leagueId: "league-1", role }] }} />);
  return setTab;
}

describe("TopNav coach workflows", () => {
  it("makes practice and team setup discoverable for coaches", () => {
    const setTab = renderNav("Coach");
    fireEvent.click(screen.getByRole("button", { name: "Practice" }));
    expect(setTab).toHaveBeenLastCalledWith("practice");
    fireEvent.click(screen.getByRole("button", { name: "Team setup" }));
    expect(setTab).toHaveBeenLastCalledWith("coach-setup");
  });

  it("marks the current coach workflow and hides it for other roles", () => {
    const { unmount } = render(<TopNav tab="practice" setTab={vi.fn()} leagueId="league-1" me={{ memberships: [{ leagueId: "league-1", role: "Coach" }] }} />);
    expect(screen.getByRole("button", { name: "Practice" })).toHaveAttribute("aria-current", "page");
    unmount();
    renderNav("Viewer");
    expect(screen.queryByRole("button", { name: "Practice" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Team setup" })).not.toBeInTheDocument();
  });
});
