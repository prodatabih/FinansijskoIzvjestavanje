# Funkcionalna specifikacija: AI platforma za računovodstveno izvještavanje i analitiku sa MCP serverom

## 1. Svrha sistema i poslovni kontekst

Sistem je višekorisnička (*multi-tenant*) web aplikacija namijenjena računovodstvenim servisima za automatizovanu izradu zakonskih finansijskih izvještaja, mjesečnih menadžerskih pregleda poslovanja i *ad-hoc* finansijskih analiza uz podršku vještačke inteligencije (AI) i standardizovanog **MCP (Model Context Protocol)** servera.

Platforma rješava tri ključna problema računovodstvenog servisa:

1. **Mjesečni menadžerski izvještaji (VIP klijenti):** Brza transformacija bruto bilansa i kartica konta u razumljive mjesečne preglede poslovanja za direktore i vlasnike (trendovi, likvidnost, marže, odstupanja, narativni komentari).
2. **Redovni godišnji i periodični zakonski izvještaji (svi klijenti):** Determinističko generisanje Bilansa stanja, Bilansa uspjeha, Izvještaja o novčanim tokovima (*Cash Flow*), Izvještaja o promjenama na kapitalu i nacrta Bilješki uz finansijske izvještaje u skladu sa važećim kontnim okvirom (FBiH/RS/Brčko, MRS/MSFI) i AOP šemama.
3. **Ad-hoc analitika i eksterni AI pristup:** Omogućavanje korisnicima da postavljaju proizvoljna pitanja nad podacima (putem web chata ili direktno iz **Claude, ChatGPT, Gemini** i drugih AI klijenata povezanih na MCP server) bez ručnog pravljenja Excel tabela.

### Temeljno arhitekturno pravilo (Zero-Hallucination Math)
LLM (AI) **nikada ne smije** samostalno sabirati, oduzimati ili računati finansijske pozicije. Svi obračuni, sume, ravnoteže, finansijski pokazatelji i AOP mapiranja izvršavaju se **deterministički** u backend servisu i bazi podataka. AI sloj se koristi isključivo za semantičko razumijevanje poslovne politike, prijedloge mapiranja konta, detekciju anomalija, generisanje narativnih objašnjenja i prevođenje pitanja u sigurne, *read-only* analitičke upite.

---

## 2. Korisničke uloge i dinamički RBAC

Sistem ne smije imati statički zakucane uloge u kodu. Sve uloge i prava pristupa definišu se dinamički putem matrice permisija na nivou servisa i pojedinačnog klijenta (*tenant*).

| Tipična uloga (primjer konfiguracije) | Opseg podataka | Ključne dozvole |
| :--- | :--- | :--- |
| **Glavni računovođa (Admin servisa)** | Svi klijenti | Upravljanje klijentima, definisanje uloga, odobravanje AOP mapiranja, zaključavanje perioda, pregled audit loga, upravljanje MCP pristupima. |
| **Operativni knjigovođa** | Dodijeljeni klijenti | Upload bruto bilansa i kartica konta, unos poslovne politike, pokretanje obračuna, izrada nacrta izvještaja. |
| **Direktor / CFO klijenta** | Isključivo vlastita firma | Pregled mjesečnih i godišnjih izvještaja, korištenje *ad-hoc* AI analitike, povezivanje vlastitog AI klijenta na MCP (read-only). |
| **Eksterni revizor** | Dodijeljena firma i godina | Read-only pristup zaključanim izvještajima, bruto bilansu, karticama konta, poslovnoj politici i tragovima izmjena. |

Granularnost permisija mora pokrivati: `Modul` × `Akcija (View, Create, Edit, Approve, Export, QueryAI, AccessMCP)` × `Klijent (Tenant)` × `Status perioda (Otvoren / Zaključan)`.

---

## 3. Ulazni podaci i pipeline za obradu

### 3.1. Poslovna i računovodstvena politika
- **Unos:** Upload dokumenata (`PDF`, `DOCX`, `MD`, `TXT`) ili direktni *rich-text* unos u aplikaciji, verzionisano po klijentu i fiskalnoj godini.
- **AI ekstrakcija pravila:** Sistem parsira dokument i izvlači strukturirani JSON profil politike koji računovođa pregleda i potvrđuje:
  - Metode i stope amortizacije po grupama stalnih sredstava.
  - Metod vrednovanja zaliha (FIFO, prosječna ponderisana cijena).
  - Politika priznavanja prihoda i vremenskih razgraničenja.
  - Prag materijalnosti (za bilješke i reklasifikacije).
  - Specifična pravila za pojedina konta (npr. tretman primljenih/datih avansa, specifični prihodi ili subvencije).
- **Primjena:** Ekstrahovana pravila služe kao kontekst za AI pri pisanju Bilješki uz finansijske izvještaje i tumačenju anomalija u mjesečnim pregledima.

