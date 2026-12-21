# GameSwap / SportsScheduler

GameSwap / SportsScheduler is an authenticated league operations tool for youth sports scheduling.

It includes:
- a React + Vite frontend at the repo root
- an Azure Functions isolated backend in `api/`
- Azure Table Storage for leagues, memberships, fields, slots, slot requests, events, and scheduling data

## Product Boundary
- Authenticated league-member tool first
- `CalendarPage` is the canonical schedule surface
- Game acceptance is immediate confirm
- Practice requests remain a separate commissioner-reviewed workflow
- Public slot browsing is not part of the current product
- External calendar subscription-link flows are not part of the current product

## Roles
- `LeagueAdmin`: league setup, scheduling, access approval, practice portal configuration
- `Coach`: offer slots, accept open game opportunities, manage team-facing schedule workflows
- `Viewer`: read-only schedule access
- `Global admin`: cross-league administration and oversight

## Canonical Rules
- League-scoped UI calls send `x-league-id` from `localStorage.gameswap_leagueId`
- Standard API response envelope is `{ "data": ... }` or `{ "error": { "code": "...", "message": "..." } }`
- Fields use canonical storage key `FIELD|{leagueId}|{parkCode}` and `FieldName`
- Slots use canonical storage key `SLOT|{leagueId}|{division}`
- Slot requests use canonical storage key `SLOTREQ|{leagueId}|{division}|{slotId}`
- Division DTOs use `code`, `name`, and `isActive`
- Practice portal one-off enablement is division-scoped

## Repo Layout
- UI: repo root
- API: `api/`
- Tests: `src/__tests__/` and `api/GameSwap.Tests/`

## Source Of Truth Docs
- [docs/contract.md](docs/contract.md): current API/UI/storage contract
- [docs/SLOT_LIFECYCLE_BEHAVIORAL_CONTRACT.md](docs/SLOT_LIFECYCLE_BEHAVIORAL_CONTRACT.md): game slot workflow behavior
- [docs/PRACTICE_REQUESTS_AND_CLAIMS_BEHAVIORAL_CONTRACT.md](docs/PRACTICE_REQUESTS_AND_CLAIMS_BEHAVIORAL_CONTRACT.md): practice workflow behavior
- [docs/SCHEDULING_ENGINE_BEHAVIORAL_CONTRACT.md](docs/SCHEDULING_ENGINE_BEHAVIORAL_CONTRACT.md): scheduling engine behavior
- [docs/scheduling.md](docs/scheduling.md): scheduling operations and exports

## Roadmap / Research Docs
These are planning inputs, not current contract:
- [docs/ui-improvement-plan.md](docs/ui-improvement-plan.md)

## Development
- Use Node.js >= 22.12.0 (`.nvmrc` pins 22.24.0 for Azure Oryx compatibility), .NET 8, and Azure Functions Core Tools v4. Run `npm ci`.
- Start Azure Storage emulator (Azurite), then run `func start --port 7072` from `api/` with `api/local.settings.example.json` copied to `api/local.settings.json`.
- Run `npm run dev` at the repo root. Vite proxies `/api` to `http://localhost:7072`; set `VITE_API_PROXY_TARGET` in `.env.local` only when the Functions host differs. No CORS configuration is required for this setup. `VITE_API_BASE_URL` remains available for an explicit direct frontend API URL (requires CORS).
- For local sign-in without EasyAuth, set `VITE_DEV_USER_ID` and `VITE_DEV_USER_EMAIL` in `.env.local`; Vite injects these only into proxied API requests. The Functions host must use `AZURE_FUNCTIONS_ENVIRONMENT=Development` and localhost. Never configure these headers in production.
- Frontend build: `npm run build`
- Frontend tests: `npm run test -- --run ...`; frontend lint: `npm run lint`
- Backend tests: `dotnet test api/GameSwap.Tests/GameSwap.Tests.csproj`
- Browser tests: `npm run test:e2e` (starts its own isolated Functions host and Azurite).

When behavior changes, update backend, frontend, and the contract docs together.
