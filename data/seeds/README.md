# Catalog seed files

These CSVs are loaded by the idempotent catalog importer — records are upserted
by slug/code, so the importer can run repeatedly as the data evolves.

```bash
# via CLI (database must be migrated, e.g. dev API has run once):
dotnet run --project src/Api -- import data/seeds [--dry-run]

# via API (any subset of files, dryRun=true to validate only):
POST /api/v1/admin/catalog/import   (multipart form, admin only)
```

Conventions:

- Header row is required; column order does not matter.
- Multi-value cells (`tags`, `image_files`) are pipe-separated: `nature|unesco`.
- Quote a value if it contains commas, quotes, or line breaks (`"Long, note"`).
- `four_wd`, `published`, `active` are `0` or `1`.
- Months are numbers 1–12, empty = all year. Seasons may wrap the new year.
- Prices are GEL decimals with at most 2 decimal places (`350` or `350.50`);
  they are stored as integer tetri.
- `vehicle_class` must be one of: `sedan`, `minivan`, `suv4x4`.
- `image_files` entries are object keys in the media bucket (from the admin
  image upload), not URLs.

File load order is handled by the importer (places → drive times → routes →
stops → prices); a file can reference slugs defined in the same run.

TODO(lasha): fill with real data — ~40 places, drive times, 6 routes + stops,
draft price matrix, add-ons.