### 3.2. Bruto bilans (Zaključni list)
- **Unos:** Import iz `XLSX`, `CSV`, `XML` ili putem REST API-ja iz eksternog ERP-a.
- **Fleksibilno mapiranje kolona:** Korisnik jednom definiše i sačuva šablon uvoza po ERP-u klijenta (mapiranje kolona: `Konto`, `Naziv konta`, `Početno stanje D`, `Početno stanje P`, `Promet perioda D`, `Promet perioda P`, `Zaključni saldo D`, `Zaključni saldo P`). Podrška za kumulativni i mjesečni (periodični) bruto bilans.
- **Automatska validacija pri uvozu:**
  - Provjera matematičke ravnoteže: `SUM(Duguje) == SUM(Potražuje)` za početno stanje, promet i zaključni saldo.
  - Provjera duplikata konta i validnost dužine/strukture šifre konta.
  - Automatsko označavanje nelogičnih salda (npr. potražni saldo na kontima gotovine/blagajne, dugovni saldo na obavezama prema dobavljačima bez analitičkog razdvajanja).

### 3.3. Finansijska kartica konta (Analitička kartica)
- **Unos (opciono ili po potrebi):** Import `XLSX`/`CSV` za odabrana konta (npr. kupci `211x`, dobavljači `432x`, krediti, troškovi po vrstama, blagajna/banka).
- **Standardizovana polja:** `Konto`, `Datum knjiženja`, `Datum dokumenta/valute`, `Broj naloga/temeljnice`, `Opis`, `Partner (ID/Naziv)`, `Duguje`, `Potražuje`, `Saldo`.
- **Namjena:** Omogućava starosnu strukturu potraživanja i obaveza (*aging* 0–30, 31–60, 61–90, 90+ dana), precizniju izradu direktnog *Cash Flow* izvještaja i dubinsku *ad-hoc* analitiku (npr. pretragu najvećih pojedinačnih troškova ili transakcija po partneru).

---

## 4. Funkcionalni moduli sistema

### 4.1. Registar klijenata, kontni okviri i šeme izvještaja
- Svaki klijent ima definisanu jurisdikciju/okvir (npr. FBiH, RS, Brčko distrikt), veličinu pravnog lica (mikro, malo, srednje, veliko — određuje set obaveznih izvještaja), porezni status (PDV obveznik da/ne) i referentnu valutu.
- Sistem podržava verzionisane **šeme mapiranja (AOP matrice)** tako da promjena zakonskog obrasca ne zahtijeva izmjenu programskog koda.

### 4.2. Pametno mapiranje konta (Human-in-the-Loop)
- Sistem čuva tabelu mapiranja `Konto (ili prefiks konta) -> Pozicija u izvještaju (AOP)`.
- Za nova ili nemapirana konta, AI predlaže ciljnu poziciju uz obrazloženje i procjenu pouzdanosti.
- Računovođa jednim klikom potvrđuje ili mijenja prijedlog; potvrđeno mapiranje postaje trajno determinističko pravilo za tog klijenta.
- Sistem blokira finalizaciju godišnjeg izvještaja ako postoje nemapirana konta sa saldom različitim od nule ili ako `Aktiva != Pasiva`.

### 4.3. Modul za mjesečne preglede poslovanja (VIP paket)
Generiše strukturiran menadžerski izvještaj za odabrani mjesec i kumulativno od početka godine (YTD):
- **KPI kartice:** Prihodi, rashodi, bruto marža, EBITDA, neto rezultat, stanje gotovine, ukupna potraživanja i obaveze (sa poređenjem M vs. M-1 i M vs. isti mjesec prošle godine).
- **Pokazatelji efikasnosti:** DSO (dani naplate potraživanja), DPO (dani plaćanja obaveza), koeficijent tekuće likvidnosti, zaduženost.
- **Analiza strukture (ako su učitane kartice):** Top 10 kupaca/dobavljača, starosna struktura potraživanja, top kategorije troškova sa najvećim odstupanjem od prosjeka.
- **AI izvršni sažetak:** 3–5 ključnih zaključaka pisanim poslovnim jezikom za direktora, uz navođenje tačnih brojki iz determinističkog obračuna i upozorenja na rizike (npr. pad likvidnosti uprkos rastu prihoda).
- **Izvoz:** Brendirani `PDF` (sa logom računovodstvenog servisa), `XLSX` i interaktivni web prikaz.

