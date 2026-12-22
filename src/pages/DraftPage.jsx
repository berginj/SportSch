import { useCallback, useEffect, useRef, useState } from "react";
import { useLeagueApi } from "../lib/useLeagueApi";
import { ConfirmDialog } from "../components/Dialogs";
import { useConfirmDialog } from "../lib/useDialogs";
import { readLocationSearchParams, replaceLocation } from "../lib/locationState";
import "./DraftPage.css";

const query = (season, division) => `?season=${encodeURIComponent(season)}&division=${encodeURIComponent(division)}`;
const contextKey = leagueId => `gameswap_draft_context:${leagueId}`;
const reasonLabel = { "coach-priority": "priority list", "school-position": "position + school", position: "position", school: "school", "roster-rank": "roster rank", "roster-order": "roster rank" };
const playerDetails = (player, gate = false) => [player?.school, player?.position, player?.grade && `Grade ${player.grade}`, player?.evaluated && `Evaluated${player.evaluationRank ? ` #${player.evaluationRank}` : ""}`, gate && player?.evaluated === false && "Not evaluated", player?.tier && `Tier ${player.tier}`, player?.unavailableNight && `Unavailable ${player.unavailableNight}`].filter(Boolean).join(" · ");
const values = (players, key) => [...new Map(players.map(p => p[key]).filter(Boolean).map(value => [value.toLowerCase(), value])).values()].sort((a, b) => a.localeCompare(b));
const ruleDefaults = { turnSeconds: 120, firstRoundSeconds: 180, autoRounds: false, gradeBalance: true, evaluationGate: true, tierCaps: {}, placementRound: 1, placementByTier: false, allowAssistantChild: false, tierRounds: {} };
const sourceLabel = p => p.source === "placement" ? "Commissioner placement" : p.source === "sibling" ? "Linked sibling" : p.source === "timeout" ? "Auto-pick" : "Manual pick";
const selectionReason = p => (p.reason || "").split(";").map(r => reasonLabel[r] || (r === "evaluation-fallback" ? "evaluation fallback" : r)).join(" · ");
const statusLabel = status => ({ setup: "Setup", active: "Live", paused: "Paused", completed: "Completed" })[status] || status;
const draftRules = data => ({ ...ruleDefaults, ...data?.rules });
const tierText = (mapping = {}) => Object.entries(mapping).map(([key, value]) => `${key}=${value}`).join(",");
const parseTierText = text => Object.fromEntries(text.split(",").filter(x => x.includes("=")).map(x => { const [key, value] = x.split("="); return [key.trim(), Number(value)]; }));

function DraftGrid({ data }) {
  const teams = data.teams || [];
  if (!teams.length) return null;
  const latest = data.picks?.at(-1);
  const rounds = Array.from({ length: data.rounds || 1 }, (_, i) => i + 1);
  const byOverall = new Map((data.picks || []).map(p => [p.overall, p]));
  const player = id => data.players?.find(p => p.playerId === id);
  return <section className="card draft-board" aria-labelledby="draft-board-title"><div className="card__header"><h2 className="h3" id="draft-board-title">Draft board</h2><p className="subtle">Rounds run in snake order. Scroll across to see every team.</p></div><div className="card__body">
    <div className="draft-grid-scroll" tabIndex="0" role="region" aria-label="Scrollable draft board"><table className="draft-grid"><caption className="sr-only">Draft picks by round and team; arrows show snake order.</caption><thead><tr><th scope="col">Round</th>{teams.map(t => <th key={t.teamId} scope="col">{t.name}</th>)}</tr></thead><tbody>
      {rounds.map(round => <tr key={round}><th scope="row"><span>Round {round}</span><span className="draft-grid__direction" aria-label={round % 2 ? "Left to right" : "Right to left"}>{round % 2 ? "→" : "←"}</span></th>{teams.map((team, index) => {
        const overall = (round - 1) * teams.length + (round % 2 ? index + 1 : teams.length - index);
        const pick = byOverall.get(overall);
        const selected = player(pick?.playerId);
        const onClock = data.current?.overall === overall && ["active", "paused"].includes(data.status);
        const latestPick = pick && latest?.overall === pick.overall;
        return <td key={team.teamId} className={[onClock ? "draft-grid__clock" : "", latestPick ? "draft-grid__latest" : "", pick?.skipped ? "draft-grid__skipped" : "", pick?.source === "timeout" ? "draft-grid__auto" : ""].filter(Boolean).join(" ")} aria-current={onClock ? "step" : undefined} aria-label={`Round ${round}, ${team.name}, pick ${overall}${onClock ? data.status === "paused" ? ", current pick, paused" : ", on the clock" : ""}${latestPick ? ", latest pick" : ""}${pick ? pick.skipped ? ", skipped" : `, ${selected?.name || pick.playerId}, ${sourceLabel(pick)}` : ""}`}>
          <span className="draft-grid__number">#{overall}</span>
          {onClock && <span className="draft-grid__state">{data.status === "paused" ? "Current pick · paused" : "On the clock"}</span>}
          {latestPick && <span className="draft-grid__state">Latest pick</span>}
          {pick ? <><strong>{pick.skipped ? "Skipped" : selected?.name || pick.playerId}</strong>{!pick.skipped && playerDetails(selected, data.rules?.evaluationGate) && <span className="subtle">{playerDetails(selected, data.rules?.evaluationGate)}</span>}{pick.skipped ? <span className="subtle">Commissioner skip</span> : <span className={pick.source === "timeout" ? "draft-grid__source" : "subtle"}>{pick.source === "timeout" ? "Auto" : sourceLabel(pick)}{pick.source === "timeout" && ` · ${selectionReason(pick) || "roster rank"}`}{pick.source === "placement" && pick.reason && ` · ${pick.reason}`}</span>}</> : !onClock && <span className="subtle">Upcoming</span>}
        </td>;
      })}</tr>)}
    </tbody></table></div>
  </div></section>;
}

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
  const [rules, setRules] = useState(ruleDefaults);
  const [tierRoundText, setTierRoundText] = useState("");
  const [tierCapText, setTierCapText] = useState("");
  const [placement, setPlacement] = useState({ teamId: "", playerId: "", role: "head", reason: "", round: "" });
  const [undoReason, setUndoReason] = useState("");
  const [priorities, setPriorities] = useState([]);
  const [preferredSchools, setPreferredSchools] = useState([]);
  const [preferredPositions, setPreferredPositions] = useState([]);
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
  const applyPreferences = useCallback(next => {
    if (prioritiesDirty.current) return;
    setPriorities(next.priorities || []);
    setPreferredSchools(next.preferredSchools || []);
    setPreferredPositions(next.preferredPositions || []);
  }, []);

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
      if (!silent) { setOrder(next.teams.map(t => t.teamId)); setRounds(next.rounds); setRules(draftRules(next)); setTierRoundText(tierText(next.rules?.tierRounds)); setTierCapText(tierText(next.rules?.tierCaps)); }
      applyPreferences(next);
      return next;
    } catch (e) { if (silent) setConnectionError(e.message || "Live updates are unavailable."); else setError(e.message); }
  }, [api, leagueId, season, division, setBoard, applyPreferences]);

  useEffect(() => {
    if (!leagueId) return;
    api("/api/divisions").then(result => setDivisions(Array.isArray(result) ? result : [])).catch(e => setError(e.message));
  }, [api, leagueId]);
  useEffect(() => { load(); }, [load]);
  useEffect(() => { prioritiesDirty.current = false; setPriorities([]); setPreferredSchools([]); setPreferredPositions([]); }, [leagueId, season, division]);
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
        const next = await load(true);
        if (next && rules.autoRounds) setRounds(next.rounds);
      } else {
        setBoard(result);
        if (suffix === "" || suffix === "/control" && body?.action === "lottery") {
          setOrder(result.teams.map(t => t.teamId)); setRounds(result.rounds); setRules(draftRules(result));
          setTierRoundText(tierText(result.rules?.tierRounds)); setTierCapText(tierText(result.rules?.tierCaps));
        }
        if (suffix === "/priorities") prioritiesDirty.current = false;
        applyPreferences(result);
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
  function togglePreference(value, setter) {
    prioritiesDirty.current = true;
    setter(previous => previous.includes(value) ? previous.filter(x => x !== value) : [...previous, value]);
  }
  async function pick(player) {
    if (!current || !await requestConfirm({ title: "Confirm player pick", message: `Draft ${player.name} for ${teamName(current.teamId)}? The commissioner can undo only with a recorded reason.`, confirmLabel: "Confirm pick" })) return;
    await action("/picks", "POST", { playerId: player.playerId, expectedPick: current.overall }, "Player selected.");
  }
  const picked = new Set(data?.picks?.filter(p => p.playerId).map(p => p.playerId) || []);
  const players = [...(data?.players || [])].sort((a, b) => {
    const ai = priorities.indexOf(a.playerId), bi = priorities.indexOf(b.playerId);
    return (ai < 0 ? 9999 : ai) - (bi < 0 ? 9999 : bi) || (data?.rules?.evaluationGate ? Number(!!b.evaluated) - Number(!!a.evaluated) : 0) || ((a.evaluationRank ?? a.rank) || 9999) - ((b.evaluationRank ?? b.rank) || 9999) || a.name.localeCompare(b.name);
  });
  const teamName = id => data?.teams?.find(t => t.teamId === id)?.name || id;
  const current = data?.current;
  const visibleRules = draftRules(data);
  const ownPicks = data?.picks?.filter(p => !p.skipped && p.teamId === data.coachTeamId) || [];
  const seconds = data?.status === "paused" ? data.remainingSeconds : data?.turnDeadline ? Math.max(0, Math.ceil((Date.parse(data.turnDeadline) - now - clockOffset.current) / 1000)) : null;
  const countdown = seconds == null ? "" : `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`;
  const clockText = data?.status === "paused" ? countdown || "Waiting for server clock" : data?.turnDeadline ? countdown : "Waiting for server clock";
  const setupDirty = !!data && (JSON.stringify(order) !== JSON.stringify(data.teams.map(t => t.teamId)) || rounds !== data.rounds || JSON.stringify(rules) !== JSON.stringify(draftRules(data)));
  const pickLabel = p => p.skipped ? `Skipped by commissioner (${p.actor || "commissioner"})` : p.source === "timeout" ? `Auto-pick: ${selectionReason(p) || "roster rank"} (timer expired)` : p.source === "placement" ? `Placement: ${p.reason}` : p.source === "sibling" ? "Linked sibling" : "Manual pick";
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
  return <div className="container stack gap-4 draft-page">
    <ConfirmDialog open={!!confirmState} title={confirmState?.title} message={confirmState?.message} confirmLabel={confirmState?.confirmLabel} cancelLabel={confirmState?.cancelLabel} onConfirm={handleConfirm} onCancel={handleCancel} />
    <div className="card"><div className="card__header"><h1 className="h2">Player draft</h1><p className="subtle">League, season and division scoped. The commissioner sets the starting order; rounds alternate in snake order.</p></div><div className="card__body stack gap-3">
      {error && <div className="callout callout--error" role="alert">{error} {season && division && <button className="btn btn--sm" onClick={() => load()}>Retry</button>}</div>}{message && <div className="callout" role="status">{message}</div>}
      {connectionError && <div className="callout callout--error" role="alert">Live updates unavailable: {connectionError} <button className="btn btn--sm" onClick={() => load(true)}>Retry live updates</button></div>}
      <div className="row gap-3"><label className="flex-1">Season<input className="input" value={season} placeholder="e.g. Spring 2027" onChange={e => changeContext(e.target.value, division)} /></label><label className="flex-1">Division<select className="input" value={division} onChange={e => changeContext(season, e.target.value)}><option value="">Select division</option>{divisions.map(d => <option key={d.code} value={d.code}>{d.name || d.code}</option>)}{division && !divisions.some(d => d.code === division) && <option value={division}>{division}</option>}</select></label></div>
      {!season || !division ? <div className="callout">Select a season and division to open the board. Use the exact season label shared by your commissioner.</div> : !data && !error && <div className="muted" role="status">Loading draft...</div>}
    </div></div>
    {data && <><div className="card"><div className="card__header"><h2 className="h3">Draft progress</h2></div><div className="card__body stack gap-2">
      <div className="row gap-2"><span className={`pill${data.status === "active" ? " pill--ok" : data.status === "paused" ? " pill--warning" : ""}`}>{statusLabel(data.status)}</span><span>{data.picks.length} / {data.teams.length * data.rounds} picks</span><span>{data.players.length - picked.size} remaining players</span></div>
      {!!data.teams.length && <div className="subtle">Initial order: {data.teams.map(t => t.name).join(" → ")}</div>}
      {current && <div className="callout"><b>{data.status === "paused" ? "Current pick (paused):" : "On the clock:"}</b> Round {current.round}, pick {current.overall} — {teamName(current.teamId)}{data.next && <> · <b>Next:</b> {teamName(data.next.teamId)}</>}</div>}
      {["active", "paused"].includes(data.status) && current && <div className={seconds != null && seconds <= 30 && data.status === "active" ? "callout callout--warning" : "callout"} role="status"><b>{data.status === "paused" ? "Clock paused" : "Time remaining"}:</b> <span className="draft-clock">{clockText}</span>{data.status === "active" && <span> · Auto-pick: priority list → position + school → position → school → roster rank.</span>}{seconds != null && seconds <= 30 && data.status === "active" && current.teamId === data.coachTeamId && <b> Your turn is ending soon.</b>}</div>}
      {data.status === "completed" && <div className="callout" role="status">Draft completed.</div>}
      <div className="draft-rules"><h3 className="h3">Draft rules</h3><p className="subtle">Snake order · {visibleRules.turnSeconds ?? 120}s per pick · first round {visibleRules.firstRoundSeconds ?? 180}s{visibleRules.autoRounds ? " · rounds from roster ÷ teams" : ""}. {visibleRules.gradeBalance ? "Grade balance is enforced by the imported pool ratio (rounded up per team)." : "Grade balance is off."} {visibleRules.evaluationGate ? "Evaluated players go first; a legal non-evaluated fallback is allowed only when this team has no legal evaluated player." : "Evaluation gate is off."}</p><p className="subtle">Timeout: priority list → position + school → position → school → roster rank. Within each tier: evaluation rank before roster rank, then player ID; unranked follow ranked. School and position preferences are unordered and private. {visibleRules.tierCaps && Object.keys(visibleRules.tierCaps).length ? `Tier caps: ${Object.entries(visibleRules.tierCaps).map(([key, value]) => `${key}: ${value}`).join(", ")}.` : "No tier caps."} {visibleRules.placementByTier ? "Coach-child placement round follows evaluation tier." : `Coach-child placement round: ${visibleRules.placementRound || 1}.`} {visibleRules.allowAssistantChild ? "One assistant coach child allowed per team." : "Head coach child only."} Linked siblings take the same team’s next pick.</p>
        {data.rules?.gradeBalance && data.gradeCaps && Object.keys(data.gradeCaps).length > 0 && <p className="subtle">Grade maximums per team: {Object.entries(data.gradeCaps).map(([g, n]) => `${g}: ${n} (pool ${data.gradeCounts?.[g] || 0})`).join(" · ")}.</p>}</div>
      {data.status === "paused" && <div className="callout callout--warning" role="status">Draft paused. Picks and the clock are stopped; resume restores the remaining time.</div>}
      {admin && data.status === "active" && <button className="btn" disabled={busy} onClick={() => action("/control", "POST", { action: "pause" }, "Draft paused.")}>Pause draft</button>}
      {admin && data.status === "paused" && <button className="btn" disabled={busy} onClick={() => action("/control", "POST", { action: "resume" }, "Draft resumed.")}>Resume draft</button>}
      {admin && current && ["active", "paused"].includes(data.status) && <button className="btn" disabled={busy} onClick={() => action("/control", "POST", { action: "skip", expectedPick: current.overall }, "Missed turn skipped; no player selected.")}>Skip missed turn</button>}
      {admin && data.picks.length > 0 && <div className="row gap-2 draft-undo"><label className="flex-1">Undo reason<input className="input" value={undoReason} onChange={e => setUndoReason(e.target.value)} maxLength={500} /></label><button className="btn" disabled={busy || !undoReason.trim()} onClick={() => action("/control", "POST", { action: "undo", expectedPick: data.picks.at(-1).overall, reason: undoReason }, "Last pick undone.")}>Undo last pick</button></div>}
      {data.status === "setup" && <div className="subtle">{admin ? "Select at least two teams, save their order, import a roster, then start the draft." : "The commissioner has not started this draft. Check back when they publish the board."}</div>}
      {admin && data.status === "setup" && <><h3 className="h3">Commissioner setup</h3><p className="subtle">Select teams, then use Up/Down to edit the explicit initial order. Roster CSV or Excel: <code className="draft-columns">playerId,name,rank,school,position,grade,evaluated,evaluationRank,tier,unavailableNight,siblingGroup,coachChildOfTeam</code> (only ID and name required). No contact or parent information. <a href="/samples/draft-roster.csv" download>Download a sample roster</a>.</p>
        <div className="row gap-2 flex-wrap draft-checks">{data.availableTeams.map(t => <label key={t.teamId}><input type="checkbox" checked={order.includes(t.teamId)} onChange={e => setOrder(e.target.checked ? [...order, t.teamId] : order.filter(id => id !== t.teamId))} /> {t.name}</label>)}</div>
        {order.map((id, i) => <div key={id} className="row gap-2"><b>{i + 1}. {data.availableTeams.find(t => t.teamId === id)?.name || id}</b><button className="btn btn--sm" aria-label={`Move ${data.availableTeams.find(t => t.teamId === id)?.name || id} up`} disabled={i === 0} onClick={() => move(i, -1)}>Up</button><button className="btn btn--sm" aria-label={`Move ${data.availableTeams.find(t => t.teamId === id)?.name || id} down`} disabled={i === order.length - 1} onClick={() => move(i, 1)}>Down</button></div>)}
        <div className="draft-setup-fields">
        <label>Rounds<input type="number" className="input" min="1" max="20" value={rounds} onChange={e => setRounds(Number(e.target.value))} /></label>
        <label>Pick clock (seconds)<input type="number" className="input" min="15" max="900" value={rules.turnSeconds} onChange={e => setRules({ ...rules, turnSeconds: Number(e.target.value) })} /></label><label>First round (seconds)<input type="number" className="input" min="15" max="900" value={rules.firstRoundSeconds ?? 180} onChange={e => setRules({ ...rules, firstRoundSeconds: Number(e.target.value) })} /></label>
        <label>Coach-child placement round<input type="number" className="input" min="1" max="20" value={rules.placementRound} onChange={e => setRules({ ...rules, placementRound: Number(e.target.value) })} /></label>
        <label className="draft-check"><input type="checkbox" checked={rules.autoRounds} onChange={e => setRules({ ...rules, autoRounds: e.target.checked })} /> Calculate rounds from roster ÷ teams (floor)</label>
        <label className="draft-check"><input type="checkbox" checked={rules.gradeBalance} onChange={e => setRules({ ...rules, gradeBalance: e.target.checked })} /> Enforce grade balance</label>
        <label className="draft-check"><input type="checkbox" checked={rules.evaluationGate} onChange={e => setRules({ ...rules, evaluationGate: e.target.checked })} /> Draft evaluated players first</label>
        <label className="draft-check"><input type="checkbox" checked={rules.allowAssistantChild} onChange={e => setRules({ ...rules, allowAssistantChild: e.target.checked })} /> Allow one assistant coach child per team</label>
        <label className="draft-check"><input type="checkbox" checked={rules.placementByTier} onChange={e => setRules({ ...rules, placementByTier: e.target.checked })} /> Match placement round to evaluation tier</label>
        <label>Tier placement rounds (A=1,B=2,C=3)<input className="input" value={tierRoundText} placeholder="A=1,B=2,C=3" onChange={e => { setTierRoundText(e.target.value); setRules({ ...rules, tierRounds: parseTierText(e.target.value) }); }} /></label>
        <label>Tier caps per team (A=2,B=3)<input className="input" value={tierCapText} placeholder="A=2,B=3" onChange={e => { setTierCapText(e.target.value); setRules({ ...rules, tierCaps: parseTierText(e.target.value) }); }} /></label>
        </div>
        <button className="btn" disabled={busy || order.length < 2} onClick={() => action("", "PUT", { teamIds: order, rounds, rules }, "Draft setup saved.")}>Save order and rules</button>
        <button className="btn" disabled={busy || data.teams.length < 2} onClick={() => action("/control", "POST", { action: "lottery" }, "Lottery recorded; order remains editable.")}>Run draft-order lottery</button>
        <label>Roster file<input type="file" className="input" accept=".csv,.xlsx" onChange={e => setFile(e.target.files?.[0] || null)} /></label>
        <button className="btn" disabled={busy || !file} onClick={() => { const form = new FormData(); form.append("file", file); setImportErrors([]); action("/roster", "POST", form); }}>Import roster</button>
        {importErrors.length > 0 && <div className="callout callout--error" role="alert"><b>Roster not imported:</b><ul>{importErrors.map((e, i) => <li key={i}>Row {e.row}: {e.message}</li>)}</ul></div>}
        {!!data.players.length && <><h3 className="h3">Coach-child placement</h3><div className="row gap-2 flex-wrap"><label>Team<select className="input" value={placement.teamId} onChange={e => setPlacement({ ...placement, teamId: e.target.value })}><option value="">Select team</option>{data.teams.map(t => <option key={t.teamId} value={t.teamId}>{t.name}</option>)}</select></label><label>Player<select className="input" value={placement.playerId} onChange={e => setPlacement({ ...placement, playerId: e.target.value })}><option value="">Select player</option>{data.players.filter(p => !picked.has(p.playerId)).map(p => <option key={p.playerId} value={p.playerId}>{p.name}</option>)}</select></label><label>Coach role<select className="input" value={placement.role} onChange={e => setPlacement({ ...placement, role: e.target.value })}><option value="head">Head coach</option><option value="assistant">Assistant coach</option></select></label><label>Override round<input className="input" type="number" min="1" max="20" value={placement.round} onChange={e => setPlacement({ ...placement, round: e.target.value })} /></label></div><label>Placement reason<input className="input" value={placement.reason} onChange={e => setPlacement({ ...placement, reason: e.target.value })} /></label><button className="btn" disabled={busy || !placement.teamId || !placement.playerId || !placement.reason.trim()} onClick={() => action("/placements", "POST", { ...placement, round: placement.round ? Number(placement.round) : null }, "Placement recorded.")}>Place coach child</button></>}
        <button className="btn btn--primary" disabled={busy || !data.players.length || order.length < 2 || setupDirty} onClick={() => action("/start", "POST", null, "Draft started.")}>Start draft</button>
        {setupDirty ? <p className="subtle">Save your order and rules before starting the draft.</p> : (!data.players.length || order.length < 2) && <p className="subtle">Before starting: {!data.players.length ? "import a roster" : ""}{!data.players.length && order.length < 2 ? " and " : ""}{order.length < 2 ? "select at least two teams" : ""}.</p>}</>}
    </div></div>
    <DraftGrid data={data} />
    {!admin && data.coachTeamId && <div className="card" role="region" aria-label="Your team roster"><div className="card__header"><h2 className="h3">Your team roster · {teamName(data.coachTeamId)}</h2></div><div className="card__body stack gap-2" aria-live="polite">
      {!ownPicks.length && <p className="muted">No players picked for your team yet.</p>}
      {ownPicks.map(p => <div key={p.overall}><b>#{p.overall} · {data.players.find(x => x.playerId === p.playerId)?.name || p.playerId}</b>{playerDetails(data.players.find(x => x.playerId === p.playerId)) && <span className="subtle"> · {playerDetails(data.players.find(x => x.playerId === p.playerId))}</span>} <span className="subtle">— {pickLabel(p)}</span>{pickAudit(p)}</div>)}
    </div></div>}
    <div className="card"><div className="card__header"><h2 className="h3">Players</h2></div><div className="card__body stack gap-2">
      {!players.length && <p className="muted">{admin ? "No roster imported yet. Use Commissioner setup to import a CSV or Excel file." : "No roster published yet. The commissioner will import it before the draft starts."}</p>}
      {!admin && players.length > 0 && <><p className="subtle">Save private priorities before or during the draft. At timeout: priority list → position + school → position → school → roster rank. Within each tier, evaluation rank takes precedence over roster rank; unranked follow ranked, then ordinal player ID breaks ties. Only legal players are considered. You still pick live.</p>
        <fieldset className="draft-preferences"><legend>Preferred schools (any match)</legend><div className="row gap-2 flex-wrap">{values(players, "school").map(value => <label key={value}><input type="checkbox" checked={preferredSchools.includes(value)} onChange={() => togglePreference(value, setPreferredSchools)} /> {value}</label>)}</div>{!values(players, "school").length && <p className="subtle">No schools supplied in this roster.</p>}</fieldset>
        <fieldset className="draft-preferences"><legend>Preferred positions (any match)</legend><div className="row gap-2 flex-wrap">{values(players, "position").map(value => <label key={value}><input type="checkbox" checked={preferredPositions.includes(value)} onChange={() => togglePreference(value, setPreferredPositions)} /> {value}</label>)}</div>{!values(players, "position").length && <p className="subtle">No positions supplied in this roster.</p>}</fieldset>
        <button className="btn" disabled={busy} onClick={() => action("/priorities", "PUT", { playerIds: priorities, schools: preferredSchools, positions: preferredPositions }, "Personal priorities saved.")}>Save personal priorities</button></>}
      {!admin && priorities.length > 0 && <div className="stack gap-2">{priorities.map((id, i) => <div key={id} className="row gap-2"><b>#{i + 1} {data.players.find(p => p.playerId === id)?.name || id}</b><button className="btn btn--sm" disabled={i === 0} onClick={() => movePriority(i, -1)}>Up</button><button className="btn btn--sm" disabled={i === priorities.length - 1} onClick={() => movePriority(i, 1)}>Down</button></div>)}</div>}
      {players.map(p => <div key={p.playerId} className="row gap-2 items-center"><div className="flex-1"><b>{p.name}</b> <span className="subtle">#{p.playerId}{p.rank ? ` · Rank ${p.rank}` : ""}{playerDetails(p, data.rules?.evaluationGate) && ` · ${playerDetails(p, data.rules?.evaluationGate)}`}</span>{p.unavailableNight && data.practiceNights?.[data.coachTeamId] === p.unavailableNight && <span className="draft-warning">Warning: your assigned or top-preferred practice night is {p.unavailableNight}.</span>}{admin && p.unavailableNight && Object.entries(data.practiceNights || {}).filter(([, night]) => night === p.unavailableNight).map(([team]) => <span key={team} className="draft-warning">Warning: {teamName(team)} practice night is {p.unavailableNight}.</span>)}</div>
        {picked.has(p.playerId) ? <span className="pill">Picked</span> : <>{!admin && <button className="btn btn--sm" onClick={() => rank(p.playerId)}>{priorities.includes(p.playerId) ? `Priority ${priorities.indexOf(p.playerId) + 1}` : "Prioritize"}</button>}
          {!admin && <button className="btn btn--sm btn--primary" disabled={busy || !current || current.teamId !== data.coachTeamId || data.status !== "active"} onClick={() => pick(p)}>Pick</button>}</>}
      </div>)}
    </div></div>
    <div className="card"><div className="card__header"><h2 className="h3">Picks and team rosters</h2></div><div className="card__body stack gap-2">
      {!data.picks.length && <p className="muted">No picks yet.</p>}
      {data.picks.map(p => <div key={p.overall}>#{p.overall} · Round {p.round} · {teamName(p.teamId)} — {p.skipped ? pickLabel(p) : <>{data.players.find(x => x.playerId === p.playerId)?.name || p.playerId} <span className="subtle">({pickLabel(p)})</span></>}{pickAudit(p)}</div>)}
      {data.teams.filter(t => admin || t.teamId === data.coachTeamId).map(t => <button key={t.teamId} className="btn btn--sm" onClick={() => exportRoster(t.teamId)}>Export {t.name} roster CSV</button>)}
    </div></div></>}
  </div>;
}
