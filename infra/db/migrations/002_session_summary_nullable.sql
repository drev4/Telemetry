-- 002: impacts is NULL while the impact threshold (vehicle profile alerts.impact_g) is TODO, or the session is still open.
-- engine_hours is already nullable in 001.
ALTER TABLE sessions ALTER COLUMN impacts DROP NOT NULL;
ALTER TABLE sessions ALTER COLUMN impacts DROP DEFAULT;
