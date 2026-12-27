# teams-sync

**English** | [Deutsch](README.de.md)

<img src="icon/teams-sync-256.png" width="96" align="right" alt="Program icon">

Mirrors an Outlook/Teams calendar (published ICS link) into a Google calendar.
C# (.NET 8, Windows Forms), a single file of about 500 KB. It has a window for setup; the sync itself
is done by a scheduled task every few minutes.

Window, messages, and log are available in English and German (since 1.4). The language follows the
Windows display language: German on German Windows, English everywhere else.

## Window

Double-click `teams-sync.exe` to open the window. The working folder is the folder of the EXE
(for another folder: `--gui --folder <path>`).

- **Source:** enter the ICS address; "Check" loads the feed and counts events, series, and single occurrences.
- **Google account:** "Client file…" imports the `client_secret.json` (OAuth client of type
  "Desktop app"). "Sign in…" opens your browser and receives the redirect at
  `http://127.0.0.1:<free port>/` (loopback with PKCE). The result is saved to `token.json`.
- **Target calendar:** choose from all calendars your account can write to; "New calendar…" creates
  one. Using the primary calendar or changing the calendar needs a confirmation.
- **Reminder:** "Notify before events" on = notification the given number of minutes before the start
  (0–999, digits only, 0 = at the start), off = no reminder. Applies to timed events
  without a reminder in the feed (`erinnerungMinuten`); all-day events and lists of several times can only be set in
  `teams-sync.json`. If it contains several values, they are kept as long as you do not change the field.
- **Schedule:** shows the state of the scheduled task "Teams-Sync"; "Set up…" creates it with
  `schtasks` (as SYSTEM, interval of your choice, asks for administrator rights).
- **Sprache / Language:** Automatic, Deutsch, or English. Takes effect immediately and is saved right away.
- **Dry run** uses the values in the window without saving them; **Sync now** saves them first.
- `teams-sync.json` is updated, not rebuilt: unknown fields are kept, and the
  previous version is saved next to it as `.alt`.

## Running without the window

```
teams-sync.exe --sync [--folder <path>] [--dry-run] [--cleanup] [--language auto|de|en]
```

- Without arguments, the sync runs automatically when the program is started by SYSTEM or from a
  non-interactive session (scheduled task, SSH). `--dry-run` and `--cleanup` also switch
  to the sync.
- `--folder`: folder with `teams-sync.json`, token, and log (default: folder of the EXE)
- `--dry-run`: only read and show what would happen; writes neither to Google nor to the log
- `--cleanup`: turns off delete protection – deletes everything in the target calendar that is not in the feed,
  including events that were not created by the sync
- `--language`: language for this run; overrides the `sprache` field
- The German spellings `--ordner`, `--trocken`, `--aufraeumen`, `--sprache`, and `--hilfe` work as well.
- Exit code: 0 OK, 1 some events failed, 2 aborted, 3 already running
- The EXE is a Windows application: when started from cmd/PowerShell, the console does not wait for it.
  The output still appears, and the result is in `sync.log`.

## Setup

You need Windows x64 and the .NET Desktop Runtime 8 or later.

### 1. Publish the Outlook calendar

In Outlook on the web: **Settings → Calendar → Shared calendars → Publish a calendar**. Choose the calendar and
the level of detail, select **Publish**, and copy the **ICS** link. Anyone who has this link can read the calendar,
so keep it private. Your organization may have turned off publishing.

### 2. Create a Google OAuth client

