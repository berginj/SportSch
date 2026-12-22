# SportSch

**SportSch** is the repository for **Sports Scheduler**, an authenticated scheduling app for youth sports leagues. **GameSwap** is the name used in the code and storage tables for the same app.

## Current status

The app is deployed on Azure Static Web Apps with a React + Vite frontend, a .NET 8 Azure Functions backend, and Azure Table Storage. Schedules are for signed-in league members; there is no public slot browsing or external calendar subscription.

- **Calendar and scheduling:** Build season schedules, view league games and practices, and offer or accept game slots with immediate confirmation. Practice requests use a separate commissioner-reviewed workflow.
- **Schedule exports:** Calendar CSV defaults to SportsEngine. GameChanger organization-import CSV is opt-in for a division or one team. It's a file export, not a live sync.
- **Preseason practice preferences:** Coaches rank predicted weekly practice slots before the season. Preferences do not reserve space; final assignments follow confirmation of the county field schedule.
- **Commissioner-led snake draft:** A live board shows picks and a configurable turn clock (two minutes by default, three for the first round). When time expires, the system auto-picks an eligible player using coach priorities and roster rankings. Draft controls include grade balance, an evaluated-players-first rule, coach-child and sibling placements, undo, and a random draft-order lottery before the draft starts.

![Live snake draft board showing alternating rounds, an automatic pick, a skipped turn, and the team on the clock](docs/screenshots/draft-board.png)

*Draft board shown with synthetic test data.*

## Repository layout

- Frontend: [`src/`](src/)
- API: [`api/`](api/)
- Tests: [`src/__tests__/`](src/__tests__/), [`api/GameSwap.Tests/`](api/GameSwap.Tests/), and [`e2e/`](e2e/)

## Documentation

- [API, UI, and storage contract](docs/contract.md)
- [Game slot lifecycle](docs/SLOT_LIFECYCLE_BEHAVIORAL_CONTRACT.md)
- [Practice requests and claims](docs/PRACTICE_REQUESTS_AND_CLAIMS_BEHAVIORAL_CONTRACT.md)
- [Preseason practice preferences and player draft](docs/practice-space-workflow.md)
- [Scheduling engine contract](docs/SCHEDULING_ENGINE_BEHAVIORAL_CONTRACT.md) and [scheduling and export guide](docs/scheduling.md)
- [UI improvement plan](docs/ui-improvement-plan.md) (research, not current behavior)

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

## License

Licensed under the [Apache License 2.0](LICENSE).
