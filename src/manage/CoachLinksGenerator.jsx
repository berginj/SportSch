import { useEffect, useState, useCallback } from "react";
import { useLeagueApi } from "../lib/useLeagueApi";
import Toast from "../components/Toast";

const SHORTEN_BATCH_SIZE = 500;

/**
 * Coach Onboarding Links Generator
 *
 * Generates personalized onboarding links for all teams in the league.
 * Commissioners can:
 * - View all team onboarding links
 * - Copy individual links
 * - Export all links as CSV for email campaigns
 * - Filter by division or onboarding status
 */
export default function CoachLinksGenerator({ leagueId }) {
  const apiFetch = useLeagueApi(leagueId);
  const [teams, setTeams] = useState([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [toast, setToast] = useState(null);
  const [divisionFilter, setDivisionFilter] = useState("");
  const [statusFilter, setStatusFilter] = useState("");
  const [shortLinks, setShortLinks] = useState({});
  const [shortening, setShortening] = useState(false);
  const [shortenNotice, setShortenNotice] = useState(null);

  const loadTeams = useCallback(async () => {
    if (!leagueId) return;

    setLoading(true);
    setError("");

    try {
      const data = await apiFetch("/api/teams");
      setTeams(Array.isArray(data) ? data : []);
    } catch (err) {
      setError(err.message || "Failed to load teams");
    } finally {
      setLoading(false);
    }
  }, [apiFetch, leagueId]);

  useEffect(() => {
    loadTeams();
  }, [loadTeams]);

  function generateLink(team) {
    const baseUrl = typeof window !== "undefined" ? window.location.origin : "";
    return `${baseUrl}/?leagueId=${encodeURIComponent(leagueId)}&teamId=${encodeURIComponent(team.teamId)}#coach-setup`;
  }

  // Bitly short link when one was created, otherwise the canonical full link.
  function shareLink(team) {
    const link = generateLink(team);
    return shortLinks[link] || link;
  }

  async function createShortLinks() {
    const urls = [...new Set(getFilteredTeams().map(generateLink))];
    if (urls.length === 0) return;

    setShortening(true);
    setShortenNotice(null);
    try {
      const next = {};
      let configured = true;
      let failed = 0;
      for (let i = 0; i < urls.length; i += SHORTEN_BATCH_SIZE) {
        const res = await apiFetch("/api/share-links/shorten", {
          method: "POST",
          body: JSON.stringify({ urls: urls.slice(i, i + SHORTEN_BATCH_SIZE) }),
        });
        if (res?.configured === false) configured = false;
        for (const item of Array.isArray(res?.items) ? res.items : []) {
          if (item?.shortened && item.shortUrl) next[item.url] = item.shortUrl;
          else failed += 1;
        }
      }
      setShortLinks((prev) => ({ ...prev, ...next }));

      if (!configured) {
        setShortenNotice({
          tone: "warning",
          message: "Bitly short links are not configured for this deployment (BITLY_ACCESS_TOKEN). Full links are shown instead.",
        });
      } else if (failed > 0) {
        setShortenNotice({
          tone: "warning",
          message: `${failed} of ${urls.length} links could not be shortened by Bitly. Full links are used for those teams; try again later.`,
        });
      } else {
        setToast({ tone: "success", message: `Created ${urls.length} Bitly short links` });
      }
    } catch (err) {
      setShortenNotice({
        tone: "error",
        message: `Could not create short links: ${err?.message || "request failed"}. Full links are shown instead.`,
      });
    } finally {
      setShortening(false);
    }
  }

  function copyLink(team) {
    const link = shareLink(team);
    navigator.clipboard
      .writeText(link)
      .then(() => {
        setToast({ tone: "success", message: `Link copied for ${team.name || team.teamId}` });
      })
      .catch(() => {
        setToast({ tone: "error", message: "Failed to copy link" });
      });
  }

  function copyAllLinks() {
    const filtered = getFilteredTeams();
    const links = filtered
      .map((team) => {
        const email = team.primaryContact?.email || "";
        return `${team.name || team.teamId},${team.division},${email},${shareLink(team)},${generateLink(team)}`;
      })
      .join("\n");

    const csv = `Team Name,Division,Coach Email,Onboarding Link,Full Link\n${links}`;

    navigator.clipboard
      .writeText(csv)
      .then(() => {
        setToast({ tone: "success", message: `Copied ${filtered.length} links as CSV` });
      })
      .catch(() => {
        setToast({ tone: "error", message: "Failed to copy links" });
      });
  }

  function downloadCSV() {
    const filtered = getFilteredTeams();
    const rows = filtered.map((team) => {
      const name = (team.name || team.teamId).replace(/"/g, '""');
      const email = (team.primaryContact?.email || "").replace(/"/g, '""');
      return `"${name}","${team.division}","${email}","${shareLink(team)}","${generateLink(team)}"`;
    });

    const csv = `Team Name,Division,Coach Email,Onboarding Link,Full Link\n${rows.join("\n")}`;
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8;" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.setAttribute("download", `coach-onboarding-links-${new Date().toISOString().split("T")[0]}.csv`);
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    URL.revokeObjectURL(url);

    setToast({ tone: "success", message: `Downloaded ${filtered.length} links as CSV` });
  }

  function getFilteredTeams() {
    return teams.filter((team) => {
      if (divisionFilter && team.division !== divisionFilter) return false;
      if (statusFilter === "complete" && !team.onboardingComplete) return false;
      if (statusFilter === "incomplete" && team.onboardingComplete) return false;
      return true;
    });
  }

  const divisions = [...new Set(teams.map((t) => t.division))].sort();
  const filteredTeams = getFilteredTeams();
  const completeCount = teams.filter((t) => t.onboardingComplete).length;
  const incompleteCount = teams.length - completeCount;

  if (loading && teams.length === 0) {
    return (
      <div className="card">
        <h3>Coach Onboarding Links</h3>
        <p className="muted">Loading teams...</p>
      </div>
    );
  }

  return (
    <div className="card coachLinks">
      <div className="mb-4">
        <h3 className="text-xl font-bold mb-2">Coach Onboarding Links</h3>
        <p className="text-sm muted">
          Generate and share personalized onboarding links with your coaches. Each link takes coaches to a custom setup page for their team.
        </p>
      </div>

      {error && <div className="callout callout--error mb-4">{error}</div>}

      <div className="grid grid-cols-1 sm:grid-cols-3 gap-4 mb-6">
        <div className="coachLinks__stat coachLinks__stat--info">
          <div className="text-2xl font-bold coachLinks__statValue">{teams.length}</div>
          <div className="text-sm coachLinks__statLabel">Total Teams</div>
        </div>
        <div className="coachLinks__stat coachLinks__stat--ok">
          <div className="text-2xl font-bold coachLinks__statValue">{completeCount}</div>
          <div className="text-sm coachLinks__statLabel">Onboarding Complete</div>
        </div>
        <div className="coachLinks__stat coachLinks__stat--warn">
          <div className="text-2xl font-bold coachLinks__statValue">{incompleteCount}</div>
          <div className="text-sm coachLinks__statLabel">Pending Setup</div>
        </div>
      </div>

      <div className="coachLinks__toolbar flex flex-col sm:flex-row sm:flex-wrap items-start sm:items-center gap-4 mb-6 pb-4">
        <div className="flex flex-col sm:flex-row items-start sm:items-center gap-2 w-full sm:w-auto">
          <label className="text-sm font-medium whitespace-nowrap">Division:</label>
          <select
            value={divisionFilter}
            onChange={(e) => setDivisionFilter(e.target.value)}
            className="text-sm w-full sm:w-auto"
          >
            <option value="">All Divisions</option>
            {divisions.map((div) => (
              <option key={div} value={div}>
                {div}
              </option>
            ))}
          </select>
        </div>

        <div className="flex flex-col sm:flex-row items-start sm:items-center gap-2 w-full sm:w-auto">
          <label className="text-sm font-medium whitespace-nowrap">Status:</label>
          <select
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value)}
            className="text-sm w-full sm:w-auto"
          >
            <option value="">All Teams</option>
            <option value="incomplete">Incomplete</option>
            <option value="complete">Complete</option>
          </select>
        </div>

        <div className="flex flex-col sm:flex-row gap-2 w-full sm:w-auto sm:ml-auto">
          <button
            className="btn btn--sm"
            onClick={createShortLinks}
            disabled={filteredTeams.length === 0 || shortening}
            title="Create Bitly short links for the teams shown"
          >
            {shortening ? "Creating Short Links..." : "Create Short Links"}
          </button>
          <button className="btn btn--sm" onClick={copyAllLinks} disabled={filteredTeams.length === 0}>
            Copy All as CSV
          </button>
          <button className="btn btn--sm btn--primary" onClick={downloadCSV} disabled={filteredTeams.length === 0}>
            Download CSV
          </button>
        </div>
      </div>

      {shortenNotice ? (
        <div className={`callout callout--${shortenNotice.tone} mb-4`} role="status">
          {shortenNotice.message}
        </div>
      ) : null}

      {filteredTeams.length === 0 ? (
        <div className="text-center py-8 muted">No teams match the current filters</div>
      ) : (
        <div className="space-y-3">
          {filteredTeams.map((team) => {
            const link = shareLink(team);
            const hasContact = team.primaryContact?.email;

            return (
              <div key={`${team.division}-${team.teamId}`} className="coachLinks__teamCard p-4 rounded-lg">
                <div className="flex items-start justify-between gap-4">
                  <div className="flex-1 min-w-0">
                    <div className="flex items-center gap-3 mb-2">
                      <span className="font-bold text-lg">{team.name || team.teamId}</span>
                      <span className="badge badge--sm">{team.division}</span>
                      {team.onboardingComplete && <span className="statusBadge status-confirmed">Complete</span>}
                    </div>

                    {hasContact ? (
                      <div className="text-sm muted mb-2">
                        <div className="font-semibold">{team.primaryContact.name}</div>
                        <div>{team.primaryContact.email}</div>
                        {team.primaryContact.phone && <div>{team.primaryContact.phone}</div>}
                      </div>
                    ) : (
                      <div className="text-sm muted italic mb-2">No contact information</div>
                    )}

                    <div className="flex flex-col sm:flex-row items-stretch sm:items-center gap-2 mt-3">
                      <input
                        type="text"
                        value={link}
                        readOnly
                        className="coachLinks__linkInput flex-1 min-w-0 text-xs sm:text-sm font-mono rounded px-2 py-1.5"
                        onClick={(e) => e.target.select()}
                      />
                      <button
                        className="btn btn--sm flex-shrink-0"
                        onClick={() => copyLink(team)}
                        title="Copy link to clipboard"
                      >
                        Copy
                      </button>
                    </div>

                    {team.assistantCoaches && team.assistantCoaches.length > 0 ? (
                      <div className="mt-3 text-xs muted">
                        <span className="font-semibold">Assistant Coaches:</span>
                        {team.assistantCoaches.map((coach, idx) => (
                          <span key={idx} className="ml-2">
                            {coach.name || coach.email}
                            {idx < team.assistantCoaches.length - 1 ? "," : ""}
                          </span>
                        ))}
                      </div>
                    ) : null}
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      )}

      <div className="mt-6 p-4 callout callout--info">
        <div className="font-semibold mb-2">How to Send Links to Coaches</div>
        <ol className="text-sm space-y-1 list-decimal list-inside">
          <li>Download the CSV file using the button above</li>
          <li>Open the CSV in Excel or Google Sheets</li>
          <li>Use mail merge to send personalized emails with each coach&apos;s unique link</li>
          <li>Or manually copy individual links and send via email/text</li>
        </ol>
        <div className="mt-3 text-xs">
          <strong>Tip:</strong> Include the onboarding link in your welcome email along with league information and important dates.
        </div>
      </div>

      {toast ? <Toast tone={toast.tone} message={toast.message} onClose={() => setToast(null)} /> : null}
    </div>
  );
}
