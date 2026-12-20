# Inventory Aggregation Service

A small .NET 10 service that reads every record from the paginated Inventory API, checks that
what it collected is complete and consistent, aggregates the records by category, and serves the
result from one endpoint:

```
GET /api/inventory/categories
GET /api/inventory/categories?category=electronics
```

Contents: [Setup and run](#setup-and-run) · [The endpoint](#the-endpoint) ·
[Architecture](#architecture) · [Getting a complete and correct dataset](#getting-a-complete-and-correct-dataset) ·
[Decisions](#decisions) · [Assumptions and known limitations](#assumptions-and-known-limitations)

## Setup and run

**Prerequisite:** the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Nothing else.

### 1. Configure the upstream API

The base URL and API key from the assignment email are not in this repository. Supply them in
one of two ways.

**User secrets** (stored in your user profile, outside the repository):

```bash
dotnet user-secrets set "InventoryApi:BaseUrl" "<base URL>" --project src/Inventory.Api
dotnet user-secrets set "InventoryApi:ApiKey"  "<API key>"  --project src/Inventory.Api
```

**Or environment variables** (note the double underscore):

```bash
# bash / zsh
export InventoryApi__BaseUrl="<base URL>"
export InventoryApi__ApiKey="<API key>"
```

```powershell
# PowerShell
$env:InventoryApi__BaseUrl = "<base URL>"
$env:InventoryApi__ApiKey  = "<API key>"
```

If either is missing the application refuses to start and says which one.

### 2. Run

```bash
dotnet run --project src/Inventory.Api
```

It listens on `http://localhost:5242`.

### 3. Call the endpoint

```bash
curl http://localhost:5242/api/inventory/categories
curl "http://localhost:5242/api/inventory/categories?category=electronics"
Invoke-RestMethod http://localhost:5242/api/inventory/categories | ConvertTo-Json -Depth 10
```

**The first call takes about 11 seconds.** The upstream API allows 5 requests per 10 seconds and
a complete read needs 8, so the service has to wait for the second window. The verified dataset
is then fresh for 5 minutes, and after that it is still served at once while a new one is collected
in the background, so only a caller with no dataset anywhere waits. On Azure the dataset is shared
through Redis, so a restart, a new instance or a swapped-in slot doesn't wait either.

### 4. Run the tests

```bash
dotnet test
```

231 tests, about ten seconds. None of them use the network or need the API key.

## The endpoint

`GET /api/inventory/categories` returns `200`:

```json
{
  "summary": {
    "retrievedAt": "2026-11-23T19:24:00.8509474Z",
    "totalRecords": 157,
    "availableRecords": 136,
    "excludedRecords": 21,
    "categoryCount": 5
  },
  "categories": [
    {
      "category": "Electronics",
      "totalInventoryValue": 18253.18,
      "availableRecordCount": 25,
      "mostRecentlyUpdated": {
        "id": 1037,
        "name": "Barcode Scanner MK-1037",
        "lastUpdated": "2026-09-23T17:05:00Z"
      },
      "items": [
        {
          "id": 1016,
          "name": "Label Printer MK-1016",
          "price": 53.74,
          "quantity": 14,
          "lastUpdated": "2026-09-20T01:10:00Z"
        }
      ]
    }
  ]
}
```

(`items` is shortened here; the real response lists all 25.)

**Filtering by category.** `?category=<name>` returns only that category. The name is matched
the same way records are grouped (see decision 2), so `electronics`, `Electronics` and
`%20ELECTRONICS` all select Electronics. Without the parameter, or with it left blank, every
category is returned.

- The filter is applied before aggregation, so `summary` describes the selected category only:
  `totalRecords` is that category's records and `excludedRecords` its zero-quantity ones. The
  reconciliation `availableRecords + excludedRecords = totalRecords` still holds.
- A category that does not exist, or that has no stock (Discontinued), returns `200` with an
  empty `categories` list, as a filter that matches nothing normally does. It is not a `404`.
- The full dataset is still read and verified from the upstream; filtering happens on the
  cached, verified snapshot, so it never returns a partial dataset and costs nothing extra.

**Differences from the suggested shape, all deliberate:**

- A `summary` object is added. It lets a caller reconcile the result against the source
  (`availableRecords + excludedRecords = totalRecords`, and `availableRecords` is the sum of the
  categories' counts) and shows how old the data is, since results are cached.
- `categories` are ordered by name and `items` by id, so the same data always produces the same
  response.

**When something goes wrong** the response is an RFC 9457 `application/problem+json` body. This
service sits in front of another API, so it uses the gateway status codes; none of these failures
is the caller's fault, so none is a 4xx.

| Situation | Status | Notes |
|-----------|--------|-------|
| Upstream unreachable, or still failing (5xx, 429) after retries | `503` | `Retry-After` is set when the upstream named a wait |
| Upstream did not answer within the time budget | `504` | |
| Upstream refused the request (bad API key, 4xx, unexpected status) | `502` | A configuration problem on this side; never retried |
| Upstream answered, but the data is malformed, incomplete or contradicts itself | `502` | An `errors` array lists each check that failed |
| A bug in this service | `500` | No exception text or stack trace, in any environment |

Example:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.6.3",
  "title": "The inventory API returned data that failed verification",
  "status": 502,
  "detail": "The inventory API returned a dataset that is incomplete or contradicts itself.",
  "errors": [
    "Record 1025 was returned with different contents on page 1 and page 2."
  ],
  "traceId": "00-5f0c1e…-00"
}
```

## Other endpoints

```
GET /api/inventory/normalization   how raw category spellings map to canonical categories
GET /api/deployment                which build is running, in which App Service slot
GET /healthz                       liveness probe for App Service
GET /healthz/ready                 readiness: a verified dataset is available (warms the cache)
```

**`/api/inventory/normalization`** shows the evidence behind decision 2. For each canonical category
it lists every distinct raw spelling the upstream used, with a record count, and the totals
`rawSpellingCount` and `canonicalCategoryCount`. It reads the same cached, verified snapshot as
`/categories`, so the two always agree and it fails the same way when the data can't be verified.
Records without stock are included, so Discontinued shows up here even though `/categories` leaves it
out. On the real dataset that gives 36 spellings of 6 categories, and the report shows 5.

```json
{
  "retrievedAt": "2026-11-23T09:30:00Z",
  "totalRecords": 157,
  "rawSpellingCount": 36,
  "canonicalCategoryCount": 6,
  "categories": [
    {
      "category": "Electronics",
      "recordCount": 31,
      "spellings": [ { "spelling": " Electronics", "recordCount": 4 }, { "spelling": "ELECTRONICS", "recordCount": 6 } ]
    }
  ]
}
```

(Shortened; the counts in this example are only illustrative.)

**`/api/deployment`** returns `slot`, `version`, `commit` and `environment`. The version and commit
are stamped into the assembly at build time, so they move with the code when App Service swaps
slots. `slot` comes from the `Deployment__Slot` app setting, which is marked slot-sticky, so it stays
with the slot. After a swap, production reports the version staging reported before. Without the
setting the slot is `local`.

**`/healthz`** answers `Healthy` without calling the upstream, so a slot isn't judged unhealthy for
the upstream's outage. **`/healthz/ready`** answers `Healthy` only when a complete, verified dataset is
available, reading the upstream if the cache is empty, and `503 Unhealthy` otherwise. App Service
calls it while warming a slot up before a swap (`WEBSITE_SWAP_WARMUP_PING_PATH`), so the first request
after a release is answered from the cache instead of waiting about 11 seconds.

## Hosting

- **Telemetry.** When `APPLICATIONINSIGHTS_CONNECTION_STRING` is set, the Azure Monitor OpenTelemetry
  distro sends requests, upstream HTTP calls (as dependencies), logs and exceptions to Application
  Insights. Each request is tagged with the build version (`application_Version`) and the slot
  (`customDimensions["deployment.slot"]`), and `/healthz` probes are filtered out. Without the setting, locally and in tests, nothing is sent.
- **Logging.** `ILogger` output goes to the `traces` table with its structured fields in
  `customDimensions`, the rendered message, scopes, and the trace and span ids of the request that
  wrote it, so a log line opens the whole transaction. Besides the upstream paging logs, the service
  logs its startup (version, commit, slot), each cache refresh (records, elapsed ms), each report
  served (category, counts) and each failed request (path, status, failure kind). The host's messages
  are source-generated (`Diagnostics/Log.cs`). For example:

  ```kusto
  traces
  | where timestamp > ago(1h)
  | project timestamp, severityLevel, message, operation_Id,
            kind = tostring(customDimensions.FailureKind), elapsedMs = toint(customDimensions.ElapsedMs)
  | order by timestamp desc
  ```
- **Monitoring.** An availability test calls production `/healthz` every 15 minutes from two
  regions. Two alert rules watch for 5xx responses and for availability below 100%. Every release adds
  a deployment annotation to the Application Insights charts.
- **CORS.** Only origins listed under `Cors:AllowedOrigins` can read responses, and only with GET.
  The only request headers allowed are the W3C and Application Insights trace-context headers
  (`traceparent`, `tracestate`, `request-id`, `request-context`), so the browser front end's
  telemetry joins the API's server-side trace. Development allows `http://localhost:3000`.
- **Secrets.** On App Service, `InventoryApi__ApiKey` is a Key Vault reference resolved through the
  app's managed identity, so the key is in neither the repository nor the app settings.
- **Shared cache.** When `Redis__Endpoint` (host:port) is set, the verified dataset is shared through
  Azure Managed Redis. The service signs in with the same managed identity (Entra ID; the database
  has access keys turned off), so there is no Redis password anywhere. Both slots use the same
  database, which is how a slot that is swapped in already has the data. Without the setting, locally
  and in tests, each process keeps its own copy. Redis being down costs speed, never correctness:
  every Redis failure is logged and treated as "nothing stored", and the service falls back to the
  upstream. While the connection is down Redis counts as absent, so calls don't wait for its
  timeouts, and after a failed attempt to open it the service waits `Redis:ReconnectDelay` (30 s)
  before trying again. A malformed `Redis` section stops the app at startup, like a bad `InventoryApi`
  section.

## Deployment

`.github/workflows/deploy.yml` runs on every push to `main`:

1. **Build, test, package.** The build is stamped `1.0.<run number>`, the same Release build CI runs.
2. **Deploy to the staging slot**, then validate it with `.github/scripts/smoke-test.sh`. The script
   checks that `/healthz` answers, that `/api/deployment` reports `staging` with the new version, and
   that `/api/inventory/categories` answers 200. That last check proves the Key Vault reference
   resolved and the upstream accepted the key.
3. **Swap staging into production.** The `production` environment requires an approval, so the swap
   waits for a reviewer. App Service then warms the slot up on `/healthz/ready`, which fills the
   cache, before it switches traffic. The workflow checks that production reports the new version;
   if that fails, it swaps again, which puts the previous release back. Otherwise it adds a release
   annotation to Application Insights.

GitHub signs in to Azure with OIDC (federated credentials for the `staging` and `production`
environments), so no Azure password is stored in GitHub. The non-secret IDs are repository
variables: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID` and `AZURE_SUBSCRIPTION_ID`.

## Architecture

Three projects, with dependencies pointing one way: `Api → Infrastructure → Core`.

```
Inventory.Api             Controller, JSON contracts, failure → status code mapping, startup
Inventory.Infrastructure  Everything about the upstream API
  Http/                     InventoryApiClient, the resilience pipeline
  Paging/                   Page validation, record mapping, PagedInventoryRecordSource
  Caching/                  CachedInventoryRecordSource, the shared snapshot store (Redis)
Inventory.Core            Business rules: InventoryAggregator, CategoryName,
                          IInventoryRecordSource, Result<T>
```

**Core** holds the assignment's rules. `InventoryAggregator` is a pure function from records to
per-category results. Core defines the one thing it needs from the outside world,
`IInventoryRecordSource` ("give me the complete dataset, or tell me why you cannot"), and has no
package or project references at all. The requirement that aggregation must not know HTTP exists
is therefore enforced by the compiler rather than by convention.

**Infrastructure** implements that interface in three layers, each with one job:

1. `InventoryApiClient` is the only class that speaks HTTP. It fetches one page and turns every
   possible outcome (success, error status, transport failure, timeout, unreadable body) into a
   value. Retries, pacing and timeouts live in the `HttpClient` handler pipeline around it.
2. `PagedInventoryRecordSource` walks the pages and decides whether the result can be trusted.
   It knows nothing about status codes.
3. `CachedInventoryRecordSource` wraps it so that collection happens once at a time and the
   result is reused, here and, through `ISnapshotStore` (`RedisSnapshotStore`), by every other
   instance and slot.

The split between 1 and 2 follows the two different ways the upstream can fail: a request can
fail (handled by retrying the request), or it can succeed and still be wrong (handled by
checking the content). Mixing them makes both harder to test; apart, the paging logic is tested
with an in-memory fake and no HTTP, and the HTTP behaviour is tested without any paging.

**Api** is thin: one controller action that calls the service and maps the result to JSON or to
a problem response.

**Failures are values, not exceptions.** An upstream outage is an expected event for this
service, so it travels as `Result<T>` carrying an `InventoryFailure` (kind, message, details,
retry-after) from the client all the way to the controller, where one `switch` maps it to a
status code. Exceptions are left for bugs, and a global handler turns those into a plain 500.

**`HttpClient` usage.** `InventoryApiClient` takes `IHttpClientFactory` and calls
`CreateClient("InventoryApi")` for each request. The services are singletons (the cache has to
be), and a singleton that stored an `HttpClient` would pin one connection handler for the life of
the process; asking the factory each time lets it pool and recycle handlers as designed.

## Getting a complete and correct dataset

Before writing the client I called the API directly to see how it misbehaves. The findings, with
evidence, are in [docs/upstream-observations.md](docs/upstream-observations.md). The ones that
shaped the design:

- **It rate limits at 5 requests per 10 seconds** (`429` with `Retry-After`). A full read needs 8.
- **Every even page repeats the last record of the previous page.** At 25 per page, three records
  arrive twice. Summing the pages would double-count them.
- **Category names are spelled 36 ways for 6 categories** (case and padding).
- **One category, Discontinued, consists only of zero-quantity records.**
- A page past the end returns `200` with no records.

### Request failures

Handled by a resilience pipeline built with `Microsoft.Extensions.Http.Resilience` (Polly). It is
configured strategy by strategy in
[`InventoryApiResilience.cs`](src/Inventory.Infrastructure/Http/InventoryApiResilience.cs) rather
than with the library's preset, so what happens on a failure can be read in one place:

| Order | Strategy | What it does |
|------:|----------|--------------|
| 1 | Request timeout (45 s) | Caps one page including all retries and waits |
| 2 | Retry (3 retries) | Only for failures that may not repeat: 5xx, 408, 429, connection errors, attempt timeouts. Exponential backoff with jitter from 0.5 s. `Retry-After` overrides the backoff when present |
| 3 | Rate limiter | Paces requests to 5 per 10 s so the service queues instead of provoking 429s |
| 4 | Attempt timeout (10 s) | Caps a single attempt; a timed-out attempt is retried |

Not retried: 400, 401, 403, 404 and any other status that would simply repeat. Also, if
`Retry-After` asks for more than 15 seconds the service does not hold the caller that long; it
fails at once with `503` and passes the `Retry-After` on.

### Responses that are 200 but wrong

`PagedInventoryRecordSource` returns a dataset only if all of these hold. Otherwise the endpoint
answers `502` and lists what failed.

1. **Each page answers the question asked**: `page` and `pageSize` echo the request; `totalPages`
   equals `ceil(totalRecords / pageSize)`; the page holds at least the records that belong on it.
2. **Every record meets the documented contract**: id, name and category present; price and
   quantity not negative; `lastUpdated` a valid ISO 8601 date-time.
3. **All pages agree on the totals** reported by page 1.
4. **Repeated records are identical.** Identical copies are dropped and logged. If two copies of
   one id differ, the dataset is rejected.
5. **The number of distinct records equals `totalRecords`.**
6. **The page after the last one is empty**, so `totalPages` is not understating the data.

A page that fails check 1 or 2, or whose body cannot be parsed, is requested again (up to 3
attempts in total). The dataset is static, so a good answer on the second try is as trustworthy
as one on the first. Checks 3 to 6 are about the dataset as a whole and are not retried.

### How this was verified

- Against the live API: the service's output matches figures computed separately with a short
  Python script over the raw pages (table in the observations document).
- Thirty safeguards (each check, retry rule and timeout) were removed one at a time to see
  whether a test fails without it. For 28 one did. The other two removals changed no behaviour,
  because the code is redundant there: the explicit `ThenBy(id)` tie-break (the list is already
  in id order and the sort is stable), and the "only cache successes" condition (a failure has
  no dataset to cache). I kept both because they state the intent.

## Decisions

Places where the assignment left a choice open, and what I chose.

1. **A category with no available stock is omitted.** The rules say to exclude zero-quantity
   records and then group what remains, so Discontinued (7 records, all zero) produces no group.
   It is not listed with a count of 0. The excluded records are still visible in
   `summary.excludedRecords`.

2. **Category names are normalised before grouping**: trimmed, inner whitespace collapsed,
   compared without regard to case, and displayed in title case (`"  home & kitchen "` becomes
   `"Home & Kitchen"`). Without this the result has 36 categories instead of 5. Title case was
   chosen over "most common spelling" because it depends only on the value, not on what else is
   in the dataset. Its weakness: an acronym such as "TV" would be shown as "Tv".

3. **Ties for "most recently updated" go to the lowest id.** The real data has no ties; the rule
   exists so the answer is deterministic if it ever does.

4. **Money uses `decimal` and is rounded only in the response**, to two places, half away from
   zero. Item prices are passed through exactly as received.

5. **Identical duplicates are dropped; conflicting duplicates reject the dataset.** If the same
   id arrives with two different contents there is no sound way to choose, and "last one wins"
   would silently depend on page order.

6. **Fail closed: no partial results.** If completeness cannot be shown, the endpoint returns an
   error rather than figures that might be wrong. For inventory value, a confident wrong number
   seemed worse than an honest failure. The cost is availability: one bad record fails the whole
   response (see limitations).

7. **A negative quantity or price is treated as bad data**, not as "unavailable". The contract
   says quantity is "units on hand; may be 0". A negative value suggests something upstream is
   broken, and I would rather report that than quietly filter it.

8. **Timestamps without an offset are read as UTC**, because the contract says `lastUpdated` is
   UTC. All timestamps are returned in UTC with a `Z` suffix.

9. **Page size 25, pages read one after another.** 25 is the maximum, so it needs the fewest
   rate-limited calls. Parallel requests would gain nothing against a limit of 5 per 10 seconds
   and would make logs harder to follow.

10. **Results are fresh for 5 minutes, served stale-while-revalidate for up to 24 hours, shared
    through Redis, and concurrent callers share one collection.** The dataset is documented as
    static, so caching is safe; 5 minutes rather than forever in case that stops being true. After
    5 minutes the previous dataset is still served (`InventoryApi:MaxStaleness`, 24 h) while a new
    one is collected in the background, so callers stop paying the 11 seconds. Serving an older
    dataset is not serving a partial one: every dataset served passed the full verification when
    it was collected, and `retrievedAt` says how old it is. Failures are never cached, and a failed
    refresh leaves the last good dataset in place. Only one process refreshes at a time: it claims
    the refresh in Redis first (a lock key that expires after `SnapshotTimeout` plus 30 s, longer than any refresh), so instances don't
    compete for the same 5 requests per 10 seconds; if Redis can't be reached, the claim is granted,
    since refreshing twice is better than not refreshing. Without sharing, ten simultaneous callers
    would start ten collections. The stored form has a schema version in its key, so a release that
    changes it doesn't misread the other slot's data; the version must also be bumped when the
    verification rules change, so a release doesn't serve what an older release accepted. A stored
    value is not verified again (only this service writes it, after verification), but one that is
    damaged, has duplicate ids, or is dated in the future is ignored.

11. **No circuit breaker.** The cache and the shared collection already bound the load this
    service can put on the upstream to one collection at a time, which is the main thing a
    breaker would add at this traffic level. I left it out rather than add a strategy I could
    not justify.

12. **Plain xUnit assertions, no mocking library.** The fakes are small hand-written classes
    (`ScriptedHttpHandler`, `FakeInventoryApi`) that read like the scenario they set up.

## Assumptions and known limitations

**Assumptions**

- The rate limit is 5 per 10 seconds as observed. It is configurable
  (`InventoryApi:RateLimitPermits`, `RateLimitWindow`) but not discovered at runtime. If the
  upstream lowers it, the service still works, by way of `429` and `Retry-After`, only slower.
- I do not know whether the limit is per API key or per client address. If the key is shared with
  other consumers, this service will see more 429s than its own pacing predicts.
- `totalPages` is expected to equal `ceil(totalRecords / pageSize)`. An API that reports
  `totalPages: 1` for an empty dataset would be rejected. I could not observe that case.
- Ids fit in a 32-bit integer.

**Limitations I know about**

- **The very first call is slow (about 11 s)**: when there is no dataset in this process or in
  Redis, or the newest is older than `MaxStaleness`, the caller waits for the whole collection.
  On Azure this happens once, not after every restart, release or cache expiry.
- **Callers can get data up to 24 hours old** while the upstream is down, or for one request after
  a long idle period. That is the price of never waiting; `retrievedAt` shows it, and
  `MaxStaleness: 0` turns it off.
- **The rate limiter is still per process.** The refresh claim keeps instances from collecting at
  the same time, but a caller who has to wait (no usable dataset) collects without a claim.
- **When the upstream is down and there is no usable dataset, every call pays for the retries**
  (a few seconds) before getting its 503, because failures are not cached. Callers arriving at the
  same time share one attempt; callers arriving one after another do not.
- **Strictness has a price.** One record with a missing name fails the entire response. That is
  the trade-off in decision 6. If the business would rather have figures with a warning, the
  change is contained: collect problem records in `PageValidator` instead of failing, and add a
  `warnings` list to the response.
- **The client-side limiter is approximate.** It is the .NET sliding-window limiter, which frees
  permits a segment at a time. I padded the window by one segment so it does not release early,
  but timer scheduling can still be a few milliseconds off. A 429 that slips through is handled
  by the retry, so this affects speed, not correctness.
- **Category normalisation only fixes case and spacing.** "Home and Kitchen" and
  "Home & Kitchen" would be two categories.
- **The response is not paged.** All 136 items come back in one body (about 20 KB). Fine for this
  dataset; not for one a thousand times larger.
- **The rate-limiter test uses the real clock** (about half a second), because the .NET limiter
  does not accept a fake one. Everything else runs on a fake clock.
- **No automated test calls the live API.** It needs the secret and is rate limited, so that
  check was done by hand and recorded in the observations document.

**Not built, and would be next for a production service**

- Authentication and rate limiting on this service's own endpoint.
- Health checks, metrics and tracing (OpenTelemetry). Today there are only logs.
- An OpenAPI document.
- HTTPS configuration and a container image.

## AI assistance

Built with Claude Code, as the assignment permits.
