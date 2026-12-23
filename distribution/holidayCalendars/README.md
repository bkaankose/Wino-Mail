# Public holiday calendars

`manifest.json` is the list behind Settings > Manage Accounts > (account) > Calendar > "Add additional calendar" > "Public holidays". The app reads it from `https://download.winomail.app/holidayCalendars/manifest.json`. Google hosts and maintains the calendars; Wino hosts only this list.

## Format

- `version`: the format version. An app refuses a version it does not know, so raise it only for a change that old apps cannot read (`HolidayCalendarManifest.SupportedVersion`).
- `languages`: the languages Google has, spelled as in its links (`pl`, `pt_br`). The app uses its own language when it is listed, otherwise `en`. Google writes a holiday in English when it has no translation.
- `countries`: `code` (ISO 3166-1 alpha-2; the app shows the country's name in its own language), `name` (English; also shown for a code the device does not know) and `url` (the Google Calendar ICS link with `{language}` where the language goes).

The app accepts only `https://calendar.google.com` links and ignores other entries. Use the `.official` calendars: the ones without it also list observances that are not days off.

## Publish

1. Check each link that you added or changed: with `en` in place of `{language}` it must return an ICS file. Google answers an unknown calendar with an error page.
2. Upload the file to the `wino-downloads` R2 bucket with the key `holidayCalendars/manifest.json`, the content type `application/json` and the header `Cache-Control: no-cache`, for example in the Cloudflare dashboard. [Local script environment](../../docs/local-script-environment.md) describes the bucket and its keys.
3. Purge the file from the Cloudflare cache when it replaces an older one, then open the address above.

Apps request the list again each time the page opens, and at the daily update of the holiday calendars. A country that is taken off the list keeps working for the accounts that have it.

## Test a list

A Debug build reads the list from this machine when `WINO_HOLIDAY_MANIFEST_URL` names a loopback address, for example `http://127.0.0.1:8080/manifest.json`.
