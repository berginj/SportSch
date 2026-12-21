import { Suspense, lazy, useEffect, useMemo, useState } from "react";
import { apiFetch } from "../lib/api";
import { THEME_MODE } from "../lib/constants";
import { replaceLocation } from "../lib/locationState";

const NotificationBell = lazy(() => import("./NotificationBell"));

export default function TopNav({ tab, setTab, me, leagueId, setLeagueId, theme = "light", themeMode = THEME_MODE.SYSTEM, onToggleTheme }) {
  const memberships = useMemo(
    () => (Array.isArray(me?.memberships) ? me.memberships : []),
    [me]
  );
  const email = me?.email || "";
  const isGlobalAdmin = !!me?.isGlobalAdmin;
  const [globalLeagues, setGlobalLeagues] = useState([]);
  const [globalErr, setGlobalErr] = useState("");
  const activeMembership = useMemo(() => {
    if (!leagueId) return null;
    return memberships.find((m) => (m?.leagueId || "").trim() === leagueId) || null;
  }, [memberships, leagueId]);
  const activeRole = (activeMembership?.role || "").trim();
  const canManage = isGlobalAdmin || activeRole === "LeagueAdmin";
  const isUmpire = activeRole === "Umpire";
  const isCoach = activeRole === "Coach";

  function pickLeague(id) {
    if (id !== leagueId) replaceLocation({ clearParams: ["draftSeason", "draftDivision"] });
    setLeagueId(id);
  }

  useEffect(() => {
    if (!isGlobalAdmin) return;
    let cancelled = false;
    (async () => {
      setGlobalErr("");
      try {
        const list = await apiFetch("/api/global/leagues");
        if (!cancelled) setGlobalLeagues(Array.isArray(list) ? list : []);
      } catch (e) {
        if (!cancelled) {
          setGlobalErr(e?.message || "Failed to load leagues.");
          setGlobalLeagues([]);
        }
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [isGlobalAdmin]);

  const roleByLeague = useMemo(() => {
    const map = new Map();
    for (const m of memberships) {
      const id = (m?.leagueId || "").trim();
      const role = (m?.role || "").trim();
      if (id) map.set(id, role);
    }
    return map;
  }, [memberships]);

  const leagueOptions = useMemo(() => {
    if (isGlobalAdmin && globalLeagues.length) {
      return globalLeagues.map((l) => {
        const id = (l?.leagueId || "").trim();
        const name = (l?.name || "").trim();
        const role = roleByLeague.get(id) || "";
        const roleLabel = role ? ` - ${role}` : "";
        const labelText = name ? `${name} (${id})${roleLabel}` : `${id}${roleLabel}`;
        return { id, label: labelText };
      }).filter((x) => x.id);
    }
    return memberships.map((m) => {
      const id = (m?.leagueId || "").trim();
      const role = (m?.role || "").trim();
      return { id, label: role ? `${id} (${role})` : id };
    }).filter((x) => x.id);
  }, [isGlobalAdmin, globalLeagues, memberships, roleByLeague]);

  const hasLeagues = leagueOptions.length > 0;
  const nextThemeMode = themeMode === THEME_MODE.SYSTEM
    ? THEME_MODE.LIGHT
    : themeMode === THEME_MODE.LIGHT
      ? THEME_MODE.DARK
      : THEME_MODE.SYSTEM;
  const themeLabel = themeMode === THEME_MODE.SYSTEM
    ? "Auto"
    : themeMode === THEME_MODE.DARK
      ? "Dark"
      : "Light";
  const nextThemeLabel = nextThemeMode === THEME_MODE.SYSTEM
    ? "Auto"
    : nextThemeMode === THEME_MODE.DARK
      ? "Dark"
      : "Light";

  return (
    <header className="topnav">
      <div className="topnav__inner">
        <div className="topnav__brand" aria-label="SportSch league scheduling">
          <span className="topnav__brand-mark" aria-hidden="true">S</span>
          <div>
            <div className="topnav__brand-name">SportSch</div>
            <div className="topnav__brand-subtitle">League scheduling</div>
          </div>
        </div>

        <div className="topnav__league topnav__league--context">
          <span className="topnav__context-label">Current league</span>
          <select
            className="topnav__league-select"
            value={leagueId || ""}
            onChange={(e) => pickLeague(e.target.value)}
            disabled={!hasLeagues}
            aria-label="Select league"
          >
            {!hasLeagues ? (
              <option value="">No leagues</option>
            ) : (
              leagueOptions.map((opt) => (
                <option key={opt.id} value={opt.id}>
                  {opt.label}
                </option>
              ))
            )}
          </select>
          {globalErr && <div className="topnav__error">{globalErr}</div>}
        </div>

        <nav className="topnav__nav" aria-label="Primary navigation">
          <button
            className={tab === "home" ? "tab tab--active" : "tab"}
            onClick={() => setTab("home")}
            disabled={!hasLeagues}
            title="Home dashboard"
            aria-current={tab === "home" ? "page" : undefined}
          >
            Home
          </button>
          <button
            className={tab === "calendar" ? "tab tab--active" : "tab"}
            onClick={() => setTab("calendar")}
            disabled={!hasLeagues}
            title="Calendar view"
            aria-current={tab === "calendar" ? "page" : undefined}
          >
            Calendar
          </button>
          <button
            className={tab === "offers" ? "tab tab--active" : "tab"}
            onClick={() => setTab("offers")}
            disabled={!hasLeagues}
            title="Create and accept offers or requests"
            aria-current={tab === "offers" ? "page" : undefined}
          >
            Offers
          </button>
          {isCoach && (
            <button
              className={tab === "practice" || tab === "practice-signup" ? "tab tab--active" : "tab"}
              onClick={() => setTab("practice")}
              disabled={!hasLeagues}
              title="Book current practice space or rank historical preferences"
              aria-current={tab === "practice" || tab === "practice-signup" ? "page" : undefined}
            >
              Practice
            </button>
          )}
          {canManage && !isCoach && (
            <button className={tab === "practice-signup" ? "tab tab--active" : "tab"} onClick={() => setTab("practice-signup")} disabled={!hasLeagues} title="Review historical practice preferences" aria-current={tab === "practice-signup" ? "page" : undefined}>Practice signup</button>
          )}
          {(isCoach || canManage) && (
            <button className={tab === "draft" ? "tab tab--active" : "tab"} onClick={() => setTab("draft")} disabled={!hasLeagues} title="Player draft board" aria-current={tab === "draft" ? "page" : undefined}>Draft</button>
          )}
          {isCoach && (
            <button
              className={tab === "coach-setup" ? "tab tab--active tab--secondary" : "tab tab--secondary"}
              onClick={() => setTab("coach-setup")}
              disabled={!hasLeagues}
              title="Set up your team and coach contact information"
              aria-current={tab === "coach-setup" ? "page" : undefined}
            >
              Team setup
            </button>
          )}
          {isUmpire && (
          <button
            className={tab === "umpire" ? "tab tab--active" : "tab"}
            onClick={() => setTab("umpire")}
            disabled={!hasLeagues}
            title="Your umpire assignments"
            aria-current={tab === "umpire" ? "page" : undefined}
          >
            Umpire
          </button>
          )}
          {canManage && (
          <button
            className={tab === "manage" ? "tab tab--active" : "tab"}
            onClick={() => setTab("manage")}
            disabled={!hasLeagues}
            title="League management"
            aria-current={tab === "manage" ? "page" : undefined}
          >
            Manage
          </button>
          )}
          {isGlobalAdmin && (
            <button
              className={tab === "admin" ? "tab tab--active" : "tab"}
              onClick={() => setTab("admin")}
              title="Admin panel"
              aria-current={tab === "admin" ? "page" : undefined}
            >
              Admin
            </button>
          )}
          {isGlobalAdmin && (
            <button
              className={tab === "debug" ? "tab tab--active" : "tab"}
              onClick={() => setTab("debug")}
              title="Debug tools"
              aria-current={tab === "debug" ? "page" : undefined}
            >
              Debug
            </button>
          )}
        </nav>

        <div className="topnav__account">
          <button
            type="button"
            className={`btn btn--sm btn--ghost topnav__theme-toggle ${theme === "dark" ? "is-active" : ""}`}
            onClick={() => onToggleTheme?.()}
            title={`Current theme mode: ${themeLabel}. Switch to ${nextThemeLabel}.`}
            aria-label={`Current theme mode: ${themeLabel}. Switch to ${nextThemeLabel}.`}
          >
            Theme: {themeLabel}
          </button>
          <span className="topnav__user" title={email}>
            {email || "Signed in"}
          </span>
          <Suspense fallback={null}>
            <NotificationBell leagueId={leagueId} />
          </Suspense>
        </div>
      </div>
    </header>
  );
}