### 4.4. Modul za godišnje zakonske izvještaje
- **Bilans stanja:** Automatski obračun tekuće i prethodne (uporedne) godine, provjera ravnoteže.
- **Bilans uspjeha:** Prihodi, rashodi, poslovni dobitak/gubitak, finansijski rezultat, porez na dobit, neto rezultat.
- **Izvještaj o novčanim tokovima (Cash Flow):**
  - *Indirektna metoda* (podrazumijevana iz bruto bilansa tekuće i prethodne godine + podaci o amortizaciji i raspodjeli dobiti).
  - *Direktna metoda* (kada su učitane kartice novčanih tokova / izvoda ili odgovarajuća analitika).
  - Automatsko usklađenje promjene gotovine sa pozicijama gotovine u Bilansu stanja.
- **Izvještaj o promjenama na kapitalu:** Matrica kretanja po stavkama kapitala (osnovni kapital, rezerve, neraspoređena dobit/gubitak).
- **Bilješke uz finansijske izvještaje (AI-asistirane):** Sistem kombinuje strukturiranu poslovnu politiku klijenta i izračunate tabele po pozicijama, te generiše nacrt Bilješki spreman za finalnu reviziju računovođe.
- **Izvoz:** `PDF`, `XLSX` (sa formulama ili AOP kolonama) i strukturirani `XML/JSON` format prilagodljiv za predaju nadležnim agencijama (FIA/APIF).

### 4.5. Ad-hoc AI Analitički Workspace ("Pitaj podatke")
Prostor za slobodne analize koje korisniku padnu na pamet u datom trenutku:
- **Princip rada (NL2Query):** Korisnik postavlja pitanje prirodnim jezikom (npr. *"Uporedi troškove marketinga i reprezentacije po mjesecima u 2026. za firmu X u odnosu na 2025. i izdvoj sve račune preko 1.000 KM"*).
- **Sigurno izvršavanje:** AI generiše **isključivo parametrizovani read-only upit** (SQL ili interni analitički DSL) koji je na nivou baze zaključan na `tenant_id` i dozvoljene tabele.
- **Transparentnost i čuvanje:** Pored rezultata (tabela, grafikon i komentar), sistem prikazuje tačnu formulu / korištena konta kako bi računovođa mogao verifikovati ispravnost. Korisnu *ad-hoc* analizu korisnik može jednim klikom sačuvati kao **trajni šablon izvještaja** za buduće mjesece.

---

## 5. MCP Server specifikacija (Model Context Protocol)

MCP server omogućava da se ovlašteni korisnici (računovođe ili direktori klijenata) povežu na podatke platforme direktno iz eksternih AI alata (**Claude Desktop/Web, ChatGPT Connectors, Gemini, Cursor** i dr.).

### 5.1. Transport i sigurnost
- **Protokol:** MCP preko **Streamable HTTP** (za udaljene web/mobile AI klijente) uz opcionu podršku za lokalni `stdio` proxy.
- **Autentifikacija i autorizacija:** **OAuth 2.1 sa PKCE** (za web AI klijente) i **Scoped API Tokeni** (vezani za konkretnog korisnika, njegovu RBAC ulogu i listu dozvoljenih `tenant_id` klijenata).
- **Izolacija i zaštita:**
  - Svaki MCP poziv prolazi kroz RBAC middleware i Row-Level Security (RLS) u bazi — korisnik firme A nikada ne može pristupiti podacima firme B.
  - Svi MCP alati su **strogo read-only** (nema brisanja podataka, izmjene knjiženja niti mijenjanja poslovne politike preko MCP-a).
  - Svaki poziv se bilježi u `AuditLog` (ko, kada, preko kojeg klijenta, koje alate i parametre je pozvao).

### 5.2. MCP Alati (Tools)

| Naziv alata | Opis i namjena | Glavni parametri |
| :--- | :--- | :--- |
| `list_companies` | Vraća listu firmi kojima autentifikovani korisnik ima pristup. | `search?` |
| `get_accounting_policy` | Vraća aktivnu poslovnu politiku i ekstrahovana pravila za firmu i godinu. | `company_id`, `fiscal_year` |
| `get_trial_balance` | Vraća stavke bruto bilansa sa filterima po klasi, kontu ili periodu. | `company_id`, `period`, `account_prefix?`, `include_zero_balances?` |
| `get_account_ledger` | Vraća analitičku karticu konta (uključujući partnere i opise). | `company_id`, `account_code`, `date_from`, `date_to`, `partner?` |
| `get_financial_statement` | Vraća deterministički izračunat izvještaj (Bilans stanja, Bilans uspjeha, Cash Flow, Mjesečni pregled). | `company_id`, `statement_type`, `period`, `compare_period?` |
| `get_kpi_and_ratios` | Vraća izračunate finansijske pokazatelje (likvidnost, DSO, DPO, marže, zaduženost). | `company_id`, `period` |
| `detect_accounting_anomalies` | Pokreće determinističke provjere nelogičnih salda i velikih odstupanja. | `company_id`, `period`, `threshold_pct?` |
| `run_analytical_query` | Izvršava strukturiranu agregaciju/filtriranje nad podacima (za *ad-hoc* analize iz AI klijenta). | `company_id`, `dataset` (`trial_balance` \| `ledger`), `filters`, `group_by`, `metrics` |

