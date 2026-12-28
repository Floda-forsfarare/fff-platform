# FFF platform: architecture and rules

> Draft. The new .NET API of Floda Forsfarare, replacing the TypeScript API in `fff-api`, which stays
> live until the switch.

A modular monolith in vertical slices: ASP.NET Core minimal APIs on .NET 11, EF Core and Postgres.
A pure API: every screen lives in `fff-site`. Write everything as if this repository were public.

Read `docs/decisions-from-fff-api.md` before porting a feature: it holds the club's rules and what
the outside services taught us. Where it and this file differ, this file wins.

## Structure

```
src/
  Program.cs            startup: registers and maps every slice
  <Feature>/
    <Feature>Module.cs  service registration and route group
    <Feature>Telemetry.cs
    Endpoints/          routes, request and response types
    Core/               use cases, domain types, entities, interfaces to external services
    Infrastructure/     entity configuration, implementations of those interfaces
  Migrations/           generated: `dotnet ef migrations add <Name> --project src -o Migrations`
  Shared/               DbContext, Result, telemetry setup, helpers used by several slices
tests/<Feature>/        mirrors src/
```

- Dependencies point inwards: Endpoints -> Core <- Infrastructure. Core may use the `DbContext`, but
  no ASP.NET Core, HTTP or vendor SDK types.
- A slice uses another only through an interface published in that slice's Core, and refers to its
  data by id. It never touches the other's tables.
- `Shared/` holds no feature rules and depends on no slice. Duplicate a few lines before sharing.
- Leave out a layer that would be empty.
- `src/` is one project, so architecture tests enforce these boundaries.

## How a request flows

Endpoint -> use case -> domain, `DbContext`, external services -> `Result<T>` -> HTTP response.

- **Endpoints** bind, authorise, call one use case and map its result.
- **A use case** is one class with one public method. It only coordinates: parse, load, call the
  domain, save, return. Inject the `DbContext` directly; no repositories.
- **External services** sit behind small interfaces named for what Core needs. Vendor types and
  errors stop in Infrastructure.
- **Expected failures are return values:** `Result<T>`, our own union of a value and one or more
  errors, each with a stable code and a kind. One shared mapping turns the kind into an HTTP status.
- **Faults are exceptions,** caught in one place, logged, and answered with a bare 500.

## Domain model

Domain-driven, with a functional style inside. Guidelines, not law: prefer what is easier to read.

- **Behaviour lives with its data.** Before writing an `if`, loop or calculation in a use case, ask
  which type should own it, and consider creating one if it is missing.
- **Value objects** for values with rules, such as `Email`, `Money` or `Season`: immutable, and
  validated on creation. Use a plain `string` or `int` when there is no rule to protect.
- **Entities protect their state:** private setters, and methods named for what happens in the club.
- **Unions** when a value is exactly one of a few shapes. `switch` over every case without a default
  arm, so a new case breaks the build. Unions never reach the database or the HTTP contract.
- **Prefer expressions:** records, LINQ, `switch`, returning new values. A plain loop is fine when it
  reads better. No functional library.
- **No I/O in domain types:** pass in the time and data they need.
- **One word per concept,** in English. Keep the Swedish word when a translation would be unclear,
  such as `Personnummer`.

## Principles

1. **Simplest thing that holds.** Abstract for a real boundary or a second use, never in advance. No
   MediatR, AutoMapper or microservices. Ask before adding a NuGet package.
2. **Secure by default.** Every endpoint requires login unless marked anonymous. Webhooks and the
   scheduled job prove themselves with a signature or secret.
3. **The server decides.** Never trust a price, role or status from a client.
4. **The database guarantees consistency:** constraints and transactions, not a check followed by a
   write. Nothing that matters lives only in memory or on the container's disk.
5. **External calls can fail, hang or happen twice.** Set a timeout, make them repeatable, and never
   make one inside a transaction.
6. **Side effects that must happen go through the outbox.** Queueing adds a row to the shared
   `DbContext`, so the caller's `SaveChangesAsync` saves both or neither.

## Login and permissions

- Every member can have an account, on ASP.NET Core Identity. The board uses the same accounts.
- An account is not a member. One account can act for several, such as a parent for their children,
  and a member may have no account. Someone hiring the clubhouse needs none: a private link is enough.
- An account gets its members by a verified email address that is in the register. Losing membership
  removes the access, not only the label.
- Sign in with Google, an emailed code, or a password. The first sign-in always verifies the email
  address; a password is an option added after that. The board also needs a second factor.
- Passwords are handled by Identity, never by our own code: at least 12 characters, no rules about
  symbols, common ones refused. Limit attempts per account and per visitor address.
