# Sports Scheduler API Contract

This document is the single source of truth for UI/API integration.
It lives at `docs/contract.md` in this repo and must be kept current.

## Specialized Behavioral Contracts

Use these alongside this API contract for workflow-critical behavior:

- `docs/SCHEDULING_ENGINE_BEHAVIORAL_CONTRACT.md`
- `docs/SLOT_LIFECYCLE_BEHAVIORAL_CONTRACT.md`
- `docs/PRACTICE_REQUESTS_AND_CLAIMS_BEHAVIORAL_CONTRACT.md`

## Cross-cutting rules

### Auth
- Private `/api/*` calls assume the user is authenticated via Azure Static Web Apps EasyAuth.
- The API may return 401 when the user is not signed in.
- The current product has no public schedule, calendar subscription, or umpire-claim surfaces. The former design in section 8bb is deferred, not a runtime API.

### Base path
- In Azure Static Web Apps, the API is exposed under `/api`. UI calls should use `/api/<route>` unless a different `VITE_API_BASE_URL` is configured.
- Production API traffic is routed through Azure Static Web Apps. Direct Function App access must be blocked or rejected for private endpoints.

### League scoping (non-negotiable)
- Every league-scoped endpoint requires header: x-league-id: <leagueId>
- Backend validates header presence and authorization (membership or global admin where specified).
- UI persists the selected league id under localStorage key `gameswap_leagueId` and attaches it on every league-scoped request.
- Signed-in users with no memberships may retain a requested league for the access workflow; it is not authorization. Accessible `leagueId` deep links take precedence over stored/home selections. Unscoped identity, league discovery, and `/accessrequests/mine` requests do not carry an implicit selected league.
- Sign-in links preserve the current path, query and hash so invite and coach onboarding deep links survive authentication.
- Coaches can reach `#practice` and `#coach-setup` from primary navigation as well as shared links; these are league-member workflows, not public surfaces.
- Coaches reach `#practice-signup` from Practice and the coach dashboard; commissioners can reach it directly from primary navigation. `#draft` remains primary navigation; `draftSeason`/`draftDivision` preserve board context and the browser recalls the last selected context per league. Both are authenticated, header-scoped league workflows.
- Header-scoped private APIs must not accept route or query `leagueId` fallbacks. If a route contains a league id and it differs from `x-league-id`, reject the request.
- Deferred public designs use `publicSlug`, not `x-league-id`; they do not change the current private calendar boundary.

### Canonical data shapes (non-negotiable)
- Division DTOs use `code`, `name`, and `isActive`.
- Membership coach assignment uses nested `team: { division, teamId }`.
- Fields use `FieldName`; `displayName` is the UI-facing composite label when present.
- Practice portal one-off enablement is division-scoped.
- Practice signup stores ranked predicted or historical preferences separately from current practice bookings; it never reserves a slot. Predicted options are weekly 90-minute patterns from active division-scoped practice allocations; the page says they are anticipated from the last two years and final assignments follow county-grid confirmation.
- Drafts are season/division scoped. Commissioners configure teams, explicit editable order and `rules`: `turnSeconds` default 120, `firstRoundSeconds` default 180, `autoRounds` (floor of player pool ÷ teams, capped at 20; manual rounds otherwise), `gradeBalance`, `evaluationGate`, `tierCaps`, `placementRound` default 1, `placementByTier`/`tierRounds` (for example A=1/B=2/C=3), `allowAssistantChild`. Roster imports accept `playerId,name,rank,school,position,grade,evaluated,evaluationRank,tier,unavailableNight,siblingGroup,coachChildOfTeam`; only ID/name required, old files remain valid. `siblingOf` aliases `siblingGroup`. Grade accepts 4/5 (also 4th/5th); unavailable night is one weekday, Mon–Sun, normalized from full names. Evaluation rank is 1–1000, and a provided rank implies evaluation attendance when no explicit flag is present. No parent contact data is accepted/persisted.
- Grade maximum per team is `ceiling(imported grade count / known-grade pool count × configured team roster size)` with zero tolerance; roster size is rounds. Missing grades are unconstrained and excluded from the ratio. Caps are hard on manual/timeout picks and placements; there is no minimum grade quota. Feasibility is checked at start when the pool cannot fit within all team caps. Grade balance and evaluation gate default on; commissioners can configure either per board. Tier caps are per team and optional. The evaluation gate activates when at least one player is evaluated; manual/timeout picks must choose legal evaluated players while any remain for that team. If caps/grade/linked-sibling constraints leave no legal evaluated player for that team, that pick alone may select the next legal non-evaluated player and is audited `evaluation-fallback`. A coach child placement is permitted before the gate but counts against grade and tier caps; one placement total per team (head or assistant), with an auditable reason. It consumes the configured fixed/tier round. Linked siblings join the same team and consume that team's next open slots; invalid sibling/slot/cap/grade combinations are rejected transactionally.
- Coaches privately rank players and select preferred schools/positions, and can pick only for their assigned team on its turn. The board exposes rounds × teams in snake order and highlights current/latest picks; placements, siblings, skips and timeout picks are distinguishable. The server-authoritative clock is persisted per active turn; expiry considers only legal players: (1) highest available player on the coach's priority list; (2) best rank matching any preferred position and school; (3) any preferred position; (4) any preferred school; (5) best rank among all available. Every tier uses evaluation rank when supplied, then roster rank, with unranked after ranked, then ordinal player ID. School/position preferences are unordered, case-insensitive and trimmed. If multiple coaches have preferences for a team, the most recently saved nonempty preference set wins (user ID breaks ties); a coach can still pick manually before expiry and there is no opt-in/whole-draft auto mode.
- Draft commissioners can pause/resume (preserving remaining time), explicitly skip a missed turn, undo the latest chronological selection including linked siblings with a recorded reason (restores a fresh full window for that round), and run a setup-only auditable random order lottery, then edit the order before start. Skipped turns remain visible with commissioner attribution and never select a player. Timeout picks are audited with time/source/reason/tier and `evaluation-fallback` when used; team roster CSV export includes these fields and is commissioner or own-team coach scoped. Coaches see their own roster immediately after picks and after completion.
- Unavailable practice nights are shown to coaches and the commissioner; an assigned or top-ranked practice preference from the same season/division warns when it matches the player's unavailable weekday. Warnings never block selection and no availability/slot data is mutated. Coaches see only their team's practice warning.
- Practice assignment is commissioner-only and explicit; shared/overlapping historical options are conflicted and never mutate current `GameSwapSlots`.
- If public surfaces are later approved, their DTOs must use an allow-list projection only. Never return private table entities directly from public JSON.

### Roles (locked)
League role strings:
- LeagueAdmin: can manage league setup (fields, divisions/templates, teams), update league contact, and perform all scheduler actions. Second only to global admin.
- Coach: can be approved before a team is assigned. A LeagueAdmin can assign (or change) the coach's team later. Coaches can offer slots and accept open game opportunities. Some actions require a team assignment.
- Viewer: read-only if present. Viewer is not an MVP user persona and must either be hidden from MVP UI or strictly prevented from write actions.

Global admin:
- isGlobalAdmin is returned by /me. Global admins can create leagues and can perform any league-scoped admin action.

### MVP scope boundary
MVP user-facing scope is authenticated league admins and coaches. Public schedule/calendar views, external subscription links, registration, payments, parent workflows, public youth/person data, GameChanger sync, and public umpire offering/claims are deferred. The current authenticated umpire assignment workflow is documented separately in `docs/UMPIRE_ASSIGNMENT_BEHAVIORAL_CONTRACT.md`.

### Standard response envelope (non-negotiable)
All JSON endpoints return one of:
- Success: { "data": ... }
- Success with pagination: { "data": { "items": [...], "continuationToken": string, "pageSize": number } }
- Failure: { "error": { "code": string, "message": string, "details"?: any } }

Note: Paginated responses use Azure Table Storage continuation tokens. Include the continuationToken in the next request to fetch the next page.

### Agent lifecycle (repo workflow)
- Close spawned agents when their task is complete.
- Do not leave unused or idle agents attached to the session.
- If agent capacity is exhausted, close finished agents before spawning new ones.

### Error codes (recommended)

**Authentication & Authorization:**
- `UNAUTHENTICATED` (401) - User not signed in
- `FORBIDDEN` (403) - Signed in but insufficient permissions
- ~~`UNAUTHORIZED`~~ (deprecated 2026-04-22 - use FORBIDDEN for 403 errors)

**Resource Errors:**
- `NOT_FOUND` (404) - Generic resource not found
- `FIELD_NOT_FOUND` (404) - Specific field not found
- `FIELD_INACTIVE` (400) - Field exists but is inactive (added 2026-04-22)
- `SLOT_NOT_FOUND` (404) - Specific slot not found
- `TEAM_NOT_FOUND` (404) - Specific team not found
- `DIVISION_NOT_FOUND` (404) - Specific division not found
- `LEAGUE_NOT_FOUND` (404) - Specific league not found

**Conflict Errors:**
- `CONFLICT` (409) - General conflict
- `SLOT_CONFLICT` (409) - Field/time overlap with another slot
- `DOUBLE_BOOKING` (409) - Team has overlapping game at different location
- `LEAD_TIME_VIOLATION` (409) - Reschedule/move too close to game time (added 2026-04-22)
- `RESCHEDULE_CONFLICT_DETECTED` (409) - Proposed reschedule creates conflicts
- `CONCURRENT_MODIFICATION` (409) - Resource modified by another user

**Validation Errors:**
- `BAD_REQUEST` (400) - Invalid request
- `MISSING_REQUIRED_FIELD` (400) - Required field missing
- `INVALID_DATE` (400) - Invalid date format
- `INVALID_TIME_RANGE` (400) - Invalid time range
- `INVALID_FIELD_KEY` (400) - Invalid field identifier
- `COACH_TEAM_REQUIRED` (400) - Coach action requires team assignment
- `COACH_DIVISION_MISMATCH` (400) - Coach not authorized for this division

**Server Errors:**
- `INTERNAL_ERROR` (500) - Internal server error

**Note:** Error messages in 500-level responses are sanitized (no internal exception details exposed).
Complete list: `api/Storage/ErrorCodes.cs` (backend) and `src/lib/constants.js` (frontend).


