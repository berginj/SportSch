import { useCallback, useEffect, useRef, useState } from "react";
import { useLeagueApi } from "../lib/useLeagueApi";
import { ConfirmDialog } from "../components/Dialogs";
import { useConfirmDialog } from "../lib/useDialogs";
import { readLocationSearchParams, replaceLocation } from "../lib/locationState";

const query = (season, division) => `?season=${encodeURIComponent(season)}&division=${encodeURIComponent(division)}`;
const contextKey = leagueId => `gameswap_draft_context:${leagueId}`;

function readDraftContext(leagueId, division) {
  const params = readLocationSearchParams();
  let remembered = {};
  try {
    const stored = window.localStorage.getItem(contextKey(leagueId));
    if (stored) remembered = JSON.parse(stored) || {};
  } catch {
    // The board still works without browser storage.
  }
  return {
    season: params.get("draftSeason") ?? remembered.season ?? "",
    division: params.get("draftDivision") ?? remembered.division ?? division ?? "",
  };
}

export default function DraftPage({ leagueId, me }) {
  const api = useLeagueApi(leagueId);
  const membership = me?.memberships?.find(m => m.leagueId === leagueId);
  const [season, setSeason] = useState(() => readDraftContext(leagueId, membership?.team?.division).season);
  const [division, setDivision] = useState(() => readDraftContext(leagueId, membership?.team?.division).division);
  const [divisions, setDivisions] = useState([]);
  const [data, setData] = useState(null);
  const [order, setOrder] = useState([]);
  const [rounds, setRounds] = useState(1);
  const [priorities, setPriorities] = useState([]);
  const prioritiesDirty = useRef(false);
  const [connectionError, setConnectionError] = useState("");
  const { confirmState, requestConfirm, handleConfirm, handleCancel } = useConfirmDialog();
  const [file, setFile] = useState(null);
  const [importErrors, setImportErrors] = useState([]);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const [now, setNow] = useState(Date.now());
  const clockOffset = useRef(0);
  const admin = !!me?.isGlobalAdmin || membership?.role === "LeagueAdmin";

  const setBoard = useCallback(next => {
    if (next.serverTime) clockOffset.current = Date.parse(next.serverTime) - Date.now();
    setNow(Date.now());
    setData(next);
  }, []);
  const load = useCallback(async (silent = false) => {
    if (!leagueId || !season || !division) return;
    if (!silent) setError("");
    try {
      const next = await api(`/api/draft${query(season, division)}`);
      setBoard(next);
      setConnectionError("");
      if (!silent) { setOrder(next.teams.map(t => t.teamId)); setRounds(next.rounds); }
      if (!prioritiesDirty.current) setPriorities(next.priorities || []);
    } catch (e) { if (silent) setConnectionError(e.message || "Live updates are unavailable."); else setError(e.message); }
  }, [api, leagueId, season, division, setBoard]);

  useEffect(() => {
    if (!leagueId) return;
    api("/api/divisions").then(result => setDivisions(Array.isArray(result) ? result : [])).catch(e => setError(e.message));
  }, [api, leagueId]);
  useEffect(() => { load(); }, [load]);
  useEffect(() => { prioritiesDirty.current = false; setPriorities([]); }, [leagueId, season, division]);
  useEffect(() => {
    if (!season || !division || data?.status !== "active") return;
    const timer = window.setInterval(() => load(true), 2000);
    const onFocus = () => load(true);
    window.addEventListener("focus", onFocus);
    return () => { window.clearInterval(timer); window.removeEventListener("focus", onFocus); };
  }, [season, division, data?.status, load]);
  useEffect(() => {
    if (data?.status !== "active" || !data.turnDeadline) return;
    const timer = window.setInterval(() => setNow(Date.now()), 250);
    const deadline = window.setTimeout(() => load(true), Math.max(0, Date.parse(data.turnDeadline) - Date.now() - clockOffset.current + 100));
    return () => { window.clearInterval(timer); window.clearTimeout(deadline); };
  }, [data?.status, data?.turnDeadline, load]);

  async function action(suffix, method, body, success) {
    setBusy(true); setError(""); setMessage("");
    try {
      const result = await api(`/api/draft${suffix}${query(season, division)}`, { method, ...(body ? { body: body instanceof FormData ? body : JSON.stringify(body) } : {}) });
      if (suffix === "/roster") {
        setImportErrors(result.errors || []);
        if (result.errors?.length) return;
        setMessage(`${result.imported} players imported.`);
        await load();
      } else {
        setBoard(result); setOrder(result.teams.map(t => t.teamId)); setRounds(result.rounds);
        if (suffix === "/priorities") { prioritiesDirty.current = false; setPriorities(result.priorities || []); }
        else if (!prioritiesDirty.current) setPriorities(result.priorities || []);
        setMessage(success);
      }
    } catch (e) { setError(e.message); } finally { setBusy(false); }
  }

  function move(index, direction) {
    const next = [...order];
    [next[index], next[index + direction]] = [next[index + direction], next[index]];
    setOrder(next);
  }
  function changeContext(seasonValue, divisionValue) {
    setSeason(seasonValue); setDivision(divisionValue); setData(null);
    replaceLocation({ setParams: { draftSeason: seasonValue, draftDivision: divisionValue } });
    try { window.localStorage.setItem(contextKey(leagueId), JSON.stringify({ season: seasonValue, division: divisionValue })); } catch { /* optional browser recall */ }
  }
  function rank(playerId) {
    const next = priorities.includes(playerId) ? priorities.filter(id => id !== playerId) : [...priorities, playerId];
    prioritiesDirty.current = true;
    setPriorities(next);
  }
  function movePriority(index, direction) {
    const next = [...priorities];
    [next[index], next[index + direction]] = [next[index + direction], next[index]];
    prioritiesDirty.current = true;
    setPriorities(next);
  }
  async function pick(player) {
    if (!current || !await requestConfirm({ title: "Confirm player pick", message: `Draft ${player.name} for ${teamName(current.teamId)}? This cannot be undone.`, confirmLabel: "Confirm pick" })) return;
    await action("/picks", "POST", { playerId: player.playerId, expectedPick: current.overall }, "Player selected.");
  }
  const picked = new Set(data?.picks?.filter(p => p.playerId).map(p => p.playerId) || []);
  const players = [...(data?.players || [])].sort((a, b) => {
    const ai = priorities.indexOf(a.playerId), bi = priorities.indexOf(b.playerId);
    return (ai < 0 ? 9999 : ai) - (bi < 0 ? 9999 : bi) || (a.rank || 9999) - (b.rank || 9999) || a.name.localeCompare(b.name);
  });
  const teamName = id => data?.teams?.find(t => t.teamId === id)?.name || id;
  const current = data?.current;
  const ownPicks = data?.picks?.filter(p => !p.skipped && p.teamId === data.coachTeamId) || [];
  const seconds = data?.status === "paused" ? data.remainingSeconds : data?.turnDeadline ? Math.max(0, Math.ceil((Date.parse(data.turnDeadline) - now - clockOffset.current) / 1000)) : null;
  const countdown = seconds == null ? "" : `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`;
  const pickLabel = p => p.skipped ? `Skipped by commissioner (${p.actor || "commissioner"})` : p.source === "timeout" ? `Auto-pick: ${p.reason === "coach-priority" ? "coach priority" : p.reason === "roster-rank" ? "roster rank" : "roster order"} (timer expired)` : "Manual pick";
  const pickAudit = p => p.source === "timeout" && <span className="subtle"> · {p.actor || "auto-draft"}{p.pickedAt && <> · <time dateTime={p.pickedAt}>{new Date(p.pickedAt).toLocaleString()}</time></>}</span>;

  async function exportRoster(teamId) {
    setError("");
    try {
      const result = await api(`/api/draft/export${query(season, division)}&teamId=${encodeURIComponent(teamId)}`);
      const url = URL.createObjectURL(new Blob([result.csv], { type: "text/csv" }));
      const anchor = document.createElement("a");
      anchor.href = url; anchor.download = `draft-${teamId}.csv`; anchor.click(); URL.revokeObjectURL(url);
    } catch (e) { setError(e.message); }
  }
  return <div className="container stack gap-4">
    <ConfirmDialog open={!!confirmState} title={confirmState?.title} message={confirmState?.message} confirmLabel={confirmState?.confirmLabel} cancelLabel={confirmState?.cancelLabel} onConfirm={handleConfirm} onCancel={handleCancel} />
    <div className="card"><div className="card__header"><h1 className="h2">Player draft</h1><p className="subtle">League, season and division scoped. The commissioner sets the starting order; rounds alternate in snake order.</p></div><div className="card__body stack gap-3">
      {error && <div className="callout callout--error" role="alert">{error} {season && division && <button className="btn btn--sm" onClick={() => load()}>Retry</button>}</div>}{message && <div className="callout" role="status">{message}</div>}
      {connectionError && <div className="callout callout--error" role="alert">Live updates unavailable: {connectionError} <button className="btn btn--sm" onClick={() => load(true)}>Retry live updates</button></div>}
      <div className="row gap-3"><label className="flex-1">Season<input className="input" value={season} placeholder="e.g. Spring 2027" onChange={e => changeContext(e.target.value, division)} /></label><label className="flex-1">Division<select className="input" value={division} onChange={e => changeContext(season, e.target.value)}><option value="">Select division</option>{divisions.map(d => <option key={d.code} value={d.code}>{d.name || d.code}</option>)}{division && !divisions.some(d => d.code === division) && <option value={division}>{division}</option>}</select></label></div>
      {!season || !division ? <div className="callout">Select a season and division to open the board. Use the exact season label shared by your commissioner.</div> : !data && !error && <div className="muted">Loading draft...</div>}
    </div></div>
    {data && <><div className="card"><div className="card__header"><h2 className="h3">Draft progress</h2></div><div className="card__body stack gap-2">
      <div className="row gap-2"><span className="pill">{data.status}</span><span>{data.picks.length} / {data.teams.length * data.rounds} picks</span><span>{data.players.length - picked.size} remaining players</span></div>
      {!!data.teams.length && <div className="subtle">Initial order: {data.teams.map(t => t.name).join(" → ")}</div>}
      {current && <div className="callout"><b>On the clock:</b> Round {current.round}, pick {current.overall} — {teamName(current.teamId)}{data.next && <> · <b>Next:</b> {teamName(data.next.teamId)}</>}</div>}
      {["active", "paused"].includes(data.status) && current && <div className={seconds != null && seconds <= 30 && data.status === "active" ? "callout callout--warning" : "callout"} role="status"><b>{data.status === "paused" ? "Clock paused" : "Time remaining"}:</b> {countdown || "2:00"}{data.status === "active" && <span> · Auto-pick uses the coach’s private priorities, then roster rank.</span>}{seconds != null && seconds <= 30 && data.status === "active" && current.teamId === data.coachTeamId && <b> Your turn is ending soon.</b>}</div>}
      {data.status === "completed" && <div className="callout" role="status">Draft completed.</div>}
      {data.status === "paused" && <div className="callout callout--warning" role="status">Draft paused. Picks and the clock are stopped; resume restores the remaining time.</div>}
      {admin && data.status === "active" && <button className="btn" disabled={busy} onClick={() => action("/control", "POST", { action: "pause" }, "Draft paused.")}>Pause draft</button>}
      {admin && data.status === "paused" && <button className="btn" disabled={busy} onClick={() => action("/control", "POST", { action: "resume" }, "Draft resumed.")}>Resume draft</button>}
      {admin && current && ["active", "paused"].includes(data.status) && <button className="btn" disabled={busy} onClick={() => action("/control", "POST", { action: "skip", expectedPick: current.overall }, "Missed turn skipped; no player selected.")}>Skip missed turn</button>}
      {data.status === "setup" && <div className="subtle">{admin ? "Select at least two teams, save their order, import a roster, then start the draft." : "The commissioner has not started this draft. Check back when they publish the board."}</div>}
      {admin && data.status === "setup" && <><h3 className="h3">Commissioner setup</h3><p className="subtle">Select teams, then use Up/Down to edit the explicit initial order. Roster CSV or Excel: playerId,name,rank (optional). No contact or parent information. <a href="/samples/draft-roster.csv" download>Download a sample roster</a>.</p>
        <div className="row gap-2 flex-wrap">{data.availableTeams.map(t => <label key={t.teamId}><input type="checkbox" checked={order.includes(t.teamId)} onChange={e => setOrder(e.target.checked ? [...order, t.teamId] : order.filter(id => id !== t.teamId))} /> {t.name}</label>)}</div>
        {order.map((id, i) => <div key={id} className="row gap-2"><b>{i + 1}. {data.availableTeams.find(t => t.teamId === id)?.name || id}</b><button className="btn btn--sm" disabled={i === 0} onClick={() => move(i, -1)}>Up</button><button className="btn btn--sm" disabled={i === order.length - 1} onClick={() => move(i, 1)}>Down</button></div>)}
        <label>Rounds<input type="number" className="input" min="1" max="20" value={rounds} onChange={e => setRounds(Number(e.target.value))} /></label>
        <button className="btn" disabled={busy || order.length < 2} onClick={() => action("", "PUT", { teamIds: order, rounds }, "Draft setup saved.")}>Save order and rounds</button>
        <label>Roster file<input type="file" className="input" accept=".csv,.xlsx" onChange={e => setFile(e.target.files?.[0] || null)} /></label>
        <button className="btn" disabled={busy || !file} onClick={() => { const form = new FormData(); form.append("file", file); setImportErrors([]); action("/roster", "POST", form); }}>Import roster</button>
        {importErrors.length > 0 && <div className="callout callout--error" role="alert"><b>Roster not imported:</b><ul>{importErrors.map((e, i) => <li key={i}>Row {e.row}: {e.message}</li>)}</ul></div>}
        <button className="btn btn--primary" disabled={busy || !data.players.length || order.length < 2} onClick={() => action("/start", "POST", null, "Draft started.")}>Start draft</button>
        {(!data.players.length || order.length < 2) && <p className="subtle">Before starting: {!data.players.length ? "import a roster" : ""}{!data.players.length && order.length < 2 ? " and " : ""}{order.length < 2 ? "select at least two teams" : ""}.</p>}</>}
    </div></div>
    {!admin && data.coachTeamId && <div className="card" role="region" aria-label="Your team roster"><div className="card__header"><h2 className="h3">Your team roster · {teamName(data.coachTeamId)}</h2></div><div className="card__body stack gap-2" aria-live="polite">
      {!ownPicks.length && <p className="muted">No players picked for your team yet.</p>}
      {ownPicks.map(p => <div key={p.overall}><b>#{p.overall} · {data.players.find(x => x.playerId === p.playerId)?.name || p.playerId}</b> <span className="subtle">— {pickLabel(p)}</span>{pickAudit(p)}</div>)}
    </div></div>}
    <div className="card"><div className="card__header"><h2 className="h3">Players</h2></div><div className="card__body stack gap-2">
      {!players.length && <p className="muted">{admin ? "No roster imported yet. Use Commissioner setup to import a CSV or Excel file." : "No roster published yet. The commissioner will import it before the draft starts."}</p>}
      {!admin && players.length > 0 && <><p className="subtle">Save your private priorities before or during the draft. They are used only when your two-minute turn expires; you still pick live.</p><button className="btn" disabled={busy} onClick={() => action("/priorities", "PUT", { playerIds: priorities }, "Personal priorities saved.")}>Save personal priorities</button></>}
      {!admin && priorities.length > 0 && <div className="stack gap-2">{priorities.map((id, i) => <div key={id} className="row gap-2"><b>#{i + 1} {data.players.find(p => p.playerId === id)?.name || id}</b><button className="btn btn--sm" disabled={i === 0} onClick={() => movePriority(i, -1)}>Up</button><button className="btn btn--sm" disabled={i === priorities.length - 1} onClick={() => movePriority(i, 1)}>Down</button></div>)}</div>}
      {players.map(p => <div key={p.playerId} className="row gap-2 items-center"><div className="flex-1"><b>{p.name}</b> <span className="subtle">#{p.playerId}{p.rank ? ` · Rank ${p.rank}` : ""}</span></div>
        {picked.has(p.playerId) ? <span className="pill">Picked</span> : <>{!admin && <button className="btn btn--sm" onClick={() => rank(p.playerId)}>{priorities.includes(p.playerId) ? `Priority ${priorities.indexOf(p.playerId) + 1}` : "Prioritize"}</button>}
          <button className="btn btn--sm btn--primary" disabled={busy || !current || current.teamId !== data.coachTeamId || data.status !== "active"} onClick={() => pick(p)}>Pick</button></>}
      </div>)}
    </div></div>
    <div className="card"><div className="card__header"><h2 className="h3">Picks and team rosters</h2></div><div className="card__body stack gap-2">
      {!data.picks.length && <p className="muted">No picks yet.</p>}
      {data.picks.map(p => <div key={p.overall}>#{p.overall} · Round {p.round} · {teamName(p.teamId)} — {p.skipped ? pickLabel(p) : <>{data.players.find(x => x.playerId === p.playerId)?.name || p.playerId} <span className="subtle">({pickLabel(p)})</span></>}{pickAudit(p)}</div>)}
      {data.teams.filter(t => admin || t.teamId === data.coachTeamId).map(t => <button key={t.teamId} className="btn btn--sm" onClick={() => exportRoster(t.teamId)}>Export {t.name} roster CSV</button>)}
    </div></div></>}
  </div>;
}