- The site holds a secure, `HttpOnly` session cookie. No tokens in browser storage.
- The answer to a login attempt never reveals whether an address belongs to a member.
- Three roles: member, group leader, board. Open by default to members: restrict an action only when
  it touches other people's data, money or keys.
- Permission is checked in the API on every request, for the action and for whose data it is.

## HTTP contract

- The contract is the generated OpenAPI document. `fff-site` generates its types from it, and a
  change here is made together with its caller there.
- Every endpoint declares its request, response and errors. Errors have one shape: a stable code, and
  Swedish text to show.
- Shape responses for the screen, with their own types. Never return an entity.

## Data

- One `SaveChangesAsync` per use case. Raw SQL only where locking or atomicity is the point, always
  parameterised.
- Read with `Select` and without tracking. No lazy loading. Every list query has a limit.
- Only EF Core migrations change the schema. CI runs them before the deploy (the image with
  `migrate`), so each must work with
  the version still running: add first, remove in a later release.

## Privacy

- Store only what is used, and give all personal data a deletion rule.
- Personnummer are needed only to register a member in IdrottsArenan. Keep them encrypted until that
  is confirmed, then delete them. Send them nowhere else.
- Never log personal data, request bodies or secrets. Types that hold personal data override
  `ToString()`, since a record prints its contents.
- No secrets, member data or internal links in code, tests or commits.
- **IdrottsArenan is the master of the member register.** Ours is a copy: never edit copied fields
  here, match on IdrottsArenan's own id, and remove whoever is gone from it. A sync that is empty or
  would remove unusually many stops and alerts. Only groups, roles and mail preferences are ours.

## Hosting

- One container in the EU that scales to zero when idle, behind a thin Cloudflare Worker that forwards
  requests and runs the schedule. The database is on Neon.
- Base image: `mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled-extra`. No shell, not root, and
  "extra" has the time zones and cultures that Swedish dates and sorting need.
- Keep startup fast: ReadyToRun and no network calls. No Native AOT while EF Core's support is
  experimental, but stay ready for it: source-generated JSON, and avoid reflection.
- Nothing runs after the response is sent, and nothing polls. Mail that cannot wait is sent from the
  outbox before answering; the scheduled job sends the rest. One exception: the answer to a request
  for a login code does not wait for the mail, since its time would tell who is a member. A shutdown
  waits for that mail instead, ten seconds at most.
- The scheduled job is an endpoint, never a timer, and is safe to run twice.
- Take the visitor's address only from the Worker's header, and refuse requests that bypass it.
- Only Infrastructure and the Worker know the host, so the application can move.

## Environments

- **Local:** Postgres in a container, external services faked (`ExternalServices:Fake`). Starts with the
  one command in `compose.yaml`, no secrets.
- **Test:** own database, made-up members, Stripe test mode. No real door keys, and mail only to an
  allowlist. Never copy production data here.
- **Production:** the real services.
- A merge to `main` deploys to test. A person starts the production deploy by hand, and it ships the
  same image that ran in test.
- Environments differ only in configuration and secrets. No code asks which one it runs in.

## Telemetry

- OpenTelemetry over OTLP to Grafana, set up once in `Shared/` with the standard instrumentation.
- Logs and metrics use Microsoft's source generators (`[LoggerMessage]`, `[Counter]`, `[Histogram]`),
  defined in the slice's telemetry file. A use case calls one named method per event; domain types
  emit nothing.
- Traces are automatic. Add a span only for work they cannot show, such as each mail in a batch.
- Metrics are named `fff.<feature>.<what>`. Tags take few, known values, never an id or free text.
- Never export URL query strings or SQL parameters. A shared processor masks personnummer and email
  addresses as a safety net.
- Telemetry never fails a request. The scheduled job reports every run, so silence can alert.

## Code

- Nullable on, warnings are errors. Classes are `sealed`. Async all the way, with `CancellationToken`.
- Time comes from `TimeProvider`. Instants are UTC; calendar days are `DateOnly` in Europe/Stockholm.
- `Money` holds whole kronor as an `int`.
- Typed options, validated at startup.
- Code, comments and logs in English, text for users in Swedish. Comments say why, not what.

## Tests

- **Domain:** value objects, entities and calculations, without a database. Most tests are here.
- **Slice:** HTTP request to a real Postgres (Testcontainers), with external services faked.
- **Architecture:** the boundaries under Structure.
- xUnit. Never mock the `DbContext`, use the in-memory provider or call a live service. A bug fix
  starts with a failing test.

Done means `dotnet build`, `dotnet format --verify-no-changes` and `dotnet test` all pass.
