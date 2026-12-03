# Produkcijska isporuka, AI provajder i MCP povezivanje (`FinIzv`)

Ovaj dokument opisuje produkcijsko pokretanje aplikacije **Finansijsko izvještavanje (`FinIzv`)**, konfiguraciju AI provajdera i povezivanje eksternih AI klijenata (**Claude**, **ChatGPT**, **Gemini**) putem `/mcp` protokola.

---

## 1. Produkcijsko pokretanje (Docker Compose + PostgreSQL 16)

1. Kreirajte `.env` fajl pored `docker-compose.prod.yml` (nikada ga ne commitujte u Git):
   ```env
   POSTGRES_DB=finizv
   POSTGRES_USER=finizv_admin
   POSTGRES_PASSWORD=JakaProdukcijskaLozinka123!
   APP_PORT=8080

   # Opciono — odaberite AI provajdera (Mock | OpenAI | Anthropic | Gemini)
   AI_PROVIDER=OpenAI
   AI_API_KEY=sk-...
   AI_MODEL=gpt-4o-mini
   ```
2. Pokrenite produkcijski stack:
   ```bash
   docker compose -f docker-compose.prod.yml up -d --build
   ```
3. Pri prvom pokretanju aplikacija automatski:
   - primjenjuje formalne EF Core migracije (`Database.MigrateAsync()`),
   - uključuje PostgreSQL **Row-Level Security (RLS)** politike nad svim tenant tabelama,
   - učitava sistemske uloge (*Glavni računovođa*, *Operativni knjigovođa*, *Direktor / CFO*, *Eksterni revizor*) i zakonske AOP šeme za **FBiH (FIA)** i **RS (APIF)**.

> **Napomena:** U `Production` okruženju razvojni nalog `admin@servis.local` se **ne** kreira automatski. Prvog administratora kreirajte kroz siguran inicijalni postupak ili privremeno podesite korisnika i odmah promijenite lozinku.

---

## 2. Konfiguracija AI provajdera (Zero-Hallucination Math)

AI provajder (`IAiClient`) koristi se isključivo za semantičke zadatke (ekstrakcija pravila iz poslovnih politika, prijedlozi mapiranja konta, izvršni sažetak, nacrt Bilješki uz FI i prevođenje pitanja u sigurni read-only DSL). **LLM nikada ne izračunava finansijske brojeve.**

Podržane vrijednosti za `Ai__Provider` (ili `appsettings.json` sekcija `"Ai"`):

| Provajder | `Ai__Provider` | Primjer `Ai__Model` | Napomena |
| :--- | :--- | :--- | :--- |
| **Bez eksternog LLM-a** | `Mock` | — | Deterministički fallback za sve funkcije (podrazumijevano) |
| **OpenAI** | `OpenAI` | `gpt-4o-mini` / `gpt-4.1` | Koristi `Ai__ApiKey` (opciono `Ai__BaseUrl` za Azure/kompatibilni API) |
| **Anthropic** | `Anthropic` | `claude-3-5-sonnet-latest` | Koristi `x-api-key` (`Ai__ApiKey`) |
| **Google Gemini** | `Gemini` | `gemini-2.5-flash` | Koristi Gemini REST API sa `Ai__ApiKey` |

---

## 3. Povezivanje MCP klijenata (Claude, ChatGPT, Gemini)

MCP server radi u istom procesu na endpointu **`https://<vaša-domena>/mcp`** (Stateless Streamable HTTP, verzija `1.0.0`, 59 alata + 2 resursa + 3 prompta).

### Korak 1: Kreiranje ličnog tokena
1. Prijavite se u web aplikaciju (nalog mora imati permisiju `mcp.use`).
2. Otvorite **Nalog → Pristup iz chata** (`#/pristup-iz-chata`).
3. Kliknite **Novi token**, unesite naziv uređaja/klijenta (npr. *Claude radni računar*) i kopirajte token formata `finizvmcp_...` (prikazuje se samo jednom; čuva se isključivo SHA-256 heš, važi 90 dana, max 10 aktivnih tokena po korisniku).

### Korak 2: Konfiguracija klijenta

- **Claude Desktop / Claude.ai (Custom Connector / Streamable HTTP):**
  - URL servera: `https://<vaša-domena>/mcp`
  - Autentifikacija: `Bearer Token` → `Authorization: Bearer finizvmcp_...`
  - Primjer `claude_desktop_config.json` (preko `mcp-remote` ili direktnog HTTP konektora):
    ```json
    {
      "mcpServers": {
        "finizv": {
          "url": "https://<vaša-domena>/mcp",
          "headers": {
            "Authorization": "Bearer finizvmcp_VAS_LICNI_TOKEN"
          }
        }
      }
    }
    ```

- **ChatGPT (Developer Mode / Custom MCP Connector):**
  - Tip: `Streamable HTTP`
  - URL: `https://<vaša-domena>/mcp`
  - Header: `Authorization: Bearer finizvmcp_VAS_LICNI_TOKEN`

- **Gemini CLI / Antigravity MCP klijent:**
  ```json
  {
    "mcpServers": {
      "finizv": {
        "httpUrl": "https://<vaša-domena>/mcp",
        "headers": {
          "Authorization": "Bearer finizvmcp_VAS_LICNI_TOKEN"
        }
      }
    }
  }
  ```

### Sigurnosna pravila na `/mcp`
- `/mcp` **odbija web kolačiće** (prihvata isključivo `Authorization: Bearer finizvmcp_...`).
- Korisnik u `tools/list` vidi isključivo alate za koje ima odgovarajuću permisiju u svojoj ulozi.
- Sva polja označena sa `[NotForChat]` (npr. interne napomene servisa) automatski se uklanjaju prije slanja AI klijentu.
- Svaki poziv bilježi se u **Administracija → Log poziva iz chata** (`mcp_calls`), uz ograničenje brzine `60 zahtjeva / min` po tokenu.
