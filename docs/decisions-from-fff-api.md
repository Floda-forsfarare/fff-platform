# Decisions carried over from fff-api

What the TypeScript API (`fff-api`, a Cloudflare Worker) taught us, summarised for building the .NET
version. Written on 2026-12-25 from its code, comments, tests and migrations. Its own decision log
(`DECISIONS.md`) is kept outside the repository and was not available, so reasons may be missing.

**Keep** = build it this way again. **Change** = decided differently now. **Check** = confirm first.

## Membership and prices

- **Keep:** A season is a calendar year. The next one goes on sale on 1 December, and whoever joins in
  December gets the rest of that month free.
- **Keep:** Age is the season minus the birth year, never the exact birthday.
- **Keep:** All dates that decide something are in Europe/Stockholm. Servers run in UTC, so the first
  hour of a Swedish month otherwise lands in the wrong one.
- **Keep:** Every price is calculated on the server from `PriceList` in the code, where a missing price
  does not compile. A price is stored at signup and never recalculated.
- **Keep:** At most 8 people per household. Under 18 needs a guardian's name and contact details.
  From 18, an email address of one's own.
- **Check** all amounts and limits with the board. In the code: adult 450, junior 300 (at most 19),
  pensioner 300 (at least 65), family 600. Gym for the season: 800, junior half price, free under 12.
- **Change:** Signup is closed until `Membership:SignupOpen` is set. Open it only when login
  and the export to IdrottsArenan exist.

## Personal data

- **Change:** Personnummer are deleted once the member is registered in IdrottsArenan.
- **Change:** The people in a signup are deleted after a whole calendar year without membership, as the
  site's privacy policy promises. What was paid (the signup's fee lines and total, and its payments) is
  kept for seven years, as the bookkeeping law requires. The fee lines name those with gym access or a
  competition licence, and those names stay with them. The board clears its own spreadsheet.
- **Keep:** Until then they are sealed with AES-256-GCM, with the person's id as authenticated
  context, so a value copied to another row does not open. A version prefix allows a new key.
- **Keep:** Twelve digits only, since ten do not give the century. Checksum and date are verified, and
  samordningsnummer are accepted.
- **Keep:** Phone numbers are stored in one form: digits, country code first, no plus. Swish and the
  bank report payers that way. Anything not recognised is kept as typed and then judged.
- **Keep:** Error texts from outside services may quote the member back, so they are masked before
  they are logged, stored or sent on.

## Payment

- **Keep:** The provider's webhook decides that something is paid, never the browser's return page.
- **Keep:** The checkout id is a unique key in the database. That is what makes a repeated webhook
  harmless, not a check before the write.
- **Change:** The payment, the receipt in the mail queue and everything else it leads to are saved in
  one transaction with the household locked. That replaces the old hold and its 503. What then fails
  outside is retried by the hourly job, and never fails the webhook.
- **Keep:** Create the checkout first and the database rows after, so a provider failure leaves nothing
  behind. Delete unpaid signups after four days: webhooks can be up to three days late.
- **Keep:** Verify the signature against the raw body, and ignore test events in live mode and the
  reverse. A paid amount that differs from the signup alerts a person.
- **Keep:** Pin the provider's API version. The webhook endpoint must use the same one.
- **Change:** Use Stripe's official .NET library instead of our own calls.
- **Change:** Payment is by card only. The old API could also take Swish and bankgiro by hand.

## Clubhouse keys (Parakey)

- **Keep:** Every member gets a key, gym or not. One key per email address and season: a child without
  an address shares the key of whoever signed up.
