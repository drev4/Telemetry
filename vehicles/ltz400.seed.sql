-- Idempotent seed for vehicles/ltz400.yaml (apply after migrations). Keep in sync with the profile by hand.
-- Profile values are upserted so a resolved TODO reaches existing databases; usage data (last_done_*) is never touched.
INSERT INTO devices (id, vehicle_id, model, year, initial_engine_hours) VALUES
    ('ltz-01', 'ltz400', 'Suzuki LT-Z400', 2004, NULL), -- initial_engine_hours: TODO in profile
    ('sim-01', 'ltz400', 'Suzuki LT-Z400', 2004, NULL)  -- simulator default device (uv run simulator)
ON CONFLICT (id) DO UPDATE SET
    vehicle_id = EXCLUDED.vehicle_id,
    model = EXCLUDED.model,
    year = EXCLUDED.year,
    initial_engine_hours = EXCLUDED.initial_engine_hours;

INSERT INTO maintenance_items (device_id, name, interval_hours, interval_weighted) VALUES
    ('ltz-01', 'aceite',            NULL, true), -- PENDIENTE DE CONFIRMAR CON EL MANUAL CLYMER
    ('ltz-01', 'filtro_aceite',     NULL, true), -- PENDIENTE DE CONFIRMAR CON EL MANUAL CLYMER
    ('ltz-01', 'filtro_aire',       NULL, true), -- PENDIENTE DE CONFIRMAR CON EL MANUAL CLYMER
    ('ltz-01', 'bujia',             NULL, true), -- PENDIENTE DE CONFIRMAR CON EL MANUAL CLYMER
    ('ltz-01', 'holgura_valvulas',  NULL, true), -- PENDIENTE DE CONFIRMAR CON EL MANUAL CLYMER
    ('ltz-01', 'refrigerante',      NULL, true)  -- PENDIENTE DE CONFIRMAR CON EL MANUAL CLYMER
ON CONFLICT (device_id, name) DO UPDATE SET
    interval_hours = EXCLUDED.interval_hours,
    interval_weighted = EXCLUDED.interval_weighted;