### Time conventions (locked)
All schedule times are interpreted as **US/Eastern (America/New_York)**. The API stores and returns:
- `gameDate` / `eventDate` as `YYYY-MM-DD`
- `startTime` / `endTime` as `HH:MM` (24-hour)
The API does **not** convert between time zones.
- Games must start and end within the same calendar day (no midnight crossing).

### Lead time policies (locked)
All game reschedule and practice move operations enforce a minimum **72-hour lead time**:

- Game reschedule requests: 72 hours minimum before original game time
- Practice move requests: 72 hours minimum before original practice time
- Error code returned: `LEAD_TIME_VIOLATION` (409 Conflict)
- Rationale: Provides adequate coordination time for both teams and officials
- Updated 2026-04-22: Standardized from mixed 48h/72h policies

This policy is consistently enforced across all reschedule/move operations.

---

## Backend Architecture (authoritative)

### Three-layer architecture
The backend follows a strict three-layer architecture pattern:

**Layer 1: Azure Functions (HTTP endpoints)**
- Handle HTTP requests and responses
- Extract headers, query parameters, and request bodies
- Perform basic request validation (ApiGuards)
- Delegate all business logic to services
- Return standardized responses (ApiResponses)

**Layer 2: Services (business logic)**
- Contain all business logic and authorization rules
- Coordinate between multiple repositories
- Enforce domain constraints and validations
- Return domain objects or DTOs
- Examples: ISlotService, IAvailabilityService, IAuthorizationService

**Layer 3: Repositories (data access)**
- Abstract all Azure Table Storage operations
- Execute queries with filters and pagination
- Map TableEntity to/from domain objects
- Handle storage-specific concerns (OData filters, continuation tokens)
- Examples: ISlotRepository, IFieldRepository, IMembershipRepository

### Dependency injection
All services and repositories are registered in `api/Program.cs` with scoped lifetime:

```csharp
// Register repositories
services.AddScoped<ISlotRepository, SlotRepository>();
services.AddScoped<IFieldRepository, FieldRepository>();
services.AddScoped<IMembershipRepository, MembershipRepository>();

// Register services
services.AddScoped<ISlotService, SlotService>();
services.AddScoped<IAvailabilityService, AvailabilityService>();
services.AddScoped<IAuthorizationService, AuthorizationService>();
```

Functions receive services via constructor injection:

```csharp
public class GetSlots
{
    private readonly ISlotService _slotService;
    private readonly ILogger _log;

    public GetSlots(ISlotService slotService, ILoggerFactory loggerFactory)
    {
        _slotService = slotService;
        _log = loggerFactory.CreateLogger<GetSlots>();
    }

    [Function("GetSlots")]
    public async Task<HttpResponseData> Run([HttpTrigger(...)] HttpRequestData req)
    {
        // Extract context, validate, delegate to service
        var result = await _slotService.QuerySlotsAsync(request, context);
        return ApiResponses.Ok(req, result);
    }
}
```

### Pagination pattern
Repositories use Azure Table Storage continuation tokens for efficient pagination:

```csharp
public interface ISlotRepository
{
    Task<PaginationResult<TableEntity>> QuerySlotsAsync(
        SlotQueryFilter filter,
        string? continuationToken = null);
}

public class PaginationResult<T>
{
    public List<T> Items { get; set; }
    public string? ContinuationToken { get; set; }
    public int PageSize { get; set; }
}
```

### Error handling
Services throw `ApiGuards.HttpError` with structured error codes:

```csharp
if (!await _fieldRepo.FieldExistsAsync(leagueId, parkCode, fieldCode))
    throw new ApiGuards.HttpError(404, ErrorCodes.FIELD_NOT_FOUND,
        $"Field not found: {parkCode}/{fieldCode}");
```

Functions catch and convert to standard error responses:

```csharp
catch (ApiGuards.HttpError ex)
{
    return ApiResponses.FromHttpError(req, ex);
}
```

### Utility classes
**Storage/EntityMappers.cs**: Maps TableEntity to/from domain objects
**Storage/ODataFilterBuilder.cs**: Builds OData filter strings for queries
**Storage/FieldKeyUtil.cs**: Parses and validates field keys
**Storage/PaginationUtil.cs**: Helper for paginated queries
**Storage/ErrorCodes.cs**: Centralized error code constants

---

## Frontend Architecture (authoritative)

### Component composition pattern
Large page components are split into focused sub-components:

**Example: AdminPage.jsx**
- Main component manages state and data fetching (736 lines, reduced from 1,355)
- Sub-components handle UI rendering:
  - AccessRequestsSection.jsx (155 lines)
  - CoachAssignmentsSection.jsx (112 lines)
  - CsvImportSection.jsx (175 lines)
  - GlobalAdminSection.jsx (420 lines with 4 subsections)

**Benefits:**
- Improved readability and maintainability
- Easier testing of individual sections
- Better code organization
- Parallel development of features

### Custom hooks pattern
Extract reusable stateful logic into custom hooks:

**usePagination** - Handles paginated API responses with load-more pattern:
```javascript
export function usePagination(fetchFunction, initialPageSize = 50) {
  const [items, setItems] = useState([]);
  const [continuationToken, setContinuationToken] = useState(null);
  const [loading, setLoading] = useState(false);
  const [hasMore, setHasMore] = useState(false);
  const [error, setError] = useState(null);

  const loadPage = useCallback(async (token = null, append = false) => {
    setLoading(true);
    try {
      const result = await fetchFunction(token, initialPageSize);
      const data = result?.data || result;
      const newItems = data?.items || data || [];
      const nextToken = data?.continuationToken || null;

      setItems(prev => append ? [...prev, ...newItems] : newItems);
      setContinuationToken(nextToken);
      setHasMore(!!nextToken);
    } catch (err) {
      setError(err.message);
    } finally {
      setLoading(false);
    }
  }, [fetchFunction, initialPageSize]);

  const loadMore = useCallback(() => {
    if (continuationToken && !loading) loadPage(continuationToken, true);
  }, [continuationToken, loading, loadPage]);

  return { items, loading, error, hasMore, loadMore, reset, initialLoad };
}
```

**useKeyboardShortcuts** - Application-wide keyboard shortcuts:
```javascript
export function useKeyboardShortcuts(shortcuts) {
  useEffect(() => {
    function handleKeyDown(e) {
      // Skip if user is typing in an input field (unless Ctrl is pressed)
      if (['INPUT', 'TEXTAREA', 'SELECT'].includes(e.target.tagName) && !e.ctrlKey) {
        return;
      }

      // Handle single keys, combinations (Ctrl+K), and sequences (g h)
      for (const [key, handler] of Object.entries(shortcuts)) {
        if (matchesShortcut(e, key)) {
          e.preventDefault();
          handler();
        }
      }
    }

    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [shortcuts]);
}
```

Use domain-specific hooks for repeated admin flows (for example, coach assignment and CSV import flows), and keep fetch/state logic out of large page components.

### Form validation pattern
Validate form inputs with local validators near each feature and keep error messages actionable. Use shared helpers only when the same rule is used in multiple places.

### Keyboard shortcuts
Application-wide shortcuts for common navigation:

| Shortcut | Action |
|----------|--------|
| g h | Go to home |
| g c | Go to calendar |
| g m | Go to manager |
| g a | Go to admin |
| ? | Show shortcuts modal |

Implementation: Include KeyboardShortcutsModal in your layout and register shortcuts with useKeyboardShortcuts.

### Mobile-first design principles
**Touch targets:** All interactive elements must be at least 44px (2.75rem) in height for comfortable touch interaction.

**Responsive breakpoints:**
- Mobile: < 640px
- Tablet: 640px - 1024px
- Desktop: > 1024px

**Accessibility requirements:**
- ARIA labels on all interactive elements
- Skip links for keyboard navigation
- Focus indicators (2px blue ring with 2px offset)
- Sufficient color contrast (WCAG AA minimum)

**Loading states:** Use SkeletonLoader component for content placeholders
**Empty states:** Use EmptyState component with contextual messages
**Error states:** Use ErrorCard component with actionable error messages

### State management
**Local state:** Use useState for component-specific state
**Shared state:** Pass via props or use custom hooks
**Server state:** Use custom hooks (for example `usePagination`) that encapsulate fetch logic

**Avoid:**
- Global state libraries (Redux, Zustand) unless absolutely necessary
- Prop drilling more than 2 levels deep (extract to custom hook instead)

---

## Testing Guidelines

### Frontend tests (Vitest)
All new components and utilities must include test coverage.

**Test infrastructure:**
- Framework: Vitest with jsdom environment
- Component testing: @testing-library/react
- Assertions: @testing-library/jest-dom
- Setup: src/__tests__/setup.js (mocks fetch, localStorage, window)

**Running tests:**
```bash
npm test              # Watch mode
npm run test:coverage # Coverage report
npm run test:ci       # CI mode (no watch)
```

**Test organization:**
- Component tests: `src/__tests__/components/<ComponentName>.test.jsx`
- Hook tests: `src/__tests__/hooks/<hookName>.test.js`
- Utility tests: `src/__tests__/lib/<utilName>.test.js`

**Example component test:**
```javascript
import { describe, it, expect, vi } from 'vitest';
import { render, screen, fireEvent } from '@testing-library/react';
import LeaguePicker from '../../components/LeaguePicker';

describe('LeaguePicker', () => {
  it('calls onChange when selection changes', () => {
    const onChange = vi.fn();
    const leagues = [{ leagueId: 'ARL', leagueName: 'Arlington' }];

    render(<LeaguePicker memberships={leagues} value="" onChange={onChange} />);

    const select = screen.getByRole('combobox');
    fireEvent.change(select, { target: { value: 'ARL' } });

    expect(onChange).toHaveBeenCalledWith('ARL');
  });
});
```

**Coverage target:** 70%+ for new/refactored code

### Backend tests
Integration tests validate end-to-end workflows:
- Use in-memory Azure Storage Emulator (Azurite)
- Test complete workflows (create slot → create request → confirm)
- Verify authorization rules and error handling

---

## Storage tables + keys (authoritative)

