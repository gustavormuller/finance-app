# 042 — A restart of the API does not look like a sign-out

## Goal

Restarting the API leaves the owner where they were, without going through Google again.

## Why now

The owner asked, on 2026-12-31, for a cache of the sign-in, since every restart ended on the login page. The session was never lost: the cookie lasts 14 days and its keys are on disk (002), and a cookie issued before a restart is accepted after it. The page is what gave up. It read "the API does not answer" as "nobody is signed in", went to `/login`, and `/login` never asked again.

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | `GET /api/auth/me` fails with anything but a 401 | Nobody knows who is signed in, so the page stays at its address, says the server does not answer and asks again every 2 seconds. Only a 401 goes to `/login`. |
| 2 | It fails when the user was already known | The page stays on screen. Each of its own requests reports its own failure. |
| 3 | `/login` with a valid session | Goes to `/`, unless the address carries an `error` or a `notice` to read. |
| 4 | Caching the session anywhere else | No. The signed cookie already is the session: nothing is kept on the server, so nothing is lost with it. |

**Amends 002**: `/login` is no longer the answer to an API that cannot be reached.

## Out of scope

- How long the session lasts (14 days, renewed by use)

## Data model changes

None.

## API surface

None.

## UI behaviour

- "Não foi possível falar com o servidor. Tentando de novo…" in place of a protected page, until the API answers

## Test plan

### Unit

1. An API that does not answer shows the message and keeps the address; the page appears once it answers
2. A 401 after such a failure goes to `/login`

### End-to-end

3. With the API down, a signed-in page reloads into the message and comes back by itself
4. `/login` sends a signed-in visitor to `/`, and stays when it has an error to explain

## End-to-end verification

1. `bash scripts/verify.sh` and the E2E suite
2. A cookie issued before a restart of the API is accepted after it
