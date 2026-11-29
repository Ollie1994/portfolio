# Portfolio

[![CI](https://github.com/Ollie1994/portfolio/actions/workflows/ci.yml/badge.svg)](https://github.com/Ollie1994/portfolio/actions/workflows/ci.yml)

Personal portfolio site. **Blazor WebAssembly** frontend, **Azure Functions** API, hosted on
Azure Static Web Apps and deployed by GitHub Actions. Runs at **$0**.

**Live:** https://ambitious-coast-0312a8e0f.7.azurestaticapps.net

## Architecture

```
Browser ──► Azure Static Web Apps (global CDN)
              ├── /*      Blazor WebAssembly client — C# compiled to WebAssembly
              └── /api/*  Azure Functions, .NET 8 isolated worker
```

Both are served from a single Static Web Apps resource, so the API is same-origin: no CORS
configuration and no API host to switch between local, preview and production.

| Project | Purpose |
|---|---|
| `src/Portfolio.Client` | Blazor WebAssembly UI |
| `src/Portfolio.Api` | HTTP-triggered Azure Functions (isolated worker) |
| `src/Portfolio.Shared` | DTOs and validation shared by both sides |
| `tests/Portfolio.Tests` | xUnit suite |

Dependency direction is `Client → Shared`, `Api → Shared`, `Tests → Shared, Api, Client`. Anything
crossing the HTTP boundary lives in `Shared`, so a change that breaks the contract breaks the
build rather than production.

**Function classes are adapters, not logic.** A function reads input, delegates to a plain
service, and maps the result to a status code. Business logic lives in ordinary classes that
construct with `new` in a test — no HTTP types, no Functions host, no Azure.

## Running locally

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0),
[Azure Functions Core Tools v4](https://learn.microsoft.com/azure/azure-functions/functions-run-local),
and the [SWA CLI](https://azure.github.io/static-web-apps-cli/). `swa start` needs **Node.js 18–22**:
it refuses a newer Node when it starts the Functions host.

```bash
dotnet build Portfolio.sln
dotnet test Portfolio.sln
dotnet format Portfolio.sln --verify-no-changes   # CI enforces this
```

For the full stack on one origin, as it behaves in production, use two terminals:

```bash
# terminal 1
dotnet watch --project src/Portfolio.Client run

# terminal 2
swa start
```

Then open <http://localhost:4280>. Calling the Functions host directly on `:7071` bypasses the
Static Web Apps routing layer and won't reflect production.

The Functions host needs `src/Portfolio.Api/local.settings.json`, which is not in the repository
(it is gitignored, as it is where local secrets would go). A fresh clone has to create it; nothing
in it is secret:

```json
{
  "IsEncrypted": false,
  "Values": {
    "AzureWebJobsStorage": "UseDevelopmentStorage=true",
    "FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated"
  }
}
```

No storage emulator is needed. That file points `AzureWebJobsStorage` at one
(`UseDevelopmentStorage=true`), but the API's only trigger is HTTP, which uses no storage:
`func start` serves `/api/contact` with no emulator running. With `--verbose`, the host's health
check then reports `Unable to access AzureWebJobsStorage` every 25 seconds or so; that is
harmless here, and requests are answered normally. A timer, queue or blob trigger would need
[Azurite](https://learn.microsoft.com/azure/storage/common/storage-use-azurite), but the free
tier supports none of those anyway.

## The contact endpoint

`/api/*` is anonymous and directly reachable, and everything in a WebAssembly client is public,
so the endpoint treats every request as hostile input:

- **Validation rules live in `Shared` and run on both sides.** The client's run gives immediate
  feedback; the API's is authoritative, because the client can be bypassed entirely.
- **Request bodies are bounded twice** — on the declared `Content-Length`, then again through a
  limited stream during deserialisation, since the declared length comes from the caller.
- **`Content-Type: application/json` is required.** A cross-site HTML form can post form-encoded
  or plain text without consent, but cannot set JSON without a preflight.
- **Line breaks are rejected in single-line fields**, removing email header injection as a class
  of bug regardless of how delivery is implemented. That means every kind, not only CR and LF:
  the Unicode line separators and next-line character too, which some mail software also breaks
  lines at.
- **Invisible characters can't stand in for content or disguise it.** A field with nothing a
  reader can see counts as blank: only whitespace, control or zero-width characters, the
  characters Unicode marks to be ignored on screen, or accents with no letter under them. The
  message's minimum counts characters as a reader sees them, so a letter with its accents is one,
  an emoji is one, and nothing invisible counts. Control characters are rejected (tabs and line
  breaks are allowed in a message), and so are direction overrides, which can make a link or a
  name read differently, hidden "tag" text other than the England, Scotland and Wales flag emoji,
  and variation selectors anywhere but straight after a character they apply to (emoji or text
  style after any visible character, the ideographic ones after a Chinese or Japanese character,
  Mongolian's after a Mongolian letter), since each can carry a hidden byte. A name may hold
  whitespace, the joiners some scripts and emoji need, and those variation selectors, but no other
  invisible character, and at most four accents on one letter. An email address may hold no
  invisible character at all, and the part after the @ only ASCII and the accented Latin letters
  European and Vietnamese domains use, so a lookalike domain, such as one with a Cyrillic "о", a
  dotless "ı", or a dot above an "i" or a capital "I" (where it shows nothing once the domain is
  lowercased) in it, is refused. Emoji, including ones newer than the runtime, accented letters
  and Swedish domains still pass; the three tag flags do not in a name. Characters are checked
  whole, so those beyond the basic range, which arrive as two halves, are checked too.
- **A honeypot field** catches naive bots, which fill every field: their submissions report
  success and are discarded. The response doesn't hide the field, which is in the public form
  anyway, labelled "Leave this empty"; it filters bots that don't look, and isn't a secret.

**Submissions are delivered to Application Insights as structured logs, not by email.** Azure
Communication Services bills per message with no free allowance, which would make an anonymous
public endpoint a billable amplifier, and SendGrid withdrew its free tier in 2025. Application
Insights has a 5 GB/month free grant and a hard daily ingestion cap, so abuse costs availability
rather than money. The email address is published on the site as well, so the form is a
convenience rather than the only channel.

### Reading submissions

Application Insights → Logs. Each submission is one trace whose message ends in a JSON payload:

```kusto
traces
| where message startswith "Contact submission received:"
| order by timestamp desc
| extend payload = parse_json(substring(message, indexof(message, "{")))
| project sent  = format_datetime(datetime_utc_to_local(timestamp, "Europe/Stockholm"), "yyyy-MM-dd HH:mm:ss"),
          name  = tostring(payload.Name),
          email = tostring(payload.Email),
          body  = tostring(payload.Message),
          timestamp
```

`timestamp` is stored in UTC, which is one hour behind Swedish time in winter and two in summer.
The query converts it rather than the API, so what is stored stays UTC. `sent` is text on
purpose: the portal's display time zone setting converts date columns, and would shift an
already converted date a second time. The real `timestamp` stays as the last column: the results
are sorted by it, and it is the one to sort by in the portal, since sorting `sent` sorts text.
It also tells apart the hour that happens twice when the clocks go back in October. Telemetry
takes a few minutes to appear, so set the time range wide enough.

### Messages caught by the honeypot

A message that fills in the hidden honeypot field is thrown away, and the sender is still told it
was sent. Nothing of it is stored, but each leaves one trace saying whether the rest was valid:

```kusto
traces
| where message startswith "Contact submission discarded by honeypot."
| summarize caught = count(), complete = countif(message endswith "valid: True")
    by day = format_datetime(startofday(datetime_utc_to_local(timestamp, "Europe/Stockholm")), "yyyy-MM-dd")
| order by day desc
```

`complete` counts the ones that came through the form with every field valid: a bot driving a
browser, or a person whose browser or password manager filled the hidden field. The trace cannot
tell which. The form refuses to send an invalid message, so the rest called the API directly. On a
site this quiet, more than the odd complete one is worth looking into: the honeypot may be catching
people, and their messages cannot be recovered.

## Constraints

**Everything targets `net8.0`, which reached end of support on 10 November 2026.** The move to
.NET 10, the current LTS, is [#28](https://github.com/Ollie1994/portfolio/issues/28). Static Web
Apps now lists `dotnet-isolated:10.0` for managed functions, but Azure rejects an API deployed on
it with no detail. A minimal API with none of this project's code fails the same way, and deploys
on .NET 8, so the fault is on Azure's side
([#41](https://github.com/Ollie1994/portfolio/pull/41), [#42](https://github.com/Ollie1994/portfolio/pull/42)).
Until it deploys, the site stays on .NET 8 and gets no more security fixes for it. .NET 9 was
considered and rejected: its support ended on the same day as .NET 8's. The `<TargetFramework>`
in the API and the `apiRuntime` in `staticwebapp.config.json` must always match.

**Managed functions rather than bring-your-own.** Managed functions keep the site on the free
tier with one deployment pipeline and working PR preview environments. Bringing your own
Function App allows any runtime and non-HTTP triggers, but requires the paid Standard plan and
loses API support in preview environments.

## Code quality

Enforced by the build rather than by convention:

- `Directory.Build.props` sets `TreatWarningsAsErrors` and runs the .NET analyzers at
  `latest-recommended`
- `Directory.Packages.props` holds every NuGet version centrally; `PackageReference` entries
  carry no `Version`
- `.editorconfig` holds style, naming and the documented analyzer suppressions: two for the
  whole solution, and two scoped to the tests

A change reaches `main` through a pull request with `Build and Test` passing, as a branch ruleset
requires. The repository's admin role may bypass it, and the branch need not be up to date with
`main` first. CI runs build, tests, a check that the site's JavaScript parses, a formatting check
and a vulnerable-package scan. The tests run twice: with culture data, as the API runs, and without
it, as the browser runs the client, since the validation code shared by both must give the same
answer either way. Tests also check that each copy of the .NET version the build, the hosting and
the tooling read agrees with the API's: the hosting config, the local tooling config, `global.json`,
the workflows and the framework's own packages; the ".NET 8" text on the pages is not checked. Every
job has a timeout, so a hung run can't hold up deploys for hours. Every pull request into `main`
gets its own preview environment, up to the free tier's three at a time, except Dependabot's and
those from forks: runs for them can't use the deployment token, to deploy a preview or to remove
one.

**A known vulnerability in a package the site's projects reference directly fails the build**,
everywhere: CI, the deploy and local builds. The restore step checks each of those packages against
published advisories, and warnings are errors. So none of them is deployed while it has a known
vulnerability; merging Dependabot's security pull request unblocks the build. If the advisory data
can't be fetched, the build stops too rather than going ahead unchecked. When no fix is available
yet, or the fix is a major version Dependabot is told to skip, a `NuGetAuditSuppress` entry for that
one advisory in `Directory.Build.props`, with the reason and a date to look again, lets builds
through. With .NET 8 out of support, that is the expected way out for an advisory against a
framework package: Microsoft no longer publishes fixed 8.0 versions.

Two kinds of package are outside that check: packages pulled in indirectly, which restore doesn't
audit (`NuGetAuditMode` is set to `direct` in `Directory.Build.props`, rather than left to the
SDK, whose default changes to `all` on .NET 10), and the extensions the Functions SDK generates a
separate project for during the API build. The CI scan lists both, and a finding there shows as a
warning on the run rather than failing it. An advisory suppressed on purpose is listed in the log
but not warned about, so a deliberate suppression doesn't hide the next real finding.

After every deploy, to production or to a preview, the deploy workflow checks the site it just
deployed rather than trusting the deploy step's success. It checks that a page and a deep link serve
the app with a `Content-Security-Policy` header (the site's security headers all come from
`staticwebapp.config.json`, so one shows the file took effect), that the content is from this
deploy, that an unknown address answers 404, that the site's own scripts (`wwwroot/js`) are served,
and that the API rejects an invalid message with the expected field errors and its own `nosniff` and
`no-store` headers. It never sends a valid message, since that would be logged as a real submission.

## Security headers

`staticwebapp.config.json` sets a Content Security Policy with no `unsafe-inline`, plus
`X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy`, `X-Frame-Options` and HSTS.
The API sets its own `X-Content-Type-Options` and `Cache-Control: no-store`, since those headers
don't reach `/api/*`, and `host.json` stops the Functions host adding Application Insights'
`Request-Context` header, which would name the telemetry resource to anyone who asks.

`/index.html` redirects to `/`, so the home page has one address rather than a second one that
showed "Page not found". The deploy check verifies the redirect and the missing `Request-Context`
header after every deploy.

Static Web Apps' built-in sign-in (`/.auth/login/github` and other providers) stays reachable,
though nothing here uses it. On the Free plan it can't be switched off: a route that answers 404
for a provider's path is the documented way, but routes match case-sensitively and the sign-in
handler doesn't, so `/.auth/login/GitHub` still reached GitHub's login past such a route, and a
wildcard route on `/.auth` is ignored (both measured). It grants nothing, because no route
requires a role and the API is anonymous. A route that ever requires one means dealing with
sign-in first.

## Cost

Runs at **$0** on the Static Web Apps free tier: 100 GB bandwidth/month, 250 MB storage per
environment, 1,000,000 function executions/month. Bandwidth has no overage billing — serving
pauses rather than charging. Application Insights bills separately but has a 5 GB/month free
grant with a daily ingestion cap set, so it stops collecting rather than invoicing.
