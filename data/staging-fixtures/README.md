# Staging fixtures

Synthetic catalog records for exercising the booking and dispatch flow on
staging before the real catalog exists. Every value here is invented: the
places are not real locations, the coordinates are rounded placeholders, and
the prices are round numbers chosen to make arithmetic easy to check by eye.

**Never load these into production.** They are named and worded so that a record
originating here is obvious at a glance in the console, the public site, or the
database. Real catalog data lives in `data/seeds/` and is not interchangeable
with this directory.

```bash
dotnet run --project src/Api -- import data/staging-fixtures [--dry-run]
```

The importer upserts by slug/code, so re-running changes nothing. Contents:

| File | Records |
|---|---|
| places.csv | `test-departure-hub` (departure), `test-mountain-stop`, `test-valley-stop` |
| drive_times.csv | hub → each stop |
| routes.csv | `test-day-trip` (day trip), `test-transfer` (transfer); both published |
| route_stops.csv | two stops on `test-day-trip` |
| price_matrix.csv | both routes × `sedan` / `minivan` / `suv4x4` |
| addons.csv | `test-child-seat`, `test-wifi` |

Prices are 100/200/300 GEL for the day trip and 50/80/120 GEL for the transfer.
A booking's total is therefore trivial to verify against the quote by hand.

To remove them from a staging database, delete by the `test-` slug prefix; the
importer never deletes records it did not create in the current run.
