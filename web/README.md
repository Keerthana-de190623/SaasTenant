# SaasTenant web

React 19 + TypeScript dashboard for the SaasTenant multi-tenant API.

## Commands

```powershell
npm install
npm run dev      # http://localhost:5173, proxies /api to https://localhost:7284
npm run build    # strict TypeScript check + production bundle
npm test         # Vitest unit tests
npm run lint
```

## Structure

- `src/lib/` — typed API client, token helpers, shared types.
- `src/app/` — TanStack Query client configuration.
- `src/features/auth/` — auth provider, login/register pages, route guard.
- `src/features/projects/` — tenant-scoped project list, form and API hooks.
- `src/components/` — shared app layout.
- `src/styles/` — Tailwind CSS v4 entry point.

The backend must be running for the app to work; see the root `README.md` and `docs/local-setup.md`.
