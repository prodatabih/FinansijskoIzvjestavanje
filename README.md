# Finansijsko izvještavanje (`FinIzv`)

Multi-tenant web aplikacija za računovodstvene servise: deterministički obračun zakonskih i mjesečnih finansijskih izvještaja (FBiH – FIA i RS – APIF), poslovne politike, AI analitika bez halucinacija i **MCP server** (`/mcp`) sa punim paritetom prava.

## Arhitektura (`skill-neapp`)

Jedan ASP.NET Core proces servira:
- **Web SPA (`wwwroot`)** — React 19, Vite, TypeScript, Tailwind CSS 4 (svijetla i tamna tema bez bljeska), TanStack Query, React Router, `date-fns`.
- **REST API (`/api/v1`)** — ASP.NET Core Identity (same-origin cookie), dinamički RBAC po permisijama, RFC 7807 `ProblemDetails` + `X-Correlation-Id`.
- **MCP Server (`/mcp`)** — `ModelContextProtocol.AspNetCore` (Stateless Streamable HTTP), lični Bearer tokeni (`finizvmcp_...`, SHA-256), ograničenje 60 poziva/min, `[NotForChat]` zaštita i automatski CI test pariteta.
- **Baza podataka** — PostgreSQL 16 + EF Core + nativni Row-Level Security (RLS).

## Pokretanje u razvoju

1. **Pokreni PostgreSQL:**
   ```bash
   docker compose up -d postgres
   ```
2. **Build frontenda (isporučuje u `src/FinIzv.Api/wwwroot`):**
   ```bash
   cd src/FinIzv.Web
   npm install
   npm run build
   ```
3. **Pokreni server:**
   ```bash
   dotnet run --project src/FinIzv.Api
   ```
   - Razvojni nalog (samo u `Development`): `admin@servis.local` / `Admin123!`
   - Pregled UI komponenti (samo u `Development` preko `npm run dev`): `/dizajn`

## Testovi (uključujući obavezni MCP test pariteta)

```bash
dotnet test FinIzv.slnx
```
