-- Executed once by the postgres entrypoint when the data volume is first initialized (SM-06, D87).
-- skillmatch_eval : isolated evaluation database, seeded only from data/synthetic/v1 by `skillmatch evaluate db prepare`.
-- The application and ordinary CLI commands refuse it; evaluation commands refuse every other database name.
-- On an existing volume, create it once with:
--   docker compose exec db psql -U skillmatch -d postgres -c "CREATE DATABASE skillmatch_eval OWNER skillmatch"
CREATE DATABASE skillmatch_eval OWNER skillmatch;