Canonical table names (do not introduce new variants):
- GameSwapMemberships
- GameSwapFields
- GameSwapSlots
- GameSwapSlotRequests
- GameSwapAccessRequests
- GameSwapLeagues
- GameSwapDivisions
- GameSwapTeams
- GameSwapUsers
- GameSwapEvents
- GameSwapScheduleRuns
- GameSwapFieldAvailabilityRules
- GameSwapFieldAvailabilityExceptions
- GameSwapFieldAvailabilityAllocations
- GameSwapLeagueInvites
- GameSwapTeamContacts
- GameSwapSeasons
- GameSwapSeasonDivisions
- GameSwapGlobalAdmins
- GameSwapLeagueBackups
- GameSwapUmpireClaims

PartitionKey/RowKey conventions (canonical):
- Leagues: PK = `LEAGUE`, RK = `<leagueId>`
- Memberships: PK = `<userId>`, RK = `<leagueId>`
- Fields: PK = `FIELD|{leagueId}|{parkCode}`, RK = `<fieldCode>` (field display name is `FieldName`; `displayName` is the UI-facing composite label when present)
- Slots: PK = `SLOT|{leagueId}|{division}`, RK = deterministic slot id (SafeKey of offeringTeamId + date + start + end + fieldKey)
- Slot Requests: PK = `SLOTREQ|{leagueId}|{division}|{slotId}`, RK = `<requestId GUID>`
- Access Requests: PK = `ACCESSREQ|{leagueId}`, RK = `<userId>`
- Availability Rules: PK = `AVAILRULE|{leagueId}|{fieldKey}`, RK = `<ruleId>`
- Availability Exceptions: PK = `AVAILRULEEX|{ruleId}`, RK = `<exceptionId>`
- Availability Allocations: PK = `ALLOC|{leagueId}|{scope}|{fieldKeySafe}`, RK = `<allocationId>` (fieldKeySafe replaces `/` with `|`)
- Users: PK = `USER`, RK = `<userId>`
- League Backups: PK = `LEAGUEBACKUP`, RK = `<leagueId>`
- Umpire Claims (1.1): PK = `UMPIRECLAIM|{leagueId}|{division}|{slotId}`, RK = `<claimId>`

League public settings stored on `GameSwapLeagues`:
- `PublicSlug`
- `PublicScheduleEnabled`
- `PublicCalendarEnabled`
- `PublicDisplayName`
- `Timezone`
- `UmpireOrganizationEmail` (1.1)

Legacy compatibility:
- This contract does not promise legacy PK, field-name, route, or DTO fallbacks.
- Current runtime behavior should be implemented against the canonical shapes above.

---

## 1) Onboarding

### GET /me
Returns identity and memberships.

Response
```json
{
  "data": {
    "userId": "<string>",
    "email": "<string>",
    "isGlobalAdmin": false,
    "homeLeagueId": "ARL",
    "memberships": [
      { "leagueId": "ARL", "role": "LeagueAdmin" },
      { "leagueId": "ARL", "role": "Coach" },
      { "leagueId": "ARL", "role": "Coach", "team": { "division": "10U", "teamId": "TIGERS" } },
      { "leagueId": "XYZ", "role": "Viewer" }
    ]
  }
}
```

---

## 1b) Health

### GET /ping
Health check for the API.

Response
```json
{ "data": { "status": "ok" } }
```

---

## 2) Function call reference (authoritative)

This section is the **artifact for automated reviewers** (including Codex) to understand how every HTTP-triggered
function is called. Keep it current any time a route, method, or authorization requirement changes. The table below
is intentionally minimal: it defines how to call each function and where to find the implementation.

**For Codex reviewers:** treat this section as the canonical API call index. Read the table for routes/methods and
the notes for required headers or roles.

### Maintenance rules
- Every HttpTrigger must appear in the table below with its HTTP method(s) and route.
- If an endpoint becomes league-scoped, call out the `x-league-id` requirement in its notes.
- When refactoring or adding functions, update this table and the matching UI repo copy.

### Endpoint index

| Method | Route | File | Notes |
| --- | --- | --- | --- |
| GET | /ping | `Functions/Ping.cs` | Health check. |
| GET | /me | `Functions/GetMe.cs` | Authenticated identity and memberships. |
| GET | /leagues | `Functions/LeaguesFunctions.cs` | List leagues for current user. |
| GET | /league | `Functions/LeaguesFunctions.cs` | Get current league details (requires `x-league-id`). |
| PATCH | /league | `Functions/LeaguesFunctions.cs` | Update current league (requires `x-league-id`, LeagueAdmin). |
| GET | /league/settings | `Functions/LeaguesFunctions.cs` | Get current league settings (requires `x-league-id`, LeagueAdmin). |
| PATCH | /league/settings | `Functions/LeaguesFunctions.cs` | Update current league settings (requires `x-league-id`, LeagueAdmin). |
| GET | /league/backup | `Functions/LeagueBackupFunctions.cs` | Get backup summary (requires `x-league-id`, LeagueAdmin). |
| POST | /league/backup | `Functions/LeagueBackupFunctions.cs` | Save/overwrite league backup (requires `x-league-id`, LeagueAdmin). |
| POST | /league/backup/restore | `Functions/LeagueBackupFunctions.cs` | Restore fields/divisions/season from backup (requires `x-league-id`, LeagueAdmin). |
| GET | /global/leagues | `Functions/LeaguesFunctions.cs` | Global admin list of leagues. |
| POST | /global/leagues | `Functions/LeaguesFunctions.cs` | Global admin create league. |
| PATCH | /league/season | `Functions/LeaguesFunctions.cs` | League/global admin update season settings (header-scoped). |
| PATCH | /global/leagues/{leagueId}/season | `Functions/LeaguesFunctions.cs` | Global admin update season settings. |
| DELETE | /global/leagues/{leagueId} | `Functions/LeaguesFunctions.cs` | Global admin delete league (data wipe). |
| GET | /globaladmins | `Functions/GlobalAdminsFunctions.cs` | Global admin list. |
| POST | /globaladmins | `Functions/GlobalAdminsFunctions.cs` | Add global admin. |
| DELETE | /globaladmins/{userId} | `Functions/GlobalAdminsFunctions.cs` | Remove global admin. |
| POST | /admin/wipe | `Functions/AdminWipe.cs` | Global admin wipe for league-scoped tables (requires `x-league-id`). |
| POST | /admin/season-reset | `Functions/SeasonReset.cs` | LeagueAdmin/global cleanup of fields + game/practice data + availability setup for selected league (requires `x-league-id`). |
| GET | /storage/health | `Functions/StorageHealth.cs` | Global admin storage connectivity check. |
| POST | /accessrequests | `Functions/AccessRequestsFunctions.cs` | Create access request. |
| GET | /accessrequests/mine | `Functions/AccessRequestsFunctions.cs` | Current user's access requests. |
| GET | /accessrequests | `Functions/AccessRequestsFunctions.cs` | League access requests (requires `x-league-id`, LeagueAdmin). Global admins can use `all=true` to list across leagues. |
| PATCH | /accessrequests/{userId}/approve | `Functions/AccessRequestsFunctions.cs` | Approve access request (requires `x-league-id`, LeagueAdmin). |
| PATCH | /accessrequests/{userId}/deny | `Functions/AccessRequestsFunctions.cs` | Deny access request (requires `x-league-id`, LeagueAdmin). |
| POST | /admin/invites | `Functions/LeagueInvitesFunctions.cs` | Create invite (requires `x-league-id`, LeagueAdmin). |
| GET | /users | `Functions/AdminUsersFunctions.cs` | Global admin list users. |
| POST | /users | `Functions/AdminUsersFunctions.cs` | Global admin upsert user profile + home role. |
| POST | /invites/accept | `Functions/LeagueInvitesFunctions.cs` | Accept invite. |
| POST | /share-links/shorten | `Functions/ShareLinksFunctions.cs` | Bitly short links for coach onboarding links only (requires `x-league-id`, LeagueAdmin). See section 4d. |
| GET | /memberships | `Functions/MembershipsFunctions.cs` | List memberships (requires `x-league-id`, LeagueAdmin). Global admins can use `all=true` to list across leagues. |
| PATCH | /memberships/{userId} | `Functions/MembershipsFunctions.cs` | Update membership (requires `x-league-id`, LeagueAdmin). |
| GET | /divisions | `Functions/DivisionsFunctions.cs` | List divisions (requires `x-league-id`). |
| POST | /divisions | `Functions/DivisionsFunctions.cs` | Create division (requires `x-league-id`, LeagueAdmin). |
| PATCH | /divisions/{code} | `Functions/DivisionsFunctions.cs` | Update division (requires `x-league-id`, LeagueAdmin). |
| GET | /divisions/{code}/season | `Functions/DivisionsFunctions.cs` | Get division season overrides (requires `x-league-id`, LeagueAdmin). |
| PATCH | /divisions/{code}/season | `Functions/DivisionsFunctions.cs` | Update division season overrides (requires `x-league-id`, LeagueAdmin). |
| GET | /divisions/templates | `Functions/DivisionsFunctions.cs` | List division templates (requires `x-league-id`). |
| PATCH | /divisions/templates | `Functions/DivisionsFunctions.cs` | Update division templates (requires `x-league-id`, LeagueAdmin). |
| GET | /teams | `Functions/TeamsFunctions.cs` | List teams (requires `x-league-id`). |
| POST | /teams | `Functions/TeamsFunctions.cs` | Create team (requires `x-league-id`, LeagueAdmin). |
| PATCH | /teams/{division}/{teamId} | `Functions/TeamsFunctions.cs` | Update team (requires `x-league-id`, LeagueAdmin). |
| DELETE | /teams/{division}/{teamId} | `Functions/TeamsFunctions.cs` | Delete team (requires `x-league-id`, LeagueAdmin). |
| GET | /fields | `Functions/FieldsFunctions.cs` | List fields (requires `x-league-id`). |
| POST | /fields | `Functions/FieldsFunctions.cs` | Create field (requires `x-league-id`, LeagueAdmin). |
| PATCH | /fields/{parkCode}/{fieldCode} | `Functions/FieldsFunctions.cs` | Update field address details (requires `x-league-id`, LeagueAdmin). |
| DELETE | /fields/{parkCode}/{fieldCode} | `Functions/FieldsFunctions.cs` | Delete field (requires `x-league-id`, LeagueAdmin). |
| POST | /import/fields | `Functions/ImportFields.cs` | CSV field import (requires `x-league-id`, LeagueAdmin). |
| POST | /import/teams | `Functions/ImportTeams.cs` | CSV teams import (requires `x-league-id`, LeagueAdmin). |
| POST | /import/slots | `Functions/ImportSlots.cs` | CSV slot import (requires `x-league-id`, LeagueAdmin). |
| POST | /import/availability-slots | `Functions/ImportAvailabilitySlots.cs` | CSV availability slot import (requires `x-league-id`, LeagueAdmin). |
| POST | /import/availability-allocations | `Functions/AvailabilityAllocationsFunctions.cs` | CSV availability allocation import (requires `x-league-id`, LeagueAdmin). |
| GET | /slots | `Functions/GetSlots.cs` | List slots (requires `x-league-id`). |
| POST | /slots | `Functions/CreateSlot.cs` | Create slot (requires `x-league-id`, Coach or LeagueAdmin). |
| PATCH | /slots/{division}/{slotId}/cancel | `Functions/CancelSlot.cs` | Cancel slot (requires `x-league-id`, LeagueAdmin). |
| GET | /slots/{division}/{slotId}/requests | `Functions/GetSlotRequests.cs` | List requests for slot (requires `x-league-id`). |
| POST | /slots/{division}/{slotId}/requests | `Functions/CreateSlotRequest.cs` | Request slot (requires `x-league-id`, Coach). |
| GET | /availability/allocations | `Functions/AvailabilityAllocationsFunctions.cs` | List availability allocations (requires `x-league-id`, LeagueAdmin). |
| POST | /availability/allocations/clear | `Functions/AvailabilityAllocationsFunctions.cs` | Clear allocations (requires `x-league-id`, LeagueAdmin). |
| POST | /availability/allocations/slots/preview | `Functions/AvailabilityAllocationSlotsFunctions.cs` | Preview slots generated from allocations (requires `x-league-id`, LeagueAdmin). |
| POST | /availability/allocations/slots/apply | `Functions/AvailabilityAllocationSlotsFunctions.cs` | Generate slots from allocations (requires `x-league-id`, LeagueAdmin). |
| GET | /availability/rules | `Functions/AvailabilityFunctions.cs` | List availability rules for a field (requires `x-league-id`, LeagueAdmin). |
| POST | /availability/rules | `Functions/AvailabilityFunctions.cs` | Create availability rule (requires `x-league-id`, LeagueAdmin). |
| PATCH | /availability/rules/{ruleId} | `Functions/AvailabilityFunctions.cs` | Update availability rule (requires `x-league-id`, LeagueAdmin). |
| PATCH | /availability/rules/{ruleId}/deactivate | `Functions/AvailabilityFunctions.cs` | Deactivate availability rule (requires `x-league-id`, LeagueAdmin). |
| GET | /availability/rules/{ruleId}/exceptions | `Functions/AvailabilityFunctions.cs` | List availability exceptions for a rule (requires `x-league-id`, LeagueAdmin). |
| POST | /availability/rules/{ruleId}/exceptions | `Functions/AvailabilityFunctions.cs` | Create availability exception (requires `x-league-id`, LeagueAdmin). |
| PATCH | /availability/rules/{ruleId}/exceptions/{exceptionId} | `Functions/AvailabilityFunctions.cs` | Update availability exception (requires `x-league-id`, LeagueAdmin). |
| DELETE | /availability/rules/{ruleId}/exceptions/{exceptionId} | `Functions/AvailabilityFunctions.cs` | Delete availability exception (requires `x-league-id`, LeagueAdmin). |
| GET | /availability/preview | `Functions/AvailabilityFunctions.cs` | Preview availability slots (requires `x-league-id`, LeagueAdmin). |
| POST | /schedule/wizard/preview | `Functions/ScheduleWizardFunctions.cs` | Preview wizard-built season schedule (requires `x-league-id`, LeagueAdmin). |
| POST | /schedule/wizard/apply | `Functions/ScheduleWizardFunctions.cs` | Apply wizard-built season schedule (requires `x-league-id`, LeagueAdmin). |
| POST | /schedule/slots/preview | `Functions/SlotGenerationFunctions.cs` | Preview generated availability slots (requires `x-league-id`, LeagueAdmin). |
| POST | /schedule/slots/apply | `Functions/SlotGenerationFunctions.cs` | Generate availability slots (requires `x-league-id`, LeagueAdmin). |
| POST | /availability-slots/clear | `Functions/ClearAvailabilitySlots.cs` | Delete availability slots for a division/date range (requires `x-league-id`, LeagueAdmin). |
| GET | /calendar/ics | `Functions/CalendarFeed.cs` | Authenticated calendar ICS feed (requires `x-league-id`). |
| GET | /events | `Functions/GetEvents.cs` | List events (requires `x-league-id`). |
| POST | /events | `Functions/CreateEvent.cs` | Create event (requires `x-league-id`, LeagueAdmin). |
| PATCH | /events/{eventId} | `Functions/PatchEvent.cs` | Update event (requires `x-league-id`, LeagueAdmin). |
| DELETE | /events/{eventId} | `Functions/DeleteEvent.cs` | Delete event (requires `x-league-id`, LeagueAdmin). |