- **Keep:** Always look a key up before creating it. Creating is not repeatable; revoking is.
- **Keep:** The key's alias tag is what the lookup finds: `<club>-<season>-m<first 12 hex digits of the
  SHA-256 of the lowercased address>`. Same format in .NET, or members with a key get a second one.
- **Change:** A key is ordered in the same transaction as the payment, and one that fails is tried again
  every hour. After three attempts it reaches a person. The old API tried twice and then left it.
- **Later:** A key follows from being a member in the register for the season, not from a signup in our
  form. Leaving the club revokes it. Both need the register.
- **Keep:** Never use Parakey's batch, sync or filter-delete endpoints. A loose filter could delete
  real members' keys.
- **Keep:** Set no dates on a key. The season's dates are on the access in Parakey, which refuses keys
  with dates of their own. Every season has an access of its own in `Parakey:Accesses`: add the next
  one before 1 December.
- **Keep:** An allowlist decides who can get a key while testing. Without one, made-up signups create
  real keys to a real door. `ClubhouseKeys:AllowedEmails` is empty by default, which is nobody. Keys
  held back by it are created once it allows them. Before setting "everyone" where signups have been
  paid, park the unfinished rows of addresses whose key the board made by hand: set `next_attempt_at` to
  9999-01-01. Do not delete them, since a later signup with the address would order the key again. A key
  made by hand has no alias tag, so the member would get a second one. For
  an address with such a key and no row, add a parked row, in lowercase, before it can sign up.
- **Keep:** One time limit for the whole key step. A call that was given up on may still have created
  the key, so the next attempt looks first, and the alert says "may not have been created".
- **Keep:** Before revoking a shared key, check that nobody else who holds it should keep access.
- **Watch out:** The lookup puts the member's email address in the URL. Keep it out of traces.

## Mail

- **Keep:** Use cases only queue mail. The outbox row's id is also the provider's idempotency key, so
  a message sent twice is delivered once.
- **Keep:** Messages are claimed with `FOR UPDATE SKIP LOCKED` and leased for a limited time. No lock
  is held while the provider is called.
- **Keep:** Three kinds of failure: try again with a growing delay (at most 8 attempts), give up at once
  (a bad address), or pause everything (quota or a domain not verified) without using up attempts.
- **Keep:** Render the mail from stored data at each attempt. Give both text and HTML, with every
  value escaped and the logo inside the mail. Delete settled mail after 30 days.
- **Keep:** A daily budget of 95, just under Resend Free's 100.
- **Change:** Mail to many now goes through the API, with a quota of its own so it never blocks receipts.
- **Watch out:** Make a new message due at once, not by the database's clock. A small difference
  between clocks otherwise leaves it for the next hourly run.

## Fault reports: the only part in use

- **Keep:** Anyone may report, and only "what needs doing" is required. Up to 3 photos of 10 MB, as JPEG,
  PNG or WebP, recognised by their first bytes and never by what the browser claims.
- **Keep:** A robot check (Turnstile) and a rate limit. The limit is checked before the form is read, and
  the photos before the robot check, since each token works only once.
- **Keep:** The board's spreadsheet holds the status, and the site's list is read from it. The board may
  add rows of its own. The database keeps the report as it was sent.
- **Keep:** The page hides reports that are "Dold" or "Åtgärdad", or that have "Nej" under "Visas på
  sidan". It never shows the reporter's name, email or photos.
- **Keep:** Name and email are deleted after 360 days, just inside the privacy policy's year. Photos
  have the same limit in R2.
- **Keep:** If Google does not answer, the report is still saved and mailed, and the scheduled job writes
  the row later. A person is alerted once, after a day.
- **Keep:** Spreadsheet values are written RAW, so nothing a visitor types can run as a formula.
- **At the switch:** Take over the existing `fault_report` rows, the R2 photos, and the photo addresses
  already sent in mails and written in the spreadsheet.

## Platform

- **Keep:** Rules separated from outside services behind interfaces. It worked well and is the base for
  the new structure.
- **Keep:** Migrations run in CI before a deploy, one run at a time, on the direct database connection
  and not the pooled one. They must work with the code still running.
- **Keep:** Only the hourly job polls. More often keeps Neon awake past its free hours. It logs every
  run, and an alert fires when it goes quiet.
- **Keep:** No preview of the API in pull requests: it would run with production's secrets.
- **Keep:** Secrets are never in the repository. That includes the gym's door code and its booking link,
  which only members may have.
- **Keep:** A missing setting stops everything with a log line that names it.
- **Keep:** The form's limit of 10 attempts a minute, per visitor address and per email address.
- **Change:** One application in a container instead of a Worker. The Worker's connection per request,
  hand-written log exporter and 10 ms CPU limit go away with it.
- **Change:** EF Core migrations replace the SQL files, in a new, empty database. At the switch the rows of
  `fault_report` are copied over; everything else there is test data.
- **Change:** Test against real Postgres only. The old API also had SQLite and in-memory stores.

## IdrottsArenan

- **Keep:** Registering a member never holds up a signup. It is queued and retried, and data that is
  refused is left for a person.
- **Change:** IdrottsArenan is the master of the register, and our database holds a copy.
- **Check:** Its API was open only to system suppliers when the old code was written, and not to single
  clubs. Until that changes: import the export file, and register new members by hand.