In the [Google Cloud console](https://console.cloud.google.com/):

1. Create a project.
2. **APIs & Services → Library**: find **Google Calendar API** and select **Enable**.
3. **Google Auth platform → Branding**: if the platform is not configured yet, select **Get started** and enter the app name,
   the audience, and a contact address. A private Google account needs the audience **External**.
4. **Google Auth platform → Audience**: while the publishing status is **Testing**, add your own account under
   **Test users**. Note that Google expires sign-ins of apps in testing
   [after 7 days](https://developers.google.com/identity/protocols/oauth2#expiration); with **Publish app** (status
   "In production") this limit does not apply. Google may then show a warning about an unverified app when you sign in.
5. **Google Auth platform → Clients → Create client**: application type **Desktop app**, select **Create**, and
   download the JSON file (`client_secret.json`).

### 3. Set up teams-sync

Put `teams-sync.exe` in its own folder and start it. Enter the ICS address, load the client file, sign in,
choose the target calendar, and save. Try "Dry run" first; then use "Set up…" to create the scheduled task.

Without the window: copy `teams-sync.beispiel.json` to `teams-sync.json` and fill it in. The field names are
German in every language:

| Field | Meaning |
|---|---|
| `icsUrl` | published ICS link |
| `kalenderId` | ID of the Google calendar |
| `zeitzone` | time zone, for example `America/New_York` (default `Europe/Berlin`) |
| `token`, `clientSecret`, `log` | file names, relative to the folder or absolute |
| `loeschSchutzProzent` | delete protection: below this percentage (feed compared with Google), nothing is deleted |
| `pauseMs` | pause between write requests |
| `erinnerungMinuten` | reminder for events without VALARM in the feed, minutes before the start (number or list, `[]` = none, missing = default of the Google calendar) |
| `erinnerungGanztagMinuten` | the same for all-day events |
| `erinnerungenAusFeed` | copy VALARM blocks from the feed (default `true`) |
| `sprache` | language: `auto` (default), `de`, or `en` |

With `auto`, the scheduled task uses the display language of the SYSTEM account, which can differ from yours.
If you want the log in a certain language, choose it in the window.

`token.json` may contain `client_id`/`client_secret` itself; otherwise `client_secret.json`
is read (format `installed` or `web`). **Token, client secret, and `teams-sync.json` never belong
in the repository** – they are listed in `.gitignore`. The EXE itself contains no credentials.

## How the sync works

- Every Google event carries a fingerprint of its content (`extendedProperties.private.tsHash`); only
  changed events are written. Outlook sets a new `DTSTAMP` on every download, so it cannot be used for this.
- **Only events created by the sync itself are deleted** when they are no longer in the
  feed. Your own events in the target calendar are left alone (except with `--cleanup`), so
  choosing the primary calendar by accident does no harm.
- The event list is read completely, including deleted events.
- Series: the main event stays the main event, `RECURRENCE-ID` becomes an exception or a cancellation,
  `EXDATE`/`RDATE` are copied.
- Rate limits (403/429/5xx): waits and retries up to six times.
- Delete protection: if the feed is empty or much smaller than the Google calendar, nothing is deleted.
- Language and region settings do not affect what is written to Google: switching the language never rewrites or duplicates events.
- The log is rotated at 5 MB (`sync.log.1`).

## Reminders (since 1.2)

**Outlook/Exchange publishes calendars without reminders** – the ICS link contains no
`VALARM` blocks, no matter what is set in Outlook. Up to 1.1, teams-sync therefore set no
reminder at all; Google used the default of the target calendar, which is empty for new calendars.

- If the feed contains a `VALARM` (sources other than Outlook), it is copied: DISPLAY/AUDIO →
  notification, EMAIL → email. `TRIGGER` can be relative (including `RELATED=END` and weeks) or absolute.
  Google cannot show reminders after the start of an event, so they are dropped; at most 5 per event.
- Events without `VALARM` get `erinnerungMinuten` or `erinnerungGanztagMinuten`, for example
  `"erinnerungMinuten": 15` (like Outlook's default) and `"erinnerungGanztagMinuten": []`.
- Without these fields, 1.2 behaves like 1.1: nothing is rewritten, the default of the Google calendar applies.
- Since 1.3, `erinnerungMinuten` can also be set in the window ("Notify before events").
- The reminder is part of the fingerprint: after you change the setting, the next run
  rewrites all affected events once.

About the Google API: in the `recurrence` field, the rule needs the prefix `RRULE:` and `UNTIL` must look like
`…T000000Z`. A calendar with very many events can often only be deleted after several DELETE requests
(HTTP 503, but each attempt removes a few thousand events).

## Files

| File | Contents |
|---|---|
| `Einstieg.cs` | start: window or sync |
| `Program.cs` | ICS parser and sync |
| `GoogleKonto.cs` | Google sign-in (OAuth loopback + PKCE), token refresh, calendar list, new calendar |
| `Fenster.cs` | window |
| `Sprache.cs` | language selection and English texts |
| `icon/` | program icon (16–256 px, each size drawn separately), created with `python icon/erzeuge-icon.py` (Pillow) |

## Build

```
dotnet publish -c Release -o dist
```

`RollForward=Major` is set, so the EXE also runs with newer .NET versions (Windows Desktop Runtime required).

## More documentation

- [CHANGELOG.md](CHANGELOG.md) – changes in each version
- [docs/entwicklung.md](docs/entwicklung.md) – technical notes, pitfalls, updating on a server, tests (in German)
- `tests/oberflaeche-test.ps1` – window test (no Google access); `tests/sprache-test.ps1` – checks that all texts are translated

## License

MIT, see [LICENSE](LICENSE).
