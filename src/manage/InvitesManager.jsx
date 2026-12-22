import { useEffect, useMemo, useState } from "react";
import { useLeagueApi } from "../lib/useLeagueApi";
import { LEAGUE_HEADER_NAME, ROLE } from "../lib/constants";
import { PromptDialog } from "../components/Dialogs";
import { usePromptDialog } from "../lib/useDialogs";
import Toast from "../components/Toast";

function getAppInviteUrl(acceptUrl) {
  if (!acceptUrl || typeof window === "undefined") return acceptUrl || "";
  const url = new URL(acceptUrl, window.location.origin);
  return `${window.location.origin}${url.pathname}${url.search}${url.hash}`;
}

function normalizeRole(role) {
  return (role || "").trim();
}

export default function InvitesManager({ leagueId, me }) {
  const apiFetch = useLeagueApi(leagueId);
  const memberships = useMemo(
    () => (Array.isArray(me?.memberships) ? me.memberships : []),
    [me]
  );
  const isGlobalAdmin = !!me?.isGlobalAdmin;

  const role = useMemo(() => {
    const inLeague = memberships.filter((m) => (m?.leagueId || "").trim() === (leagueId || "").trim());
    const roles = inLeague.map((m) => normalizeRole(m?.role));
    if (roles.includes(ROLE.LEAGUE_ADMIN)) return ROLE.LEAGUE_ADMIN;
    if (roles.includes(ROLE.COACH)) return ROLE.COACH;
    return roles.includes(ROLE.VIEWER) ? ROLE.VIEWER : "";
  }, [memberships, leagueId]);

  const canInvite = isGlobalAdmin || role === ROLE.LEAGUE_ADMIN;

  const [inviteEmail, setInviteEmail] = useState("");
  const [inviteRole, setInviteRole] = useState(ROLE.COACH);
  const [teamDivision, setTeamDivision] = useState("");
  const [teamId, setTeamId] = useState("");
  const [divisions, setDivisions] = useState([]);
  const [teams, setTeams] = useState([]);
  const [loading, setLoading] = useState(false);
  const [expiresHours, setExpiresHours] = useState("168");
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState("");
  const [ok, setOk] = useState("");
  const [inviteUrl, setInviteUrl] = useState("");
  const [toast, setToast] = useState(null);
  const { promptState, promptValue, setPromptValue, requestPrompt, handleConfirm, handleCancel } = usePromptDialog();

  useEffect(() => {
    if (!leagueId) return;
    (async () => {
      setLoading(true);
      try {
        const [divs, tms] = await Promise.all([apiFetch("/api/divisions"), apiFetch("/api/teams")]);
        setDivisions(Array.isArray(divs) ? divs : []);
        setTeams(Array.isArray(tms) ? tms : []);
      } catch {
        setDivisions([]);
        setTeams([]);
      } finally {
        setLoading(false);
      }
    })();
  }, [apiFetch, leagueId]);

  const divisionOptions = useMemo(() => {
    return (divisions || [])
      .filter((d) => d && d.isActive !== false)
      .map((d) => (typeof d === "string" ? d : d.code || ""))
      .filter(Boolean)
      .sort((a, b) => a.localeCompare(b));
  }, [divisions]);

  const teamsByDivision = useMemo(() => {
    const map = new Map();
    for (const t of teams || []) {
      const div = (t.division || "").trim();
      if (!div) continue;
      if (!map.has(div)) map.set(div, []);
      map.get(div).push(t);
    }
    for (const [k, v] of map.entries()) {
      v.sort((a, b) => (a.name || a.teamId || "").localeCompare(b.name || b.teamId || ""));
      map.set(k, v);
    }
    return map;
  }, [teams]);

  useEffect(() => {
    if (!teamDivision) setTeamId("");
    if (teamDivision && teamId) {
      const teamsForDivision = teamsByDivision.get(teamDivision) || [];
      if (!teamsForDivision.some((t) => t.teamId === teamId)) {
        setTeamId("");
      }
    }
  }, [teamDivision, teamId, teamsByDivision]);

  async function createInvite() {
    setErr("");
    setOk("");
    setInviteUrl("");

    if (!leagueId) return setErr("Select a league first.");
    if (!inviteEmail.trim()) return setErr("Email is required.");

    const isCoach = inviteRole === ROLE.COACH;
    if (isCoach && !teamDivision && teamId)
      return setErr("Select a division when assigning a team.");

    const payload = {
      inviteEmail: inviteEmail.trim(),
      role: inviteRole,
      expiresHours: expiresHours ? Number(expiresHours) : undefined,
      team: isCoach && teamDivision ? { division: teamDivision.trim(), ...(teamId ? { teamId: teamId.trim() } : {}) } : null,
    };

    setBusy(true);
    try {
      const res = await apiFetch("/api/admin/invites", {
        method: "POST",
        headers: { [LEAGUE_HEADER_NAME]: leagueId },
        body: JSON.stringify(payload),
      });
      setOk(`Invite created for ${res?.inviteEmail || inviteEmail.trim()}.`);
      if (res?.acceptUrl) setInviteUrl(getAppInviteUrl(res.acceptUrl));
    } catch (e) {
      setErr(e?.message || "Invite failed.");
    } finally {
      setBusy(false);
    }
  }

  async function copyInviteUrl() {
    if (!inviteUrl) return;
    try {
      await navigator.clipboard.writeText(inviteUrl);
      setOk("Invite link copied.");
      setToast({ tone: "success", message: "Invite link copied." });
    } catch {
      await requestPrompt({
        title: "Copy invite link",
        message: "Copy the link below.",
        defaultValue: inviteUrl,
        readOnly: true,
        confirmLabel: "Close",
        cancelLabel: "Close",
      });
    }
  }

  return (
    <div className="stack">
      {err ? <div className="callout callout--error">{err}</div> : null}
      {ok ? <div className="callout callout--ok">{ok}</div> : null}
      <Toast
        open={!!toast}
        tone={toast?.tone}
        message={toast?.message}
        onClose={() => setToast(null)}
      />
      <PromptDialog
        open={!!promptState}
        title={promptState?.title}
        message={promptState?.message}
        confirmLabel={promptState?.confirmLabel}
        cancelLabel={promptState?.cancelLabel}
        readOnly={!!promptState?.readOnly}
        value={promptValue}
        onChange={setPromptValue}
        onConfirm={handleConfirm}
        onCancel={handleCancel}
      />

      {!canInvite ? (
        <div className="callout callout--error">Only League Admins can send invites.</div>
      ) : (
        <div className="stack">
          <div className="grid2">
            <label title="Email of the person you are inviting.">
              Email
              <input value={inviteEmail} onChange={(e) => setInviteEmail(e.target.value)} placeholder="coach@example.com" />
            </label>
            <label title="Role granted by this invite.">
              Role
              <select value={inviteRole} onChange={(e) => setInviteRole(e.target.value)}>
                <option value={ROLE.COACH}>Coach</option>
                <option value={ROLE.LEAGUE_ADMIN}>LeagueAdmin</option>
                <option value={ROLE.VIEWER}>Viewer</option>
              </select>
            </label>
            <label title="How long the invite link remains valid.">
              Expires (hours)
              <input
                value={expiresHours}
                onChange={(e) => setExpiresHours(e.target.value)}
                placeholder="168"
              />
            </label>
            <label title="League that will be granted.">
              League
              <input value={leagueId || ""} disabled />
            </label>
            {inviteRole === ROLE.COACH ? (
              <>
                <label title="Select a division to let a coach submit preferences before team assignment.">
                  Division (optional; needed for practice preferences)
                  <select
                    value={teamDivision}
                    onChange={(e) => setTeamDivision(e.target.value)}
                    disabled={loading || !divisionOptions.length}
                  >
                    <option value="">Select division</option>
                    {divisionOptions.map((code) => (
                      <option key={code} value={code}>{code}</option>
                    ))}
                  </select>
                </label>
                <label title="Leave blank to invite a coach before the draft.">
                  Team ID (optional; leave blank before draft)
                  <select
                    value={teamId}
                    onChange={(e) => setTeamId(e.target.value)}
                    disabled={!teamDivision}
                  >
                    <option value="">Select team</option>
                    {(teamsByDivision.get(teamDivision) || []).map((t) => (
                      <option key={t.teamId} value={t.teamId}>
                        {t.name || t.teamId}
                      </option>
                    ))}
                  </select>
                </label>
              </>
            ) : null}
          </div>
          <div className="row mt-3">
            <button className="btn btn--primary" onClick={createInvite} disabled={busy} title="Create a magic link for this invite.">
              {busy ? "Sending..." : "Create invite"}
            </button>
          </div>

          {inviteUrl ? (
            <div className="card mt-3">
              <div className="font-bold mb-2">Magic link</div>
              <div className="subtle mb-2">
                Send this link to the recipient. Coaches land on predicted practice preferences after sign-in; they can submit before a team is assigned.
              </div>
              <div className="row">
                <input value={inviteUrl} readOnly />
                <button className="btn btn--ghost" onClick={copyInviteUrl} title="Copy the invite URL.">
                  Copy
                </button>
              </div>
            </div>
          ) : null}
        </div>
      )}
    </div>
  );
}