---

## 3) Leagues

### GET /leagues
List of active leagues available to the signed-in user before membership selection.

Response
```json
{ "data": [ { "leagueId": "ARL", "name": "Arlington", "timezone": "America/New_York", "status": "Active" } ] }
```

### GET /league (league-scoped)
Header: x-league-id

Response
```json
{
  "data": {
    "leagueId": "ARL",
    "name": "Arlington",
    "timezone": "America/New_York",
    "status": "Active",
    "contact": { "name": "...", "email": "...", "phone": "..." },
    "season": {
      "springStart": "2026-03-01",
      "springEnd": "2026-06-30",
      "fallStart": "2026-08-15",
      "fallEnd": "2026-11-01",
      "gameLengthMinutes": 120,
      "blackouts": [
        { "startDate": "2026-04-06", "endDate": "2026-04-12", "label": "Spring Break" }
      ]
    }
  }
}
```

### PATCH /league (league-scoped)
Requires: LeagueAdmin or global admin.

Body
```json
{ "name": "Arlington", "timezone": "America/New_York", "contact": { "name": "...", "email": "...", "phone": "..." }, "status": "Active" }
```

Response
```json
{ "data": { "leagueId": "ARL", "name": "Arlington", "timezone": "America/New_York", "status": "Active", "contact": { "name": "...", "email": "...", "phone": "..." } } }
```

### GET /league/settings (league-scoped)
Requires: LeagueAdmin or global admin.

Returns league-level public schedule/calendar settings and 1.1 umpire contact configuration.

Response
```json
{
  "data": {
    "leagueId": "ARL",
    "publicSlug": "arlington-spring-2026",
    "publicScheduleEnabled": true,
    "publicCalendarEnabled": true,
    "publicDisplayName": "Arlington Girls Softball",
    "timezone": "America/New_York",
    "umpireOrganizationEmail": "assignor@example.org"
  }
}
```

### PATCH /league/settings (league-scoped)
Requires: LeagueAdmin or global admin.

Body
```json
{
  "publicSlug": "arlington-spring-2026",
  "publicScheduleEnabled": true,
  "publicCalendarEnabled": true,
  "publicDisplayName": "Arlington Girls Softball",
  "timezone": "America/New_York",
  "umpireOrganizationEmail": "assignor@example.org"
}
```

Rules
- `publicSlug` must be unique across active leagues and safe for URLs.
- `publicScheduleEnabled=false` means public schedule endpoints must not return schedule data.
- `publicCalendarEnabled=false` means the public ICS endpoint must not return schedule data.
- `timezone` controls public display and ICS timezone behavior.
- `umpireOrganizationEmail` is stored for 1.1 and does not make umpire workflows MVP scope.

Response: same shape as `GET /league/settings`.

### League backup (league-scoped)
Backups capture fields, divisions, and league season settings for restore.

### GET /league/backup
Requires: LeagueAdmin or global admin.

Query (optional):
- `includeSnapshot` = `1` or `true` to include the full snapshot JSON.

Response
```json
{
  "data": {
    "exists": true,
    "backup": {
      "leagueId": "ARL",
      "savedUtc": "2026-02-01T12:00:00.0000000Z",
      "savedBy": "admin@example.com",
      "fieldsCount": 12,
      "divisionsCount": 6,
      "season": {
        "springStart": "2026-03-01",
        "springEnd": "2026-06-30",
        "fallStart": "2026-08-15",
        "fallEnd": "2026-11-01",
        "gameLengthMinutes": 120,
        "blackouts": []
      }
    }
  }
}
```

### POST /league/backup
Requires: LeagueAdmin or global admin.

Notes
- Overwrites the previous backup for the league (one backup per league).

### POST /league/backup/restore
Requires: LeagueAdmin or global admin.

Notes
- Overwrites fields, divisions, and league season settings with the saved snapshot.
- Does not modify slots, events, teams, or access requests.

Response
```json
{
  "data": {
    "restored": true,
    "fieldsRestored": 12,
    "divisionsRestored": 6
  }
}
```

### Global Admin: GET /global/leagues
Requires: global admin.

### Global Admin: POST /global/leagues
Requires: global admin.

Body
```json
{ "leagueId": "ARL", "name": "Arlington", "timezone": "America/New_York" }
```

### Global Admin: PATCH /global/leagues/{leagueId}/season
Requires: global admin.

Body
```json
{
  "season": {
    "springStart": "2026-03-01",
    "springEnd": "2026-06-30",
    "fallStart": "2026-08-15",
    "fallEnd": "2026-11-01",
    "gameLengthMinutes": 120,
    "blackouts": [
      { "startDate": "2026-04-06", "endDate": "2026-04-12", "label": "Spring Break" }
    ]
  }
}
```

### Admin: POST /admin/wipe (league-scoped)
Requires: global admin.
Header: `x-league-id`

