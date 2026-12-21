import { useCallback, useEffect, useState } from "react";
import { useLeagueApi } from "../lib/useLeagueApi";
import { navigateToDraft, navigateToManageTab } from "../lib/navigation";
import PracticeNavigation from "../components/PracticeNavigation";

export default function PracticeSignupPage({ leagueId, me }) {
  const api = useLeagueApi(leagueId);
  const [season, setSeason] = useState("");
  const [data, setData] = useState(null);
  const [selected, setSelected] = useState([]);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const [loading, setLoading] = useState(true);
  const admin = me?.isGlobalAdmin || me?.memberships?.some(m => m.leagueId === leagueId && m.role === "LeagueAdmin");

  const load = useCallback(async (value = "") => {
    if (!leagueId) return;
    setError("");
    setLoading(true);
    try {
      const next = await api(`/api/practice-signup${value ? `?season=${encodeURIComponent(value)}` : ""}`);
      setData(next);
      setSeason(next.seasonLabel || "");
      setSelected(next.optionIds || []);
    } catch (e) { setError(e.message); } finally { setLoading(false); }
  }, [api, leagueId]);
  useEffect(() => { load(); }, [load]);

  function move(index, direction) {
    setSelected(current => {
      const next = [...current];
      [next[index], next[index + direction]] = [next[index + direction], next[index]];
      return next;
    });
  }

  async function save() {
    setBusy(true); setError(""); setMessage("");
    try {
      const next = await api(`/api/practice-signup?season=${encodeURIComponent(season)}`, { method: "PUT", body: JSON.stringify({ optionIds: selected }) });
      setData(next); setSelected(next.optionIds || []); setMessage("Preferences saved. No space has been reserved.");
    } catch (e) { setError(e.message); } finally { setBusy(false); }
  }

  async function assign(team, optionId, remove = false) {
    setBusy(true); setError(""); setMessage("");
    try {
      const next = await api(`/api/practice-signup/assignments?season=${encodeURIComponent(season)}`, { method: "POST", body: JSON.stringify({ teamId: team.teamId, division: team.division, optionId, remove }) });
      setData(next); setMessage(remove ? "Historical assignment removed." : "Historical assignment recorded. No current slot was reserved.");
    } catch (e) { setError(e.message); } finally { setBusy(false); }
  }

  const options = data?.options || [];
  const selectedOptions = selected.map(id => options.find(o => o.id === id) || { id, fieldName: "Unavailable in the current import" });
  return <div className="container stack gap-4">
    <div className="card"><div className="card__header"><h1 className="h2">Practice signup</h1><PracticeNavigation active="preferences" /><p className="subtle">Rank 2–3 historical options for your team. These are preferences, not reservations or a guarantee of current availability.</p></div><div className="card__body stack gap-3">
      {error && <div className="callout callout--error" role="alert">{error} <button className="btn btn--sm" onClick={() => load(season)}>Retry</button></div>}
      {message && <div className="callout" role="status">{message}</div>}
      {loading && <div className="muted" role="status">Loading historical availability...</div>}
      <label>Historical season <select className="input" value={season} onChange={e => { setSeason(e.target.value); load(e.target.value); }}>
        {!data?.seasons?.length && <option value="">No imported seasons</option>}
        {data?.seasons?.map(s => <option key={s}>{s}</option>)}
      </select></label>
      {data && <div className="subtle">Source: {data.source || "No source imported"}{data.asOf ? ` · Imported ${new Date(data.asOf).toLocaleDateString()}` : ""} · All times US/Eastern</div>}
      {admin && <div className="callout">Import or update historical data in <a href="#manage" onClick={e => { e.preventDefault(); navigateToManageTab(null, "field-inventory"); }}>Manage → Field Inventory Import</a>. Use a county .xlsx workbook (see docs/2026 AGSA Spring Field Grid (1).xlsx for the bundled example); select tabs, preview and commit for the historical season.</div>}
      {data && !options.length && <div className="callout" role="status">No historical availability is available for this season/division. Ask a commissioner to import and commit field inventory. <a href="#practice">Book current practice space</a> instead if you need a reservation.</div>}
      {season && <a className="link" href="#draft" onClick={e => { e.preventDefault(); navigateToDraft(null, { season, division: data?.division || "" }); }}>Open player draft for this season</a>}
      {!admin && <><h2 className="h3">Your ranked preferences ({selected.length}/3)</h2>
        {!selected.length && <p className="subtle">Choose 2–3 distinct options below, then use Up/Down to rank them. Your first choice is the highest priority.</p>}
        {selectedOptions.map((o, i) => <div key={o.id} className="row gap-2 items-center"><b>#{i + 1}</b><span className="flex-1">{o.fieldName} · {o.date} {o.startTime}–{o.endTime}</span><button className="btn btn--sm" disabled={i === 0} onClick={() => move(i, -1)} aria-label={`Move option ${i + 1} up`}>Up</button><button className="btn btn--sm" disabled={i === selected.length - 1} onClick={() => move(i, 1)} aria-label={`Move option ${i + 1} down`}>Down</button><button className="btn btn--sm" onClick={() => setSelected(selected.filter(id => id !== o.id))} aria-label={`Remove option ${i + 1}`}>Remove</button></div>)}
      </>}
    </div></div>
    {options.length > 0 && <div className="card"><div className="card__header"><h2 className="h3">Historical field options</h2></div><div className="card__body stack gap-2">
      {options.map(o => <div key={o.id} className="row gap-2 items-center"><div className="flex-1"><b>{o.fieldName}</b> · {o.date} · {o.startTime}–{o.endTime}</div>{!admin && <button className="btn btn--sm" disabled={selected.includes(o.id) || selected.length >= 3} onClick={() => setSelected([...selected, o.id])}>{selected.includes(o.id) ? "Selected" : "Add option"}</button>}</div>)}
      {!admin && <button className="btn btn--primary" disabled={busy || selected.length < 2 || selected.length > 3} onClick={save}>{busy ? "Saving..." : "Save ranked preferences"}</button>}
    </div></div>}
    {admin && <div className="card"><div className="card__header"><h2 className="h3">Team priorities</h2><p className="subtle">Assignment is explicit and historical only; no current field slot is reserved.</p></div><div className="card__body stack gap-2">{!data?.teams?.length && <p className="muted">No teams have submitted preferences yet.</p>}{data?.conflicts?.map(c => <div key={c.optionId} className="callout callout--warning" role="status">Conflict: {options.find(o => o.id === c.optionId)?.fieldName || c.optionId} — {c.teamIds.join(", ")}</div>)}{data?.teams?.map(t => <div key={`${t.division}-${t.teamId}`}><b>{t.teamName} ({t.division})</b><ol className="list-decimal pl-6">{t.optionIds.map(id => { const o = options.find(x => x.id === id); const assignment = data.assignments?.find(a => a.optionId === id); return <li key={id}>{o ? `${o.fieldName} · ${o.date} ${o.startTime}–${o.endTime}` : "Option unavailable in current import"} {assignment ? <>{assignment.teamId === t.teamId && assignment.division === t.division ? <button className="btn btn--sm" disabled={busy} onClick={() => assign(t, id, true)}>Remove assignment</button> : <span className="pill">Assigned to {assignment.teamId}</span>}</> : o && <button className="btn btn--sm" disabled={busy} onClick={() => assign(t, id)}>Assign to {t.teamName}</button>}</li>; })}</ol></div>)}</div></div>}
    {!admin && !!data?.assignments?.length && <div className="card"><div className="card__header"><h2 className="h3">Historical assignments</h2></div><div className="card__body">{data.assignments.map(a => { const o = options.find(x => x.id === a.optionId); return <div key={a.optionId}>{o ? `${o.fieldName} · ${o.date} ${o.startTime}–${o.endTime}` : a.optionId} — historical only</div>; })}</div></div>}
  </div>;
}
