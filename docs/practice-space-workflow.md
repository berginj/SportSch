# Practice Space Workflow

This document describes the normalized practice-space workflow now used by the admin and coach surfaces.

## Canonical Flow

1. County workbook inventory is imported and committed.
2. Admins review committed rows in `Manage -> Practice Space Admin`.
3. Admins save reusable division aliases, team aliases, and booking policies.
4. Admins preview or apply normalization.
5. Normalization backfills deterministic canonical availability rows into `GameSwapSlots`.
6. Coaches request, move, or cancel practice blocks from the Practice Portal.
7. Commissioner-reviewed requests are approved or rejected from the same admin surface.

## Primary Surfaces

- `Manage -> Practice Space Admin`
  - review committed inventory rows
  - inspect normalization state at the 90-minute block level
  - save mapping and booking-policy decisions
  - normalize missing canonical availability
  - query canonical availability by date, division, and exact time window
  - approve or reject pending practice requests, including moves
- `Practice`
  - browse normalized practice blocks for the signed-in coach's team
  - request auto-approve or commissioner-review space
  - move an active request to another normalized block
  - cancel a pending or approved request
  - the Practice navigation is shared with practice preferences; `Book current space` and `Rank practice preferences` switch between distinct workflows without implying a reservation
- `Coach Onboarding`
  - hands coaches off to the Practice Portal
  - shows current normalized practice request status
- `Practice signup` (`#practice-signup`)
  - coaches choose exactly 2–3 distinct options in priority order; saved preferences can be reordered, replaced or removed, including before team assignment when a coach has a division
  - active division-scoped `practice` rows in `GameSwapFieldAvailabilityAllocations` supply predicted weekly 90-minute patterns (first occurrence and date range shown); game allocations and league-wide allocations are excluded. Season labels derive from the allocation start date (for example, March 2027 is `Spring 2027`); historical committed inventory remains the fallback for seasons without matching allocations.
  - guidance explicitly says the slots are PREDICTED from the last two years of field availability, not confirmed; final assignments follow county-grid confirmation. Submit before the season to identify conflicts before the draft and give parents early visibility.
  - commissioners see team and unassigned-coach priorities and conflicts for the selected season/division; an unassigned coach's preferences are tied to their authenticated user and division, not a fabricated team. Assignment remains explicit and requires a real team.
  - the existing `Manage -> Field Inventory Import` is the actual ingest surface; upload the county `.xlsx`, select/preview tabs, map fields, stage and explicitly commit for a historical season. The bundled `docs/2026 AGSA Spring Field Grid (1).xlsx` is an example only, not a league dataset.
  - source and import date are shown; historical options are not guarantees of current availability and never mutate `GameSwapSlots` or practice requests