Body
```json
{ "tables": ["fields", "slots", "slotrequests"], "confirm": "WIPE" }
```

Notes
- `tables` is optional; when omitted, defaults to all supported league tables.
- Supported table keys: `accessrequests`, `divisions`, `events`, `fields`, `invites`, `memberships`, `slotrequests`, `slots`, `teams`.

### Admin: POST /admin/season-reset (league-scoped)
Requires: LeagueAdmin or global admin.
Header: `x-league-id`

Body
```json
{ "confirm": "RESET SEASON" }
```

Notes
- Deletes season/test artifacts for the selected league:
  - fields
  - slots (games/practices/availability)
  - slot requests
  - events
  - availability allocations
  - availability rules + rule index rows
  - availability rule exceptions (for deleted rules)
  - schedule runs
- Does **not** delete memberships, teams, divisions, or league profile metadata.
- Returns per-category delete counts and may include an `errors` array when one or more categories fail to reset.

## 3b) Global admins (admin)

### Admin: GET /globaladmins
Requires: global admin.

Response
```json
{ "data": [ { "userId": "...", "email": "admin@example.com" } ] }
```

### Admin: POST /globaladmins
Requires: global admin.

Body
```json
{ "userId": "<string>" }
```

Response
```json
{ "data": { "userId": "...", "email": "admin@example.com" } }
```

### Admin: DELETE /globaladmins/{userId}
Requires: global admin.

Response
```json
{ "data": { "userId": "...", "removed": true } }
```

### Admin: GET /users
Requires: global admin.
Query: `search` (optional; matches userId, email, homeLeagueId)

Response
```json
{
  "data": [
    {
      "userId": "aad|...",
      "email": "admin@example.com",
      "homeLeagueId": "ARL",
      "homeLeagueRole": "LeagueAdmin",
      "updatedUtc": "2026-01-05T12:00:00Z"
    }
  ]
}
```

### Admin: POST /users
Requires: global admin.

Body
```json
{
  "userId": "aad|...",
  "email": "admin@example.com",
  "homeLeagueId": "ARL",
  "role": "LeagueAdmin"
}
```

Notes
- `role` is applied to the `homeLeagueId` membership.

---

## 4) Access

### POST /accessrequests (league-scoped)
Header: x-league-id
Creates an access request for the selected league. Callers may not be members yet.

Body
```json
{ "requestedRole": "Coach", "notes": "I coach the Tigers" }
```

Response
```json
{ "data": { "leagueId": "ARL", "userId": "...", "email": "...", "requestedRole": "Coach", "status": "Pending", "notes": "..." } }
```

### GET /accessrequests/mine
Returns the caller's access requests across leagues.
This is unscoped; do not implicitly attach the selected league. The access screen can refresh `/me` after approval to enter the newly accessible league without reloading.

Response
```json
{ "data": [ { "leagueId": "ARL", "requestedRole": "Coach", "status": "Pending", "notes": "..." } ] }
```

### Admin: GET /accessrequests (league-scoped)
Header: x-league-id
Requires: LeagueAdmin or global admin.
Query (optional):
- `status` - Filter by status (default: Pending)
- `continuationToken` - Pagination token from previous response
- `pageSize` - Number of items per page (default: 50)

Global admin: list across all leagues
Query: `all=true` (requires global admin; ignores league header scope)

Response supports pagination for large result sets. See standard pagination format in "Standard response envelope" section.

### Admin: PATCH /accessrequests/{userId}/approve (league-scoped)
Header: x-league-id
Requires: LeagueAdmin or global admin.

Body (optional overrides)
```json
{ "role": "Coach", "team": { "division": "10U", "teamId": "TIGERS" } }
```

Response
```json
{ "data": { "leagueId": "ARL", "userId": "...", "status": "Approved" } }
```

### Admin: PATCH /accessrequests/{userId}/deny (league-scoped)
Header: x-league-id
Requires: LeagueAdmin or global admin.

Body
```json
{ "reason": "Not a coach" }
```

---

## 4b) Invites (admin)

### Admin: POST /admin/invites (league-scoped)
Header: x-league-id
Requires: LeagueAdmin or global admin.

Body
```json
{
  "inviteEmail": "coach@example.com",
  "role": "Coach",
  "team": { "division": "10U", "teamId": "TIGERS" },
  "expiresHours": 168
}
```

Response
```json
{
  "data": {
    "inviteId": "...",
    "inviteEmail": "coach@example.com",
    "role": "Coach",
    "status": "Sent",
    "team": { "division": "10U", "teamId": "TIGERS" },
    "acceptUrl": "https://<app>/?inviteId=...&leagueId=ARL#practice-signup"
  }
}
```

### POST /invites/accept
Header: x-league-id
Accepts an invite using the invite id from the magic link and the league scope from the request header.
Requires a signed-in identity. Acceptance is idempotent for the same user; retrying does not consume the invite again and still ensures membership exists. The UI retains the invite destination hash after acceptance, and copied invite links use the current application origin. Coach invites land on `#practice-signup`; `team` may contain only `division` so coaches can submit before a team is assigned.

Body
```json
{ "inviteId": "<string>" }
```

Response
```json
{ "data": { "leagueId": "ARL", "status": "Accepted" } }
```

Invite `acceptUrl` values are never sent to a link shortener: `inviteId` acts as a bearer token, so invite links stay canonical.

---

## 4d) Share links (admin)

### POST /share-links/shorten (league-scoped)
Header: x-league-id
Requires: LeagueAdmin or global admin.

Creates Bitly short links for coach onboarding links on demand. Only URLs shaped exactly `https://<app host>/?leagueId=<x-league-id>&teamId=<team>#coach-setup` are accepted (loopback `http` is allowed for local dev; extra hosts via `GAMESWAP_SHARE_LINK_HOSTS`). Any other URL, including invite links or URLs with extra query parameters, fails the whole request with `400 INVALID_INPUT` and nothing is sent to Bitly. At most 500 URLs per request; duplicates are collapsed.

Body
```json
{ "urls": ["https://<app>/?leagueId=ARL&teamId=TIGERS#coach-setup"] }
```

Response
```json
{
  "data": {
    "configured": true,
    "provider": "bitly",
    "items": [
      { "url": "https://<app>/?leagueId=ARL&teamId=TIGERS#coach-setup", "shortUrl": "https://bit.ly/abc123", "shortened": true, "reason": null }
    ]
  }
}
```

- `configured: false` (no `BITLY_ACCESS_TOKEN`): every item has `shortened: false`, `shortUrl: null`, `reason: "BITLY_NOT_CONFIGURED"`; clients keep the full URL.
- Per-link Bitly failure: that item has `shortened: false`, `reason: "BITLY_UNAVAILABLE"`; clients keep the full URL and tell the admin.
- Configuration and exclusions: `docs/coach-onboarding.md#bitly-short-links`.

---

## 4c) Memberships (admin)

### Admin: GET /memberships (league-scoped)
Header: x-league-id
Requires: LeagueAdmin or global admin.

Response
```json
{
  "data": [
    { "userId": "...", "email": "...", "role": "LeagueAdmin" },
    { "userId": "...", "email": "...", "role": "Coach" },
    { "userId": "...", "email": "...", "role": "Coach", "team": { "division": "10U", "teamId": "TIGERS" } },
    { "userId": "...", "email": "...", "role": "Viewer" }
  ]
}
```

### Admin: GET /memberships?all=true
Requires: global admin.
Query (optional):
- `search` - Filter by userId, email, or leagueId
- `leagueId` - Filter by specific league
- `role` - Filter by role (LeagueAdmin, Coach, Viewer)
- `continuationToken` - Pagination token from previous response
- `pageSize` - Number of items per page (default: 50)

Response (paginated when large result sets)
```json
{
  "data": {
    "items": [
      { "userId": "...", "email": "...", "leagueId": "ARL", "role": "LeagueAdmin" },
      { "userId": "...", "email": "...", "leagueId": "ARL", "role": "Coach", "team": { "division": "10U", "teamId": "TIGERS" } }
    ],
    "continuationToken": "xyz789...",
    "pageSize": 50
  }
}
```

Note: For small result sets (< pageSize), response may return simple array format for backward compatibility.

### Admin: PATCH /memberships/{userId} (league-scoped)
Header: x-league-id
Requires: LeagueAdmin or global admin.
Assigns (or clears) a coach's team assignment. This does not change the user's role.

Body
```json
{ "team": { "division": "10U", "teamId": "TIGERS" } }
```

Clear assignment
```json
{ "team": null }
```

Response
```json
{ "data": { "userId": "...", "role": "Coach", "team": { "division": "10U", "teamId": "TIGERS" } } }
```

Notes
- Some coach actions (e.g., requesting a swap) require a team assignment. When missing, the API returns 400 with error code COACH_TEAM_REQUIRED.

## 5) Divisions

### GET /divisions (league-scoped)
Header: x-league-id
Requires: member (any role).

Response items use:
- `code`
- `name`
- `isActive`

### POST /divisions (league-scoped)
Requires: LeagueAdmin or global admin.

### PATCH /divisions/{code} (league-scoped)
Requires: LeagueAdmin or global admin.

### GET /divisions/{code}/season (league-scoped)
Requires: LeagueAdmin or global admin.

Response
```json
{
  "data": {
    "season": {
      "springStart": "2026-03-01",
      "springEnd": "2026-06-30",
      "fallStart": "2026-08-15",
      "fallEnd": "2026-11-01",
      "gameLengthMinutes": 120,
      "blackouts": []
    }
  }
}
```

### PATCH /divisions/{code}/season (league-scoped)
Requires: LeagueAdmin or global admin.

Body
```json
{
  "season": {
    "springStart": "2026-03-01",
    "springEnd": "2026-06-30",
    "fallStart": "2026-08-15",
    "fallEnd": "2026-11-01",
    "gameLengthMinutes": 120,
    "blackouts": []
  }
}
```

### GET /divisions/templates (league-scoped)
Returns the division template catalog for this league.

### PATCH /divisions/templates (league-scoped)
Requires: LeagueAdmin or global admin.
Sets the league's division template catalog.

---

## 6) Fields

