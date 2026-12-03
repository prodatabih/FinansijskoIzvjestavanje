# Finansijsko izvještavanje (`FinIzv`)

Multi-tenant platforma za finansijsko izvještavanje (FBiH – FIA i RS – APIF), analitiku i MCP integraciju sa AI klijentima.

- **Backend:** ASP.NET Core **8.0 LTS** (`net8.0`), EF Core 8, ASP.NET Core Identity, PostgreSQL 16 sa nativnim Row-Level Security (RLS) politikama, Stateless Streamable HTTP MCP server (`/mcp`).
- **Frontend:** React 19, TypeScript, Vite, Tailwind CSS 4, TanStack Query (ugrađen u isti proces pod `src/FinIzv.Api/wwwroot`).
- **Standard:** Strogi *Zero-Hallucination Math* princip — sve finansijske obračune radi deterministički backend; puni MCP paritet provjeren CI testom.

---

## Pokretanje u Visual Studio 2022 (Windows)

### 1. Preduslovi
1. **Visual Studio 2022** (verzija `17.8` ili novija) sa workload-om **ASP.NET and web development** (uključuje **.NET 8.0 SDK**).
2. **Node.js 20 ili 22 LTS** (`https://nodejs.org`) — potreban da Visual Studio automatski izgradi React frontend pri prvom Build-u.
3. **PostgreSQL 16** — najlakše preko **Docker Desktop-a** (`docker compose up -d`), ili lokalno instaliran PostgreSQL 16 na Windows-u.

### 2. Preuzimanje projekta
```bash
git clone https://github.com/prodatabih/FinansijskoIzvjestavanje.git
cd FinansijskoIzvjestavanje
```

### 3. Pokretanje PostgreSQL baze podataka

**Opcija A — Docker Desktop (preporučeno, 1 komanda):**
```bash
docker compose up -d
```
Ovo podiže PostgreSQL 16 na `localhost:5432` sa bazom `finizv` i korisnikom `finizv_admin` / `finizv_dev_password` (tačno kako je podešeno u `src/FinIzv.Api/appsettings.Development.json`).

**Opcija B — Lokalni PostgreSQL 16 na Windows-u (bez Docker-a):**
Upišite svoj postojeći PostgreSQL `Username` i `Password` (npr. `postgres` ili nalog sa `webpos`-a koji ima pravo kreiranja baze) u `src/FinIzv.Api/appsettings.json` pod `ConnectionStrings:DefaultConnection`:
```json
"DefaultConnection": "Host=localhost;Port=5432;Database=finizv;Username=postgres;Password=VASA_LOZINKA"
```
Aplikacija pri prvom pokretanju **sama automatski kreira bazu `finizv`**, sve tabele (EF Core migracije), RLS politike, FBiH/RS AOP šeme i uloge. *(Ako vaš PostgreSQL korisnik nema pravo `CREATEDB`, jednom izvršite `CREATE DATABASE finizv;` u pgAdmin-u ili `psql`-u.)*

### 4. Kompajliranje i pokretanje u Visual Studio 2022
1. Dvokliknite **`FinIzv.sln`** (ili `File → Open → Project/Solution → FinIzv.sln`).
2. U *Solution Explorer*-u desni klik na **`FinIzv.Api`** → **Set as Startup Project**.
3. Pritisnite **Ctrl + Shift + B** (*Build Solution*) ili direktno **F5** (*Start Debugging*).
   - Pri prvom Build-u MSBuild automatski izvršava `npm ci` i `npm run build` u `src/FinIzv.Web` i ubacuje gotov React paket u `src/FinIzv.Api/wwwroot`.
   - Pri pokretanju aplikacija automatski izvršava EF Core migracije, kreira PostgreSQL RLS politike, učitava FBiH/RS AOP šeme i sistemske uloge.
4. Pregledač se automatski otvara na **`http://localhost:5080`**.

### 5. Razvojna prijava (Development)
- **E-mail:** `admin@servis.local`
- **Lozinka:** `Admin123!`

### 6. Pokretanje testova u Visual Studio 2022
- Otvorite **Test → Test Explorer** i kliknite **Run All Tests** (potrebno je da PostgreSQL radi na `localhost:5432`; integracioni testovi automatski kreiraju i brišu izolovane testne baze).

### 7. Razvoj frontenda sa hot-reload-om (opciono)
Ako mijenjate React kod u `src/FinIzv.Web`:
- Ili pokrenite `npm run build` u `src/FinIzv.Web` (ili Build sa `-p:ForceFrontendBuild=true`),
- Ili pokrenite `npm run dev` u `src/FinIzv.Web` (Vite dev server na `http://localhost:5173` prosljeđuje `/api` i `/mcp` na backend).

---

## Produkcijska isporuka, AI provajder i MCP povezivanje

Detaljno uputstvo za Docker produkciju (`docker-compose.prod.yml`), podešavanje `OpenAI` / `Anthropic` / `Gemini` ključa i povezivanje **Claude / ChatGPT / Gemini** MCP klijenata nalazi se u [`docs/produkcija_i_mcp_povezivanje.md`](docs/produkcija_i_mcp_povezivanje.md).
