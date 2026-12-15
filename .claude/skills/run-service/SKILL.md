---
name: run-service
description: Start the Inventory API locally and call GET /api/inventory/categories against the real upstream. Use when asked to run, start or smoke-test the service, or to check a change against live data rather than the tests.
---

# Run the service locally

The tests never touch the network. Running the service is the only way to see the real upstream,
so do it only when the user asks for a live check.

## 1. Check configuration without revealing it

The service needs `InventoryApi:BaseUrl` and `InventoryApi:ApiKey`, from user secrets or from the
environment variables `InventoryApi__BaseUrl` / `InventoryApi__ApiKey`.

- Never print, echo, log or paste either value. Do not run `dotnet user-secrets list`.
- If they are missing, the app refuses to start and names the missing one. Tell the user to set
  them (README, "Configure the upstream API"); do not ask them to paste the key into the chat.

## 2. Start it in the background

```bash
dotnet run --project src/Inventory.Api
```

Run it with `run_in_background`. It is ready when the log shows `Now listening on: http://localhost:5242`.

## 3. Call the endpoint

```bash
curl -s -w "\nHTTP %{http_code} in %{time_total}s\n" http://localhost:5242/api/inventory/categories
```

- The **first call takes about 11 seconds**: 8 requests against a limit of 5 per 10 s. That is
  expected, not a hang. Later calls within 5 minutes come from the cache and take milliseconds.
- Do not loop calls quickly: the upstream rate limit is shared with whatever else uses the key.

## 4. Check the result

Compare with the reference figures in `docs/upstream-observations.md`: 157 records, 136 available,
21 excluded, 5 categories (Discontinued is omitted). Per category, `availableRecordCount` and
`totalInventoryValue` should match the table there exactly. A difference means either the upstream
changed or the change under test broke something; say which you think it is and why.

An error comes back as `application/problem+json`; the README's endpoint section maps each status
(502, 503, 504) to its cause.

## 5. Stop it

Stop the background process when done. Leave nothing listening on 5242.