Fields are league-scoped via `x-league-id` and are referenced by a stable `fieldKey` (provided by admins via CSV import).

Field status strings
- Active
- Inactive

### GET /fields (league-scoped)
Requires: member (Viewer allowed).

Query:
- `activeOnly` (optional, default true)

Response
```json
{
  "data": [
    {
      "fieldKey": "gunston/turf",
      "parkName": "Gunston Park",
      "fieldName": "Turf",
      "displayName": "Gunston Park > Turf",
      "address": "",
      "city": "",
      "state": "",
      "notes": "",
      "status": "Active"
    }
  ]
}
```

Notes
- `displayName` defaults to `"{ParkName} > {FieldName}"` when not supplied.

### POST /fields (league-scoped)
Requires: LeagueAdmin or global admin.

Body
```json
{
  "fieldKey": "gunston/turf",
  "parkName": "Gunston Park",
  "fieldName": "Turf",
  "displayName": "Gunston Park > Turf",
  "address": "",
  "city": "",
  "state": "",
  "notes": "",
  "status": "Active"
}
```

### PATCH /fields/{parkCode}/{fieldCode} (league-scoped)
Requires: LeagueAdmin or global admin.

### DELETE /fields/{parkCode}/{fieldCode} (league-scoped)
Requires: LeagueAdmin or global admin.

### POST /import/fields (league-scoped)
Requires: LeagueAdmin or global admin.

Body: raw CSV (`Content-Type: text/csv`)

Required columns:
- `fieldKey` (unique within league; format `parkCode/fieldCode`)
- `parkName`
- `fieldName`

Optional columns:
- `division` (advisory default division allocation for the field, e.g. `10U`)
- `displayName`
- `address`
- `city`
- `state`
- `notes`
- `status` (`Active` or `Inactive`)

Import behavior:
- Upserts by `fieldKey`.
- `status=Inactive` deactivates the field (it will not appear in slot creation pickers when `activeOnly=true`).
- Response may include `warnings` for duplicate parkName+fieldName matches (the importer will reuse the existing fieldKey).

### POST /import/teams (league-scoped)
Requires: LeagueAdmin or global admin.

Body: raw CSV (`Content-Type: text/csv`)

Required columns:
- `division`
- `teamId`
- `name`

Optional columns:
- `coachName`
- `coachEmail`
- `coachPhone`

Import behavior:
- Upserts by `division + teamId`.
- Coach contact fields populate the team’s primary contact info.

### PATCH /fields/{parkCode}/{fieldCode} (league-scoped)
Requires: LeagueAdmin or global admin.

Body (any subset)
```json
{ "address": "2701 S Lang St", "city": "Arlington", "state": "VA", "notes": "Gate code 1234" }
```

---

## 7) Teams

Teams are identified by league (header) + division + teamId.

### GET /teams (league-scoped)
Query: division (optional)
Requires: member (any role).

### POST /teams (league-scoped)
Requires: LeagueAdmin or global admin.

Body
```json
{ "division": "10U", "teamId": "TIGERS", "name": "Tigers", "primaryContact": { "name": "...", "email": "...", "phone": "..." } }
```

### PATCH /teams/{division}/{teamId} (league-scoped)
Requires: LeagueAdmin or global admin.

### DELETE /teams/{division}/{teamId} (league-scoped)
Requires: LeagueAdmin or global admin.

---

## 8) Slots

Slots are **open game offers/requests** placed on the calendar by a coach (or LeagueAdmin). Another coach can see an open slot and **accept** it (via `POST /slots/{division}/{slotId}/requests`). Acceptance immediately confirms the slot (scheduled on the calendar).

Slot status strings
- Open
- Confirmed (accepted + scheduled)
- Cancelled

Game type strings
- Swap (offer)
- Request

Availability slots
- `isAvailability=true` denotes raw field availability generated by admins.
- Availability slots are not shown to coaches and cannot be accepted until scheduled.

### POST /import/slots (league-scoped)
Requires: LeagueAdmin or global admin.

Body: raw CSV (`Content-Type: text/csv`)

Required columns:
- `division`
- `offeringTeamId`
- `gameDate` (YYYY-MM-DD)
- `startTime` (HH:MM)
- `endTime` (HH:MM)
- `fieldKey` (format `parkCode/fieldCode`)

Optional columns:
- `notes`
- `offeringEmail`
- `gameType`
- `status`

Import behavior:
- Creates slots for the specified league and division.
- `fieldKey` must match an imported field.
- Response may include `warnings` for skipped rows that overlap existing field/time slots or duplicates in the CSV.

### POST /import/availability-slots (league-scoped)
Requires: LeagueAdmin or global admin.

Body: raw CSV (`Content-Type: text/csv`)

Required columns:
- `division`
- `gameDate` (YYYY-MM-DD)
- `startTime` (HH:MM)
- `endTime` (HH:MM)
- `fieldKey` (format `parkCode/fieldCode`)

Optional columns:
- `notes`

Import behavior:
- Creates availability slots (`IsAvailability=true`, `Status=Open`) for the specified league/division.
- `fieldKey` must match an imported field.
- Response may include `warnings` for skipped rows that overlap existing field/time slots or duplicates in the CSV.

### POST /availability-slots/clear (league-scoped)
Requires: LeagueAdmin or global admin.

Body
```json
{
  "division": "10U",
  "dateFrom": "2026-03-01",
  "dateTo": "2026-06-30",
  "fieldKey": "gunston/turf"
}
```

Notes
- `fieldKey` is optional; when omitted, clears all availability for the division/date range.
- Only availability slots with Status=Open are deleted.

### GET /slots (league-scoped)
Query (all optional):
- `division` - Filter by division code
- `status` - Comma-separated list (e.g., "Open,Confirmed")
- `dateFrom` - Start date filter (YYYY-MM-DD)
- `dateTo` - End date filter (YYYY-MM-DD)
- `continuationToken` - Pagination token from previous response
- `pageSize` - Number of items per page (default: 50, max: 100)

Requires: member (Viewer allowed).

Visibility:
- Confirmed slots are visible to all league members (including Viewer).

Default behavior:
- If `status` is omitted, the API returns **Open + Confirmed** slots.
- To see cancelled slots, pass `status=Cancelled`.

Response
```json
{
  "data": {
    "items": [
      {
        "slotId": "slot_123",
        "leagueId": "ARL",
        "division": "10U",
        "offeringTeamId": "TIGERS",
        "confirmedTeamId": "",
        "homeTeamId": "TIGERS",
        "awayTeamId": "",
        "isExternalOffer": false,
        "isAvailability": false,
        "gameDate": "2026-04-10",
        "startTime": "18:00",
        "endTime": "20:00",
        "parkName": "Gunston",
        "fieldName": "Turf",
        "displayName": "Gunston > Turf",
        "fieldKey": "gunston/turf",
        "gameType": "Swap",
        "status": "Open",
        "notes": "Open game offer"
      }
    ],
    "continuationToken": "abc123...",
    "pageSize": 50
  }
}
```

To fetch the next page, include the continuationToken in the next request:
```
GET /slots?division=10U&continuationToken=abc123...&pageSize=50
```

### POST /slots (league-scoped)
Requires: Coach or LeagueAdmin (not Viewer).

Body
```json
{
  "division": "10U",
  "offeringTeamId": "TIGERS",
  "gameDate": "2026-04-10",
  "startTime": "18:00",
  "endTime": "20:00",
  "fieldKey": "gunston/turf",
  "notes": "Open game offer",
  "gameType": "Swap",
  "offeringEmail": "coach@example.com"
}
```

Rules
- If caller role is `Coach`, the API enforces `offeringTeamId` and `division` must exactly match the coach's assigned team.
  - If the coach has no team assignment: 400 `COACH_TEAM_REQUIRED`.
  - If team/division do not match: 403 `FORBIDDEN` or 409 `DIVISION_MISMATCH`.
- `gameDate`, `startTime`, and `endTime` are interpreted as US/Eastern and must be valid (`HH:MM`, start < end).
- `fieldKey` must reference an imported field (`parkCode/fieldCode`). The server normalizes `parkName`, `fieldName`, and `displayName` from that record.
- LeagueAdmins (and global admins) may create slots for any team.


### POST /slots/{division}/{slotId}/requests (league-scoped)
Creates a request to take an open slot (this is what the UI calls "Accept").

Requires: Coach or LeagueAdmin (not Viewer).  
Rules
- Requesting coach must have a team assignment (otherwise 400 `COACH_TEAM_REQUIRED`).
- League admins/global admins may pass `requestingTeamId` (and optional `requestingDivision`) to accept on behalf of a team.
- **Division validation:** requesting team division must exactly match `{division}`.
- Cannot request your own slot.
- Slot must be `Open`.
- Slots with `awayTeamId` assigned and `isExternalOffer=false` are reserved for league scheduling and cannot be accepted.

Body
```json
{ "notes": "We can play!", "requestingTeamId": "EAGLES", "requestingDivision": "10U" }
```

Response
```json
{
  "data": {
    "requestId": "req_123",
    "requestingTeamId": "EAGLES",
    "status": "Approved",
    "requestedUtc": "2026-03-01T12:00:00Z",
    "slotStatus": "Confirmed",
    "confirmedTeamId": "EAGLES"
  }
}
```

### GET /slots/{division}/{slotId}/requests (league-scoped)
Requires: member (Viewer allowed).

### PATCH /slots/{division}/{slotId}/cancel (league-scoped)
Requires: offering team OR accepting team (confirmedTeamId) OR LeagueAdmin OR global admin.

---

## 8aa) Field availability allocations (admin)

Allocations represent time blocks reserved for the league or for a specific division. Allocations are turned into availability slots for scheduling.

### POST /import/availability-allocations (league-scoped)
Requires: LeagueAdmin or global admin.

Body: raw CSV (`Content-Type: text/csv`)

Required columns:
- `fieldKey` (format `parkCode/fieldCode`)
- `dateFrom` (YYYY-MM-DD)
- `dateTo` (YYYY-MM-DD)
- `startTime` (HH:MM)
- `endTime` (HH:MM)