- `Draft` (`#draft`)
  - commissioner selects season/division, participating teams, explicit editable first-round order and rounds, then imports CSV or Excel roster (`playerId,name,rank,school,position,grade,evaluated,evaluationRank,tier,unavailableNight,siblingGroup,coachChildOfTeam`; only ID/name required) and starts the draft. `siblingOf` also works. The sample CSV is linked on the setup page.
  - commissioner may run a random setup lottery (audited, editable before start); place at most one coach child per team (head or optional assistant) in a fixed round or tier-mapped round; a reason is required. A linked sibling joins the same team and consumes that team's next open pick. Placements and siblings count toward tier/grade caps and are visible on the board. Undo last pick requires a reason and removes any sibling transaction; it restores a full clock for the restored round. Setup placements can be undone; active draft placements cannot.
  - grade balance is a hard board setting (default on): each grade maximum = ceiling of the imported known-grade ratio × rounds, with zero tolerance; grades 4/5 are normalized (unknown grades are excluded). For example, a pool with 4 fourth-graders and 2 fifth-graders over 2 rounds gives maxima 2 and 1 per team. No minimum is imposed. Tier caps and the evaluated-first gate are commissioner-configurable (gate defaults on). If no legal evaluated player remains for the current team after caps/grade/sibling constraints, that pick alone may take a legal non-evaluated player and is audited as `evaluation-fallback`.
  - roster `unavailableNight` is one weekday (Mon–Sun); coaches see this and a warning when their assigned or top-preferred practice option is on that weekday. It never blocks a selection, and does not change practice bookings.
  - the exact season label and division can be shared with `?draftSeason=<label>&draftDivision=<code>#draft`; the browser recalls the last choice per league without assuming a current draft season
  - roster import is validated before publication; duplicate IDs, missing names/IDs and invalid ranks report rows and do not replace the previous roster
  - snake order alternates rounds (A B C / C B A); the rounds × teams board shows each pick, school/position, skip and timeout, and highlights current/latest cells. It scrolls within its own mobile region. Coaches can select only on their own team's turn and duplicate/stale picks are rejected using Azure ETags.
  - coaches can privately prioritize players and select any preferred schools/positions shown in the roster; these sets are unordered and comparisons are case-insensitive and trimmed. Shared roster ranks are optional and do not determine team order. Coaches pick live; on timeout (120 seconds default, first round 180 default) the server considers only legal players: (1) highest still-available player on the coach's priority list; (2) best rank matching any preferred position AND school; (3) best rank matching any preferred position; (4) best rank matching any preferred school; (5) best rank among all remaining players. Within every tier: evaluation rank when present before roster rank, unranked after ranked, then ordinal player ID. Missing preference types skip their tiers. If multiple coaches have preferences for a team, the most recently saved nonempty set wins (user ID breaks ties); an exhausted player list proceeds through the remaining tiers of that coach's set.
  - countdowns are display-only: reads/actions resolve expired turns and catch up consecutive missed deadlines using server time. No background timer is required for board access. Pause stops the clock and resume restores the remaining time; the next turn starts a fresh configured window. Legacy active boards initialize a fresh clock on their first read.
  - timeout picks show `auto-draft`, exact expiry time and selection tier (`coach-priority` = priority list, `school-position` = position + school, `position`, `school`, `roster-rank`); manual and commissioner-skipped picks remain distinguishable. The coach's own team roster updates as picks land (2-second polling and immediate mutation response) and remains visible after completion.
  - only minimum player fields are persisted; no raw roster or youth/parent contact details

## Signup and Draft API / Storage

- `GET/PUT /api/practice-signup?season=<label>` returns/saves `{ optionIds }`; coaches must have an assigned division but may submit without a team. Commissioners can filter with `&division=<code>` and read team/coach priorities but cannot save another team's choice. Success uses `{ data: ... }`.
- `GET/PUT /api/draft?season=<label>&division=<code>` reads/configures `{ teamIds, rounds, rules }`; `POST /api/draft/roster` imports multipart field `file`; `POST /api/draft/start` starts; `POST /api/draft/picks` takes `{ playerId, expectedPick }`; `POST /api/draft/placements` takes `{ teamId, playerId, reason, role, round? }`; `PUT /api/draft/priorities` takes `{ playerIds, schools, positions }` (omitted fields preserve previous values); GET returns only the caller's `priorities`, `preferredSchools` and `preferredPositions`. All require `x-league-id`.
- `GameSwapPracticePreferences`: PK `PRACPREF|{leagueId}|{seasonHash}`, RK hash of division/team (or division plus `coach:{userId}` when unassigned); JSON preference. Existing team rows are preserved; when a coach later receives a team and resaves, their unassigned row is migrated to the team key.
- `GameSwapDraftBoards`: PK `DRAFT|{leagueId}|{seasonHash}|{division}`, RK `board`; single ETag-protected JSON board with order/picks (max 150 picks), UTC turn start/deadline and paused remaining milliseconds. The GET board also returns server time for client countdown alignment.
- `GameSwapDraftPlayers`: PK `DRAFTPLAYER|{leagueId}|{importId}`, RK hash of player ID; validated roster published via board pointer. `GameSwapDraftPriorities`: PK `DRAFTPRIORITY|{leagueId}|{seasonHash}|{division}|{userId}`, RK `rank`; legacy ranked `Data` columns plus `Schools`/`Positions` JSON fields. No preferences are shared with other coaches.

## Pilot operations and assignment policy

