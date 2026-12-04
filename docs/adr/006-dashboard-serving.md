# ADR 006 — Dashboard serving

- Status: accepted
- Date: 2026-12-04

## Context

The dashboard (React SPA) needs the HTTP API and the SignalR hub, a base map, and must not expose ride tracks
(they start and end at home) while track trimming does not exist.

## Decision

- **Same origin**: nginx serves the build and proxies `/api/` and `/hubs/` (with WebSocket upgrade) to `api:8080`.
  Vite's dev server proxies the same paths to `127.0.0.1:${API_PORT}`. No CORS and no API URL baked into the bundle.
- **Localhost only**: the dashboard port is bound to `127.0.0.1`, like the API.
- **Base map from OpenFreeMap** (vector tiles, dark style, no API key), defined in one constant. OSM's own tile
  servers discourage app traffic.

## Consequences

- OpenFreeMap has no SLA and sees which map area is viewed; swapping the provider is a one-line change.
- Exposing the dashboard beyond localhost needs track trimming and read auth first.