Optional columns:
- `division` (blank or `LEAGUE` = league-wide allocation)
- `daysOfWeek` (comma-separated, e.g. `Mon,Wed`)
- `slotType` (`Practice`, `Game`, or `Both`; defaults to `Practice`)
- `priorityRank` (positive integer; used when `slotType` is `Game` or `Both`)
- `notes`
- `isActive` (true/false)

Import behavior:
- Creates allocations (each CSV row is a new allocation id).
- `division` values are treated as allocation scope; `LEAGUE` applies to all divisions.
- Generated availability slots inherit allocation `slotType`/`priorityRank` defaults for Season Wizard planning.
- Response may include `warnings` for duplicate allocations (skipped) or overlaps with existing non-availability slots.

### GET /availability/allocations (league-scoped)
Requires: LeagueAdmin or global admin.
Query: `division` (scope filter), `fieldKey` (optional), `dateFrom` (optional), `dateTo` (optional)

### POST /availability/allocations/clear (league-scoped)
Requires: LeagueAdmin or global admin.

Body
```json
{
  "scope": "LEAGUE",
  "dateFrom": "2026-03-01",
  "dateTo": "2026-06-30",
  "fieldKey": "gunston/turf"
}
```

Notes
- `scope` is optional.
- When `scope` is provided, it should be `LEAGUE` or a division code.
- When `scope` is omitted/blank, clears allocations across all scopes for the date range.
- `fieldKey` is optional; when omitted, clears allocations for all fields within the selected scope/date range.

### POST /availability/allocations/slots/preview (league-scoped)
Requires: LeagueAdmin or global admin.

Body
```json
{
  "division": "10U",
  "dateFrom": "2026-03-01",
  "dateTo": "2026-06-30",
  "fieldKey": "gunston/turf",
  "practiceLengthMinutes": 90,
  "gameLengthMinutes": 120
}
```

Notes
- `practiceLengthMinutes` is optional (default: `90`).
- `gameLengthMinutes` is optional (default: division/league game length when configured, otherwise `120`).
- `gameLengthMinutes` is also used for allocations marked `both`.

Response
```json
{
  "data": {
    "slots": [
      { "gameDate": "2026-03-03", "startTime": "17:00", "endTime": "19:00", "fieldKey": "gunston/turf", "division": "10U" }
    ],
    "conflicts": [
      {
        "gameDate": "2026-03-08",
        "startTime": "17:00",
        "endTime": "19:00",
        "fieldKey": "gunston/turf",
        "division": "10U",
        "reason": "overlaps_existing_slot",
        "overlapCount": 1,
        "overlaps": [
          {
            "source": "existing_slot",
            "slotId": "abc123",
            "startTime": "17:30",
            "endTime": "19:30",
            "status": "Confirmed",
            "gameType": "League Game",
            "division": "10U"
          }
        ]
      }
    ]
  }
}
```

### POST /availability/allocations/slots/apply (league-scoped)
Requires: LeagueAdmin or global admin.

Body: same as preview.

Response
```json
{
  "data": {
    "created": [
      { "gameDate": "2026-03-03", "startTime": "17:00", "endTime": "19:00", "fieldKey": "gunston/turf", "division": "10U" }
    ],
    "conflicts": []
  }
}
```

---

## 8a) Field availability rules (admin)

Availability rules define recurring field availability windows. Use exceptions to remove or adjust specific date ranges.

### GET /availability/rules (league-scoped)
Requires: LeagueAdmin or global admin.  
Query: `fieldKey` (format `parkCode/fieldCode`)

### POST /availability/rules (league-scoped)
Requires: LeagueAdmin or global admin.

Body
```json
{
  "fieldKey": "gunston/turf",
  "division": "10U",
  "divisionIds": ["10U"],
  "startsOn": "2026-03-01",
  "endsOn": "2026-05-31",
  "daysOfWeek": ["Mon", "Wed"],
  "startTimeLocal": "17:00",
  "endTimeLocal": "22:00",
  "recurrencePattern": "Weekly",
  "timezone": "America/New_York",
  "isActive": true
}
```

Response
```json
{
  "data": {
    "ruleId": "rule_123",
    "fieldKey": "gunston/turf",
    "division": "10U",
    "divisionIds": ["10U"],
    "startsOn": "2026-03-01",
    "endsOn": "2026-05-31",
    "daysOfWeek": ["Mon", "Wed"],
    "startTimeLocal": "17:00",
    "endTimeLocal": "22:00",
    "recurrencePattern": "Weekly",
    "timezone": "America/New_York",
    "isActive": true
  }
}
```

### PATCH /availability/rules/{ruleId} (league-scoped)
Requires: LeagueAdmin or global admin.  
Body: same as create.

### PATCH /availability/rules/{ruleId}/deactivate (league-scoped)
Requires: LeagueAdmin or global admin.

### GET /availability/rules/{ruleId}/exceptions (league-scoped)
Requires: LeagueAdmin or global admin.

### POST /availability/rules/{ruleId}/exceptions (league-scoped)
Requires: LeagueAdmin or global admin.

Body
```json
{
  "dateFrom": "2026-04-10",
  "dateTo": "2026-04-10",
  "startTimeLocal": "18:00",
  "endTimeLocal": "20:00",
  "reason": "Tournament blackout"
}
```

Response
```json
{
  "data": {
    "exceptionId": "ex_123",
    "dateFrom": "2026-04-10",
    "dateTo": "2026-04-10",
    "startTimeLocal": "18:00",
    "endTimeLocal": "20:00",
    "reason": "Tournament blackout"
  }
}
```

### PATCH /availability/rules/{ruleId}/exceptions/{exceptionId} (league-scoped)
Requires: LeagueAdmin or global admin.  
Body: same as create.

### DELETE /availability/rules/{ruleId}/exceptions/{exceptionId} (league-scoped)
Requires: LeagueAdmin or global admin.

### GET /availability/preview (league-scoped)
Requires: LeagueAdmin or global admin.  
Query: `dateFrom` (YYYY-MM-DD), `dateTo` (YYYY-MM-DD)

Response
```json
{
  "data": {
    "slots": [
      {
        "gameDate": "2026-03-03",
        "startTime": "17:00",
        "endTime": "22:00",
        "fieldKey": "gunston/turf",
        "division": "10U"
      }
    ]
  }
}
```

---

## 8c) Division scheduling (admin)

All commissioner scheduling flows use wizard endpoints only.

### POST /schedule/wizard/preview (league-scoped)
Requires: LeagueAdmin or global admin.

Body
```json
{
  "division": "10U",
  "seasonStart": "2026-03-01",
  "seasonEnd": "2026-06-30",
  "poolStart": "2026-06-22",
  "poolEnd": "2026-06-28",
  "bracketStart": "2026-06-29",
  "bracketEnd": "2026-07-05",
  "minGamesPerTeam": 8,
  "poolGamesPerTeam": 2,
  "preferredWeeknights": ["Mon", "Wed"],
  "maxGamesPerWeek": 2,
  "noDoubleHeaders": true,
  "balanceHomeAway": true
}
```

Response
```json
{
  "data": {
    "summary": {
      "regularSeason": { "phase": "Regular Season", "slotsTotal": 20, "slotsAssigned": 18, "matchupsTotal": 24, "matchupsAssigned": 18, "unassignedSlots": 2, "unassignedMatchups": 6 },
      "poolPlay": { "phase": "Pool Play", "slotsTotal": 6, "slotsAssigned": 6, "matchupsTotal": 6, "matchupsAssigned": 6, "unassignedSlots": 0, "unassignedMatchups": 0 },
      "bracket": { "phase": "Bracket", "slotsTotal": 3, "slotsAssigned": 3, "matchupsTotal": 3, "matchupsAssigned": 3, "unassignedSlots": 0, "unassignedMatchups": 0 },
      "totalSlots": 29,
      "totalAssigned": 27
    },
    "assignments": [
      { "phase": "Regular Season", "slotId": "slot_1", "gameDate": "2026-04-10", "startTime": "18:00", "endTime": "19:30", "fieldKey": "gunston/turf", "homeTeamId": "TIGERS", "awayTeamId": "EAGLES", "isExternalOffer": false }
    ],
    "unassignedSlots": [],
    "unassignedMatchups": [],
    "warnings": []
  }
}
```

### POST /schedule/wizard/apply (league-scoped)
Requires: LeagueAdmin or global admin.

Body: same as preview.

Scheduler export formats
- Internal CSV: division, gameDate, startTime, endTime, fieldKey, homeTeamId, awayTeamId, isExternalOffer
- SportsEngine CSV template (`docs/sportsenginetemplate.csv`): Event Type, Date, Start Time, End Time, Duration (minutes), Home Team, Away Team, Venue, Status (other event-only columns left blank)
- GameChanger organization CSV: `date,time,home,away,location,duration`; combined location/field, 12-hour time, integer duration and currently stored team IDs. The Calendar API defaults to SportsEngine; GameChanger is opt-in and supports division-wide or single-team exports. It is file import, not direct sync; organization admins match active GC teams using their official organization team list.

Exports remain authenticated, league-scoped, and LeagueAdmin/global-admin only for MVP.

Validation + apply rules
- `/schedule/wizard/preview` returns warnings/issues plus `ruleHealth` summaries.
- `/schedule/wizard/apply` writes the full preview run when apply succeeds; failures roll back and return a conflict.

### POST /schedule/slots/preview (league-scoped)
Requires: LeagueAdmin or global admin.

Notes
- Uses league-level `gameLengthMinutes` for back-to-back slot sizing.
- Skips league blackout ranges.
- `source=rules` pulls slot windows from field availability rules.

Body
```json
{
  "division": "10U",
  "fieldKey": "gunston/turf",
  "dateFrom": "2026-03-01",
  "dateTo": "2026-05-31",
  "daysOfWeek": ["Mon", "Sun"],
  "startTime": "17:00",
  "endTime": "22:00",
  "source": "adhoc"
}
```

Rules-based body (uses availability rules for the field/division)
```json
{
  "division": "10U",
  "fieldKey": "gunston/turf",
  "dateFrom": "2026-03-01",
  "dateTo": "2026-05-31",
  "source": "rules"
}
```

