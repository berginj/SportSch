# Coach Onboarding

Coach onboarding and practice setup are now intentionally separated.

## Product Scope

- `#coach-setup` remains the team setup handoff page for coaches.
- Practice selection is handled by the Practice Portal, not inline on onboarding.
- The onboarding page surfaces current practice status and links coaches into the normalized practice workflow.

## Coach Flow

1. Open the personalized onboarding link for the correct league and team.
2. Confirm team profile details.
3. Open the Practice Portal from onboarding.
4. Request, move, or cancel practice space there.
5. Return to onboarding to finish setup items and mark onboarding complete.

## Commissioner Flow

1. Generate coach onboarding links from League Management.
2. Optionally click **Create Short Links** to replace the visible links, copy buttons, and CSV `Onboarding Link` column with Bitly short links (the CSV keeps a `Full Link` column). See [Bitly short links](#bitly-short-links).
3. Send coaches their `#coach-setup` links.
4. Track onboarding completion separately from practice-space activity.
5. Review practice-space requests in `Manage -> Practice Space Admin`.

## Bitly Short Links

Short links are created on demand, server-side, through `POST /api/share-links/shorten` (see `docs/contract.md` section 4d).

Shortened (share-safe):

- Coach onboarding links `https://<app>/?leagueId=<league>&teamId=<team>#coach-setup`. They carry no secret; opening one still requires sign-in and league membership.

Never shortened (kept as canonical full URLs):

- Invite links (`?inviteId=...`): the invite id acts as a bearer token and must not be sent to a third party.
- In-app navigation, notification email links, API/asset/documentation URLs, the global-admin debug preview link, and any other URL shape. The API rejects them with `INVALID_INPUT` before contacting Bitly.

Configuration (Azure Static Web App / Functions application settings; never commit values):

| Setting | Required | Purpose |
|---|---|---|
| `BITLY_ACCESS_TOKEN` | Yes | Bitly OAuth access token used as `Authorization: Bearer` for `https://api-ssl.bitly.com/v4/shorten`. |
| `BITLY_GROUP_GUID` | No | Bitly group to create links in (defaults to the token's default group). |
| `BITLY_DOMAIN` | No | Branded short domain (defaults to `bit.ly`). |
| `GAMESWAP_SHARE_LINK_HOSTS` | No | Extra comma-separated app hostnames accepted as link origins (for example a custom domain when the API sees a different host). |

Behavior:

- Without `BITLY_ACCESS_TOKEN`, the endpoint returns `configured: false` and the UI shows a warning and keeps full links. The feature is not active until the token is set.
- When Bitly fails for a link (rate limit, outage), that link falls back to its full URL and the UI reports how many links could not be shortened.
- Bitly returns the existing short link when the same long URL was already shortened in the group, and the API caches results in-process, so repeated clicks do not create duplicate Bitly links.

## Surface Responsibilities

`CoachOnboardingPage.jsx`

- team profile edits
- clinic preference
- schedule review
- onboarding completion
- practice-portal handoff
- summary of the team's active normalized practice requests

`PracticePortalPage.jsx`

- normalized practice-space browsing
- auto-approve vs commissioner-review request flow
- move flow for active requests
- cancellation flow
- request status tracking

## API Touchpoints

Onboarding uses:

- `GET /api/teams?division=...`
- `PATCH /api/teams/{division}/{teamId}`
- `GET /api/field-inventory/practice/coach`
- `GET /api/slots?division=...&status=Confirmed&dateFrom=...&dateTo=...`

Practice Portal uses:

- `GET /api/field-inventory/practice/coach`
- `POST /api/field-inventory/practice/requests`
- `PATCH /api/field-inventory/practice/requests/{requestId}/move`
- `PATCH /api/field-inventory/practice/requests/{requestId}/cancel`

Practice Space Admin uses:

- `GET /api/field-inventory/practice/admin`
- `POST /api/field-inventory/practice/mappings/divisions`
- `POST /api/field-inventory/practice/mappings/teams`
- `POST /api/field-inventory/practice/policies`
- `POST /api/field-inventory/practice/normalize`
- `PATCH /api/field-inventory/practice/requests/{requestId}/approve`
- `PATCH /api/field-inventory/practice/requests/{requestId}/reject`

## Notes

- Coaches can revisit onboarding after completion.
- Practice setup now depends on normalized field-inventory blocks rather than the legacy practice-request page.
- Use `docs/practice-space-workflow.md` for the current coach/admin behavior.
- Legacy `/api/practice-requests`, `practice-portal/settings`, and direct practice-slot claim routes have been removed from the onboarding flow.