### 5.3. MCP Resursi (Resources) i Prompt šabloni (Prompts)
- **Resources:** `company://{company_id}/policy/{year}`, `company://{company_id}/reports/{period}/summary` (omogućavaju AI klijentima direktno referenciranje dokumenata u kontekst).
- **Prompts:** Unaprijed pripremljeni stručni šabloni na serveru:
  - `monthly_cfo_briefing` (vodi AI da povuče mjesečni pregled, KPI-jeve i anomalije i sastavi sažetak za direktora).
  - `annual_notes_generator` (kombinuje poslovnu politiku i godišnje bilanse za izradu Bilješki).
  - `receivables_risk_audit` (analiza rizičnih kupaca iz kartica konta).

---

## 6. Konceptualni model podataka (Entiteti za bazu)

1. `tenants` (`id`, `name`, `tax_id_jib`, `jurisdiction`, `size_category`, `currency`, `is_vip`, `created_at`)
2. `users`, `roles`, `permissions`, `user_tenant_roles` (dinamički RBAC sa opsegom po klijentu)
3. `fiscal_periods` (`id`, `tenant_id`, `year`, `month`, `status`: `OPEN` | `LOCKED`, `locked_by`, `locked_at`)
4. `accounting_policies` (`id`, `tenant_id`, `fiscal_year`, `file_url`, `raw_text`, `extracted_rules_json`, `approved_by`)
5. `import_templates` (`id`, `tenant_id`, `erp_name`, `source_type`, `column_mapping_json`)
6. `trial_balance_imports` & `trial_balance_lines` (`tenant_id`, `period_id`, `account_code`, `account_name`, `open_d`, `open_p`, `period_d`, `period_p`, `close_d`, `close_p`)
7. `ledger_entries` (`tenant_id`, `period_id`, `account_code`, `posting_date`, `due_date`, `doc_number`, `partner_name`, `partner_id`, `description`, `debit`, `credit`)
8. `report_schemas` & `account_mappings` (šeme AOP pozicija i pravila mapiranja konta po klijentu)
9. `report_snapshots` (nepromjenjive verzionisane kopije odobrenih mjesečnih i godišnjih izvještaja u JSON + PDF/XLSX)
10. `saved_analyses` (sačuvani *ad-hoc* upiti i konfiguracije grafikona)
11. `audit_logs` & `mcp_access_tokens`

---

## 7. Preporučena tehnička arhitektura i faze implementacije

### 7.1. Tehnički stack (smjernice za agenta)
- **Backend & Deterministički obračun:** `.NET 8` (ASP.NET Core Web API) ili `Python` (FastAPI) — preporuka: modularna arhitektura sa jasnim odvajanjem `AccountingEngine` (deterministički proračuni), `IngestionService` (Excel/CSV/PDF parseri), `AiOrchestrator` (LLM pozivi + NL2Query validator) i `McpServer` (Streamable HTTP endpoint).
- **Baza podataka:** `PostgreSQL` sa **Row-Level Security (RLS)** politikama za obaveznu izolaciju `tenant_id` na nivou baze.
- **Frontend:** `React` + `TypeScript` + napredna grid komponenta za finansijske tabele (`DevExtreme DataGrid` ili `TanStack Table`) + biblioteka za grafikone.
- **Asinhrona obrada:** Pozadinski worker (Queue) za parsiranje velikih kartica konta, PDF ekstrakciju i generisanje opsežnih paketa izvještaja.

### 7.2. Plan realizacije po fazama (za iterativni rad coding agenta)
- **Faza 1 (Core & Deterministički MVP):** Multi-tenant baza sa RLS i dinamičkim RBAC-om, uvoz i validacija bruto bilansa, ručno/poluautomatsko mapiranje na AOP šemu, deterministički obračun Bilansa stanja i Bilansa uspjeha, izvoz u XLSX/PDF.
- **Faza 2 (VIP Mjesečni izvještaji, Politike i Cash Flow):** Upload i AI parsiranje poslovne politike, uvoz finansijskih kartica konta, indirektni/direktni *Cash Flow*, Promjene na kapitalu, mjesečni menadžerski dashboard sa AI izvršnim sažetkom i nacrtom Bilješki.
- **Faza 3 (Ad-hoc Analitika & MCP Server):** NL2Query workspace za slobodne analize, čuvanje *ad-hoc* upita kao šablona, implementacija MCP servera (OAuth 2.1 + alati/resursi/promptovi) i testiranje povezivanja sa Claude, ChatGPT i Gemini klijentima.