- `POST /api/draft/control` accepts `{ action: "pause"|"resume"|"skip"|"undo"|"lottery", expectedPick?, reason? }`; skip requires the current pick and records the commissioner, visible `skipped` state and time without selecting a player. Undo requires a reason and optional expected latest overall (ETag-safe); lottery is setup-only and records the resulting order/actor/time. Pause blocks picks and stops the clock until resume; remaining time is preserved. `GET /api/draft/export?season=...&division=...&teamId=...` returns `{ data: { csv } }` including pick source, selection reason and timestamp; commissioners may export any participating team, coaches only their own.
- `POST /api/practice-signup/assignments?season=...` accepts `{ teamId, division, optionId, remove? }` (commissioner only). The team must have ranked the option. The server rejects duplicate or overlapping field/date/time assignments across teams; commissioner removal is explicit. The assignment row is stored under `GameSwapPracticePreferences` RK `assignments` and never mutates `GameSwapSlots`.
- Commissioners see preference conflicts for shared/overlapping historical options; coaches see only their own historical assignments. No automatic allocation policy exists.
- Coach invites: in Manage → Invites select league `AGSA`, role `Coach`, division `AAA` (Ponytail / 10U), leave Team ID blank before the draft, create and copy the generated invite. The returned URL is `https://green-meadow-08081740f.1.azurestaticapps.net/?inviteId=<generated>&leagueId=AGSA#practice-signup`; sign-in preserves the destination. No invite or email is sent automatically by this workflow.
- Deployment/rollback: GitHub Actions workflow `Azure Static Web Apps CI/CD` deploys `main`; inspect its run and health URL before pilot. If a deployed revision regresses, revert the feature commit in an isolated worktree and fast-forward `main`; redeploy and recheck the application, API and table access. Table names/data are additive; do not delete them as rollback. Restore league data only from an authorized backup through the existing league-backup workflow; do not run restore without explicit authorization.
- Live sign-in/email and Azure monitoring alerts require an authenticated operator session. The Azure CLI token was expired due to inactivity; no authentication or production mutation was attempted. Verify GitHub Actions, production health, sign-in and SendGrid delivery independently before declaring a real pilot. The bundled county workbook and sample roster are examples only.

## Normalization Model

Committed inventory only becomes requestable when it is both:

- `AvailabilityStatus = available`
- `UtilizationStatus = not_used`

Each eligible row is split into 90-minute blocks. Each block is evaluated into one of these states:

- `ready`
  - the imported block is requestable and can be backfilled into `GameSwapSlots`
- `normalized`
  - a matching canonical availability slot already exists with aligned metadata
- `conflict`
  - overlapping or incompatible canonical data already exists and needs admin review
- `blocked`
  - the imported block cannot be normalized yet because of mapping gaps, requestability rules, or existing usage

Normalization writes deterministic slot ids by using `SlotKeyUtil.BuildAvailabilitySlotId(...)`.

## Booking Policies

- `auto_approve`
  - imported group policy allows immediate confirmation
  - requests are approved immediately while the block is still available
- `commissioner_review`
  - block is requestable but requires commissioner approval
  - request remains pending until approved or rejected
- `not_requestable`
  - used, unavailable, or missing enough mapping/policy information to expose safely

Each normalized practice block can be booked exclusively or shared with one named partner team.

## Admin Workflow

### First pass

1. Open `Manage -> Practice Space Admin`.
2. Review imported rows and the normalization calendar/table together.
3. Save division aliases where workbook text does not match canonical division codes.
4. Save team aliases where workbook team text should map to a canonical team.
5. Save booking policy mappings for reusable imported group labels.

### Normalize missing availability

1. Use `Preview Normalize` to inspect the target date range.
2. Filter to `Missing`, `Conflict`, or a specific issue when needed.
3. Use `Normalize Missing` for a range or `Normalize Day` for a single block.
4. Re-check conflicts before exposing that space to coaches.

### Review request queue

1. Filter the request queue by status.
2. Approve or reject pending requests.
3. For move requests, confirm the replacement block before the source request is released.

## Coach Workflow

### Request space

1. Open `Practice`.
2. Filter by day or approval path.
3. Request a normalized block.

Result:

- `Auto-approve` blocks confirm immediately.
- `Commissioner review` blocks become pending.

### Move a request

1. In `My Practice Requests`, choose `Move` on an active request.
2. Select a replacement normalized block.

Result:

- if the target block is `auto_approve`, the move completes immediately
- if the target block needs review, the replacement request stays pending
- the original slot remains active until the move is approved or auto-approved

### Cancel a request

1. Cancel a pending or approved request no longer needed.

Result:

- the normalized block becomes available again if no other active request still holds it
- admin and coach views stay aligned

## Operational Notes

- The admin normalization calendar is the source of truth for imported-vs-canonical drift.
- Conflicts are highlighted, not silently overwritten.
- Requestable coach inventory only comes from normalized or ready practice blocks that are currently available.
- Legacy `/api/practice-requests`, `practice-portal/settings`, and direct slot-claim flows have been removed from the product path.
