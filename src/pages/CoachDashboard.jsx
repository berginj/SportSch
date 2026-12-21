import { useEffect, useState, useCallback } from 'react';
import { useLeagueApi } from '../lib/useLeagueApi';
import StatusCard from '../components/StatusCard';
import { SLOT_STATUS } from "../lib/constants";
import { navigateToCalendarTab, navigateToOffersTab } from "../lib/navigation";
import { getSlotPerspective } from "../lib/slotTeams";

/**
 * Coach Dashboard - Personalized home page for coaches
 * Shows:
 * - Team summary
 * - Upcoming games
 * - Action items (new open offers, upcoming games)
 * - Quick actions
 */
export default function CoachDashboard({ leagueId, setTab }) {
  const apiFetch = useLeagueApi(leagueId);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [dashboard, setDashboard] = useState(null);

  const loadDashboard = useCallback(async () => {
    if (!leagueId) {
      setError('No league selected');
      setLoading(false);
      return;
    }

    setLoading(true);
    setError('');

    try {
      const data = await apiFetch('/api/coach/dashboard');
      setDashboard({
        team: data?.team || null,
        upcomingGames: Array.isArray(data?.upcomingGames) ? data.upcomingGames : [],
        openOffersInDivision: Number(data?.openOffersInDivision || 0),
        myOpenOffers: Number(data?.myOpenOffers || 0),
      });
    } catch (err) {
      setError(err.message || 'Failed to load dashboard');
    } finally {
      setLoading(false);
    }
  }, [apiFetch, leagueId]);

  useEffect(() => {
    loadDashboard();
  }, [loadDashboard]);

  const openUnassignedOpenGames = () =>
    navigateToCalendarTab(setTab, {
      showSlots: true,
      showEvents: false,
      slotType: "offer",
      statuses: [SLOT_STATUS.OPEN],
    });

  const openUnassignedSchedule = () =>
    navigateToCalendarTab(setTab, {
      showSlots: true,
      showEvents: true,
      statuses: [SLOT_STATUS.CONFIRMED],
    });

  if (loading) {
    return (
      <div className="page">
        <StatusCard title="Loading Dashboard" message="Loading your coach dashboard..." />
      </div>
    );
  }

  if (error) {
    return (
      <div className="page">
        <StatusCard title="Error" message={error} tone="error" />
        <button className="btn mt-3" onClick={loadDashboard}>
          Retry
        </button>
      </div>
    );
  }

  // No team assigned yet
  if (!dashboard?.team) {
    return (
      <div className="page">
        <div className="card">
          <div className="card__header">
            <h1 className="h1">Welcome, Coach</h1>
            <div className="subtle">Your coach account is active and waiting on team assignment.</div>
          </div>
          <div className="callout callout--info mb-4">
            <div className="font-semibold">Team assignment needed</div>
            <div className="mt-2">
              You're registered as a coach, but you haven't been assigned to a team yet.
              Contact your league administrator to get assigned to your team.
            </div>
          </div>
          <QuickActionsPanel
            hasTeam={false}
            onBrowseAvailableSlots={openUnassignedOpenGames}
            onViewTeamSchedule={openUnassignedSchedule}
            onPractice={() => setTab("practice")}
            onDraft={() => setTab("draft")}
          />
        </div>
      </div>
    );
  }

  const openOffersBoard = () =>
    navigateToOffersTab(setTab, {
      division: dashboard.team?.division || "",
      slotType: "offer",
    });

  const openOpenGames = () =>
    navigateToCalendarTab(setTab, {
      division: dashboard.team?.division || "",
      showSlots: true,
      showEvents: false,
      slotType: "offer",
      statuses: [SLOT_STATUS.OPEN],
    });

  const openMyOpenOffers = () =>
    navigateToCalendarTab(setTab, {
      division: dashboard.team?.division || "",
      showSlots: true,
      showEvents: false,
      slotType: "offer",
      statuses: [SLOT_STATUS.OPEN],
      teamId: dashboard.team?.teamId || "",
    });

  const openTeamSchedule = () =>
    navigateToCalendarTab(setTab, {
      division: dashboard.team?.division || "",
      showSlots: true,
      showEvents: true,
      slotType: "all",
      statuses: [SLOT_STATUS.CONFIRMED],
      teamId: dashboard.team?.teamId || "",
    });

  return (
    <div className="page">
      <div className="card">
        <div className="card__header">
          <h1 className="h1">Coach Dashboard</h1>
          <div className="subtle">Welcome back. Here is what is happening with your team.</div>
        </div>
        <div className="layoutStatRow">
          <div className="layoutStat">
            <div className="layoutStat__value">{dashboard.upcomingGames.length}</div>
            <div className="layoutStat__label">Upcoming games</div>
          </div>
          <div className="layoutStat">
            <div className="layoutStat__value">{dashboard.openOffersInDivision}</div>
            <div className="layoutStat__label">Open offers in division</div>
          </div>
          <div className="layoutStat">
            <div className="layoutStat__value">{dashboard.myOpenOffers}</div>
            <div className="layoutStat__label">Your open offers</div>
          </div>
          <div className="layoutStat">
            <div className="layoutStat__value">{dashboard.team?.division || '-'}</div>
            <div className="layoutStat__label">Division</div>
          </div>
        </div>
      </div>

      <div className="grid gap-4 md:grid-cols-2 lg:grid-cols-3">
        <TeamSummaryCard team={dashboard.team} />

        <ActionItemsCard
          openOffersInDivision={dashboard.openOffersInDivision}
          myOpenOffers={dashboard.myOpenOffers}
          upcomingGames={dashboard.upcomingGames}
          onReviewOpenGames={openOpenGames}
          onReviewMyOffers={openMyOpenOffers}
          onReviewSchedule={openTeamSchedule}
        />

        <QuickActionsPanel
          hasTeam={true}
          onOfferGameSlot={openOffersBoard}
          onBrowseAvailableSlots={openOpenGames}
          onViewTeamSchedule={openTeamSchedule}
          onPractice={() => setTab("practice")}
          onDraft={() => setTab("draft")}
        />
      </div>

      {dashboard.upcomingGames.length > 0 && (
        <div className="card">
          <div className="card__header">
            <h2 className="h2">Upcoming Games</h2>
          </div>
          <div className="grid gap-3">
            {dashboard.upcomingGames.map((game, idx) => (
              <GameCard key={game.slotId || idx} game={game} teamId={dashboard.team?.teamId} />
            ))}
          </div>
          <button className="btn btn--ghost" onClick={openTeamSchedule}>
            View Full Schedule
          </button>
        </div>
      )}

      {dashboard.upcomingGames.length === 0 && (
        <div className="card">
          <div className="card__header">
            <h2 className="h2">Upcoming Games</h2>
          </div>
          <div className="callout callout--info">
            <div>No upcoming games scheduled in the next 30 days.</div>
            <div className="mt-2">
              Check the <button className="link" onClick={openOpenGames}>Calendar</button> for available game slots.
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

function TeamSummaryCard({ team }) {
  return (
    <div className="card">
      <div className="card__header">
        <h2 className="h2">My Team</h2>
        <span className="statusBadge">{team.division}</span>
      </div>
      <div className="h1 mb-1">
        {team.name || team.teamId}
      </div>
      {team.name && team.name !== team.teamId && (
        <div className="subtle">Team ID: {team.teamId}</div>
      )}
      {team.primaryContact && (
        <div className="callout mt-3">
          <div className="font-semibold">Primary Contact</div>
          {team.primaryContact.name && <div>{team.primaryContact.name}</div>}
          {team.primaryContact.email && (
            <a href={`mailto:${team.primaryContact.email}`} className="link">
              {team.primaryContact.email}
            </a>
          )}
          {team.primaryContact.phone && <div>{team.primaryContact.phone}</div>}
        </div>
      )}
    </div>
  );
}

function ActionItemsCard({
  openOffersInDivision,
  myOpenOffers,
  upcomingGames,
  onReviewOpenGames,
  onReviewMyOffers,
  onReviewSchedule,
}) {
  const hasActions = openOffersInDivision > 0 || myOpenOffers > 0 || upcomingGames.length > 0;

  return (
    <div className="card">
      <div className="card__header">
        <h2 className="h2">Action Items</h2>
      </div>
      {!hasActions && (
        <div className="muted">No action items at this time.</div>
      )}
      {hasActions && (
        <div className="grid gap-3">
          {openOffersInDivision > 0 && (
            <div className="callout callout--ok row row--between row--wrap">
              <div>
                <div className="font-semibold">
                  {openOffersInDivision} New {openOffersInDivision === 1 ? 'Offer' : 'Offers'}
                </div>
                <div className="subtle">Available in your division</div>
              </div>
              <button
                className="btn btn--sm btn--primary"
                onClick={onReviewOpenGames}
              >
                Review
              </button>
            </div>
          )}

          {myOpenOffers > 0 && (
            <div className="callout callout--info row row--between row--wrap">
              <div>
                <div className="font-semibold">
                  {myOpenOffers} Open {myOpenOffers === 1 ? 'Offer' : 'Offers'}
                </div>
                <div className="subtle">Your slots still available</div>
              </div>
              <button
                className="btn btn--sm btn--ghost"
                onClick={onReviewMyOffers}
              >
                View
              </button>
            </div>
          )}

          {upcomingGames.length > 0 && upcomingGames[0] && isWithinDays(upcomingGames[0].gameDate, 1) && (
            <div className="callout callout--warning row row--between row--wrap">
              <div>
                <div className="font-semibold">Game Tomorrow</div>
                <div className="subtle">
                  {upcomingGames[0].startTime} at {upcomingGames[0].displayName || upcomingGames[0].fieldKey}
                </div>
              </div>
              <button
                className="btn btn--sm btn--ghost"
                onClick={onReviewSchedule}
              >
                Details
              </button>
            </div>
          )}
        </div>
      )}
    </div>
  );
}

function QuickActionsPanel({ hasTeam, onOfferGameSlot, onBrowseAvailableSlots, onViewTeamSchedule, onPractice, onDraft }) {
  return (
    <div className="card">
      <div className="card__header">
        <h2 className="h2">Quick Actions</h2>
      </div>
      <div className="grid gap-2">
        {hasTeam && (
          <button
            className="btn btn--primary w-full justify-center"
            onClick={onOfferGameSlot}
            title="Offer a game slot to other teams"
          >
            Offer a Game Slot
          </button>
        )}
        <button
          className="btn w-full justify-center"
          onClick={onBrowseAvailableSlots}
          title="Browse available game slots"
        >
          Browse Available Slots
        </button>
        <button
          className="btn w-full justify-center"
          onClick={onViewTeamSchedule}
          title="View your team's schedule"
        >
          View Team Schedule
        </button>
        <button className="btn w-full justify-center" onClick={onPractice}>Practice</button>
        <button className="btn w-full justify-center" onClick={onDraft}>Player draft</button>
      </div>
    </div>
  );
}

function GameCard({ game, teamId }) {
  const { isHome, isAway, opponentTeamId } = getSlotPerspective(game, teamId);
  const vsText = opponentTeamId ? (isHome ? `vs ${opponentTeamId}` : `@ ${opponentTeamId}`) : 'TBD';

  return (
    <div className="layoutPanel row row--between row--wrap">
      <div className="min-w-0">
        <div className="font-semibold">
          {formatGameDate(game.gameDate)} at {formatTime(game.startTime)}
        </div>
        <div className="subtle">
          {vsText} - {game.displayName || game.fieldKey}
        </div>
      </div>
      {isHome ? <span className="statusBadge status-confirmed">Home</span> : null}
      {isAway ? <span className="statusBadge">Away</span> : null}
    </div>
  );
}

// Helper functions
function isWithinDays(dateStr, days) {
  const gameDate = new Date(dateStr);
  const today = new Date();
  today.setHours(0, 0, 0, 0);
  const diffTime = gameDate - today;
  const diffDays = Math.ceil(diffTime / (1000 * 60 * 60 * 24));
  return diffDays <= days && diffDays >= 0;
}

function formatGameDate(dateStr) {
  const date = new Date(dateStr + 'T00:00:00');
  return date.toLocaleDateString('en-US', {
    weekday: 'short',
    month: 'short',
    day: 'numeric'
  });
}

function formatTime(timeStr) {
  const [hours, minutes] = timeStr.split(':');
  const hour = parseInt(hours, 10);
  const ampm = hour >= 12 ? 'PM' : 'AM';
  const displayHour = hour === 0 ? 12 : hour > 12 ? hour - 12 : hour;
  return `${displayHour}:${minutes} ${ampm}`;
}