Response
```json
{
  "data": {
    "slots": [
      { "gameDate": "2026-03-01", "startTime": "17:00", "endTime": "19:00", "fieldKey": "gunston/turf", "division": "10U" }
    ],
    "conflicts": [
      { "gameDate": "2026-03-08", "startTime": "19:00", "endTime": "21:00", "fieldKey": "gunston/turf", "division": "10U" }
    ]
  }
}
```

### POST /schedule/slots/apply?mode=skip|overwrite|regenerate (league-scoped)
Requires: LeagueAdmin or global admin.

Body: same as preview.

Response
```json
{
  "data": {
    "created": [
      { "gameDate": "2026-03-01", "startTime": "17:00", "endTime": "19:00", "fieldKey": "gunston/turf", "division": "10U" }
    ],
    "overwritten": [],
    "skipped": [],
    "cleared": 0
  }
}
```

---

## 8b) Calendar feed

### GET /calendar/ics (league-scoped)
Requires: authenticated member (Viewer allowed).
Header: x-league-id.

Query (all optional):
- `division`
- `dateFrom` (YYYY-MM-DD)
- `dateTo` (YYYY-MM-DD)
- `includeSlots` (true/false, default true)
- `includeEvents` (true/false, default true)
- `status` (slot status list, comma-separated)
- `includeCancelled` (true/false, default false when `status` omitted)

Returns iCalendar (ICS) with slots + events.
This authenticated feed remains header-scoped and unchanged by the public calendar feature.

## 8bb) Deferred public schedule and calendar design (not implemented)

These routes are not implemented or exposed. If approved later, public endpoints would be anonymous, slug-scoped, and must not require `x-league-id`, cookies, EasyAuth, or invite tokens. Public JSON would use the standard response envelope; public ICS would return `text/calendar`.

Public schedule projection allow-list:
- league display name
- division
- public team names
- event date
- start and end time
- field name
- park/venue name
- status
- event type
- last updated timestamp

Public schedule projection deny-list:
- player names
- parent data
- coach names
- email addresses
- phone numbers
- invite/access data
- private notes or notes containing personal details
- internal audit fields
- internal IDs unless required for stable calendar subscription identity

### GET /public/leagues/{publicSlug}/schedule
Requires: anonymous allowed.

Query (all optional):
- `division`
- `team`
- `from` (YYYY-MM-DD)
- `to` (YYYY-MM-DD)

Rules
- Returns data only when `PublicScheduleEnabled=true` for the league.
- Resolves `{publicSlug}` through `GameSwapLeagues.PublicSlug`.
- Returns DTOs only; never return raw slot, event, team, membership, user, invite, or access-request rows.
- Public team names are allowed. Person/contact data is not.

Response
```json
{
  "data": {
    "league": {
      "displayName": "Arlington Girls Softball",
      "publicSlug": "arlington-spring-2026",
      "timezone": "America/New_York"
    },
    "items": [
      {
        "eventId": "evt_stable_public_id",
        "eventType": "Game",
        "division": "10U",
        "homeTeamName": "Tigers",
        "awayTeamName": "Eagles",
        "eventDate": "2026-04-10",
        "startTime": "18:00",
        "endTime": "20:00",
        "parkName": "Gunston",
        "fieldName": "Turf",
        "status": "Confirmed",
        "lastUpdatedUtc": "2026-03-01T12:00:00Z"
      }
    ]
  }
}
```

### GET /public/leagues/{publicSlug}/calendar.ics
Requires: anonymous allowed.

Query (all optional):
- `division`
- `team`

Rules
- Returns calendar data only when both `PublicScheduleEnabled=true` and `PublicCalendarEnabled=true`.
- Uses stable `UID` values so Google Calendar treats moved games as updates, not duplicate events.
- Sets correct timezone behavior using league `Timezone`.
- Updates `SEQUENCE` and/or `LAST-MODIFIED` when event date, time, teams, status, or field changes.
- Omits all person/contact/private data from event summary, location, and description.

Response: `text/calendar`.

### GET /public/leagues/{publicSlug}/umpire-offers
Version: 1.1, after MVP stabilization.

Requires: anonymous allowed.

Returns only safe public schedule data for games/practices flagged `NeedsUmpire=true`.

### POST /public/leagues/{publicSlug}/umpire-offers/{offerId}/claims
Version: 1.1, after MVP stabilization.

Requires: anonymous allowed.

Creates an umpire claim record. It does not create an app user account and must prevent duplicate claims with optimistic concurrency.

Body
```json
{
  "umpireName": "Alex Smith",
  "umpireEmail": "alex@example.org",
  "umpirePhone": "555-0100",
  "organizationNote": "Available if still needed"
}
```

Public umpire pages must never expose umpire personal contact data after a claim is submitted.

## 8c) Practice portal configuration

Practice portal one-off request enablement is division-scoped.
League-level fallback configuration is not part of the current contract.

---

## 9) Events

Events are calendar items that are **not** Slots (e.g., practices, meetings, clinics, tryouts).
They are league-scoped via x-league-id.

Event types (string)
- Practice
- Meeting
- Clinic
- Other

Event status (string)
- Scheduled
- Cancelled

### GET /events (league-scoped)
Query (all optional): division, dateFrom (YYYY-MM-DD), dateTo (YYYY-MM-DD)  
Requires: member (Viewer allowed).

### POST /events (league-scoped)
Requires: LeagueAdmin or global admin.

Body (required fields: title, eventDate, startTime, endTime)
```json
{
  "type": "Practice",
  "division": "10U",
  "teamId": "TIGERS",
  "title": "Practice",
  "eventDate": "2026-04-05",
  "startTime": "18:00",
  "endTime": "19:30",
  "location": "Gunston",
  "notes": "Bring water"
}
```

### PATCH /events/{eventId} (league-scoped)
Requires: LeagueAdmin or global admin.

### DELETE /events/{eventId} (league-scoped)
Requires: LeagueAdmin or global admin.

---

---

## Development Best Practices

### Backend development guidelines

**When creating new endpoints:**
1. Create service interface in `api/Services/I<ServiceName>.cs`
2. Implement service in `api/Services/<ServiceName>.cs`
3. Create repository interface in `api/Repositories/I<RepositoryName>.cs` (if needed)
4. Implement repository in `api/Repositories/<RepositoryName>.cs` (if needed)
5. Register services in `api/Program.cs`
6. Create Azure Function that delegates to service
7. Add endpoint to contract.md endpoint index

**Authorization checks:**
- Use `IAuthorizationService` for all permission checks
- Never inline authorization logic in functions
- Common patterns: `RequireNotViewerAsync()`, `CanCreateSlotAsync()`, `CanCancelSlotAsync()`

**Error handling:**
- Throw `ApiGuards.HttpError` with error codes from `ErrorCodes.cs`
- Never return generic "Internal error" messages without logging details
- Use structured logging with correlation IDs

**Testing:**
- Write integration tests for complex workflows
- Test authorization rules thoroughly
- Verify error responses include proper error codes

### Frontend development guidelines

**When creating new pages:**
1. Start with a single page component (don't prematurely split)
2. If the component exceeds ~300 lines, extract sub-components
3. Extract stateful logic into custom hooks when reused 2+ times
4. Keep validation logic close to the page/feature and extract shared validators only when reused
5. Add keyboard shortcuts for common actions
6. Include loading, empty, and error states

**Component structure:**
```jsx
// Page component (state management)
export default function MyPage() {
  const [data, setData] = useState([]);
  const { items, loading, hasMore, loadMore } = usePagination(fetchData);

  return (
    <div>
      <MySubSection data={data} onUpdate={handleUpdate} />
      <Pagination hasMore={hasMore} loading={loading} onLoadMore={loadMore} />
    </div>
  );
}

// Sub-component (presentation only)
function MySubSection({ data, onUpdate }) {
  return <div>...</div>;
}
```

**API integration:**
- Use `apiFetch()` from `lib/api.js` for all API calls
- Let `apiFetch` handle league-id header injection
- Handle errors with user-friendly messages (not raw API errors)
- Use `usePagination` hook for paginated endpoints

**Styling:**
- Use Tailwind utility classes
- Follow mobile-first approach (design for mobile, enhance for desktop)
- Maintain 44px minimum touch target size
- Use semantic color classes (`text-error`, `bg-success`, etc.)

**Accessibility:**
- Include ARIA labels on all interactive elements
- Test keyboard navigation (Tab, Enter, Space, Escape)
- Ensure sufficient color contrast
- Provide skip links for main content

### Quality assurance checklist

Before submitting code for review:
- [ ] Backend: All endpoints registered in contract.md
- [ ] Backend: Services and repositories use interfaces
- [ ] Backend: Authorization checks use IAuthorizationService
- [ ] Backend: Error codes used from ErrorCodes.cs
- [ ] Frontend: Component split if >300 lines
- [ ] Frontend: Form validation uses validation library
- [ ] Frontend: Paginated lists use usePagination hook
- [ ] Frontend: Mobile responsive (test at 375px width)
- [ ] Frontend: Keyboard navigation works
- [ ] Tests: New code has 70%+ coverage
- [ ] Tests: Authorization rules tested
- [ ] UI: Loading/empty/error states included
- [ ] UI: User-friendly error messages
- [ ] Docs: contract.md updated if API changed

---

## 10) Permissions matrix (summary)

Legend: R = read, W = write/modify, A = approve/deny/admin action.

| Area | Viewer | Coach | LeagueAdmin | GlobalAdmin |
| --- | --- | --- | --- | --- |
| Access requests (self) | W | W | W | W |
| Access requests (admin) | - | - | A | A |
| Memberships list/update | - | - | W | W |
| League settings/public publishing | - | - | W | W |
| Divisions | R | R | W | W |
| Fields | R | R | W | W |
| League backups | - | - | W | W |
| Availability rules/exceptions | - | - | W | W |
| Slots list | R | R | R | R |
| Create slots | - | W | W | W |
| Slot requests | - | W | W | W |
| Approve slot requests | - | W (own slot) | W | W |
| Schedule preview/apply | - | - | W | W |
| Schedule validate | - | - | W | W |
| SportsEngine export | - | - | W | W |
| Events | R | R | W | W |
| Users (home league) | - | - | - | W |

Anonymous visitors have no private API permissions; public schedule/calendar endpoints are not currently exposed.
