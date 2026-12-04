# FinIzv — Zahtjev za dopunu (BI / Controlling & Board Pack) i Plan realizacije

> **Datum:** 2026-12-04  
> **Osnovna specifikacija:** [`docs/FinIzv_funkcionalna_specifikacija.md`](./FinIzv_funkcionalna_specifikacija.md)  
> **Arhitekturna pravila:** [`docs/SKILL.md`](./SKILL.md) (`skill-neapp`, nula halucinacija, 100% MCP paritet, RLS multi-tenant izolacija, bez lažnih podataka)

---

## 1. Cilj dopune

Nadogradnja aplikacije **Finansijsko izvještavanje (`FinIzv`)** iz zakonskog finansijskog izvještavanja u cjelovit **BI / Controlling alat za mjesečne upravne odbore (Board Pack)**, oslanjajući se na postojeće uvezene podatke (bruto bilansi i cijeli promet glavne knjige po mjesecima) uz strogo determinističke obračune u C#/PostgreSQL (`decimal(18,2)`).

---

## 2. Specifikacija zahtjeva za dopunu (7 funkcionalnih cjelina)

### 2.1. Plan vs. Ostvarenje i Periodične usporedbe (Variance Analysis)
Uprava nikada ne posmatra broj izolovano, već uvijek u odnosu na referencu:
- **Actual vs. Budget (Ostvareno vs. Planirano):**
  - Unos i verzionisanje budžeta (npr. *Originalni plan*, *Rebalans Q2*) — ručno kroz aplikaciju i putem XLSX/CSV importa, na nivou sintetičkih konta i/ili upravljačkih grupa prihoda i troškova.
  - Automatski obračun apsolutnog (`Δ KM`) i procentualnog (`Δ %`) odstupanja sa pravilnom semantikom povoljnosti (rast prihoda = povoljno/zeleno; rast troškova = nepovoljno/crveno).
- **YoY (Year-over-Year) i YTD (Year-to-Date):**
  - Poređenje tekućeg mjeseca sa istim mjesecom prethodne godine.
  - Kumulativ od početka godine (npr. Jan–Maj tekuće godine vs. Jan–Maj prošle godine i vs. YTD budžet).
- **MoM (Month-over-Month) i LTM (Last Twelve Months):**
  - Praćenje trenda iz mjeseca u mjesec (tekući vs. prethodni mjesec).
  - Pomičnih zadnjih 12 mjeseci (LTM / TTM) radi neutralisanja sezonalnosti i pouzdanog obračuna racia poput `Neto dug / LTM EBITDA`.

### 2.2. Upravljački Bilans uspjeha (Management P&L) i Marže
Zakonski AOP Bilans uspjeha često prikriva ključne upravljačke međuzbirove. Uvodi se strukturirani **Management P&L** sa kaskadom:
1. **Prihodi od prodaje** (operativni prihodi)
2. `−` **Direktni troškovi / COGS** (nabavna vrijednost prodate robe, direktni materijal i proizvodnja)
3. **`=` Bruto dobit (Gross Profit) i Bruto marža (%)**
4. `−` **Operativni troškovi (OPEX)** grupisani za menadžment: plate i lična primanja, energenti i gorivo, marketing i reklama, transport i logistika, zakup i održavanje, intelektualne/profesionalne usluge, ostali operativni troškovi
5. **`=` EBITDA i EBITDA marža (%)** *(operativna snaga firme i osnova za valuaciju)*
6. `−` **Amortizacija**
7. **`=` EBIT (Operativna dobit) i EBIT marža (%)**
8. `±` **Finansijski prihodi i rashodi** (kamate, kursne razlike) i ostali vanredni prihodi/rashodi
9. **`=` EBT (Dobit prije poreza)** `−` Porez na dobit **`=` Neto dobit i Neto marža (%)**
- **Analiza strukture troškova (Cost Waterfall):** vizuelni kaskadni prikaz (waterfall) i tabela udjela svake kategorije troškova u prihodima (`% prihoda`).
- Podrazumijevana mapiranja za **FBiH i RS** kontni okvir, sa mogućnošću prilagođavanja po firmi.

### 2.3. Obrtni kapital (Working Capital) i Likvidnost
Pored Cash Flow izvještaja, uprava prati gdje je gotovina zarobljena kroz **Cash Conversion Cycle (CCC)**:
- **DSO (Days Sales Outstanding):** prosječan broj dana naplate od kupaca.
- **DPO (Days Payable Outstanding):** prosječan broj dana plaćanja dobavljačima.
- **DIO (Days Inventory Outstanding):** prosječan broj dana vezivanja zaliha.
- **CCC = DSO + DIO − DPO** (sa mjesečnim trendom i vizuelnom dekompozicijom ciklusa).
- **Neto obrtni kapital (NWC)** i **Operativni obrtni kapital** (`Zalihe + Kupci − Dobavljači`), uključujući udio u prihodima.
- **Starosna struktura (Aging 0–30, 31–60, 61–90, 90+ dana)** za potraživanja i obaveze (integracija postojećeg FIFO aging engine-a iz glavne knjige sa analitikom partnera i datumima dospijeća).

### 2.4. Kontrola po Profitnim i Troškovnim centrima (Dimenzije)
Ako glavna knjiga sadrži dimenzije (`Mjesto troška`, `Profitni centar`, `Projekat`, `Poslovna jedinica`):
- Proširenje modela `LedgerEntry` i parsera (`LedgerFileParser`) za prepoznavanje i skladištenje dimenzija.
- **Upravljački P&L po dimenzijama:** filtriranje i matrični uporedni prikaz profitabilnosti po poslovnicama, sektorima ili projektima.
- **Alokacija zajedničkih troškova (Overhead Allocation):**
  - Definisanje ključeva raspodjele troškova uprave/administracije na profitne centre (npr. `% učešća u prihodima`, `broj zaposlenih`, ili `fiksni ručni procenat`).
  - Prikaz profitabilnosti svakog profitnog centra **prije alokacije** (Direct Contribution) i **poslije alokacije** (Net Contribution).

### 2.5. Set ključnih finansijskih pokazatelja (Executive KPI Dashboard)
Jedna naslovna **Executive Summary (Board Pack)** stranica sa semaforima (**zeleno / žuto / crveno**) i podesivim pragovima po firmi:
- **Likvidnost:** Tekuća likvidnost (*Current Ratio*), Ubrzana likvidnost (*Quick Ratio*), Neto obrtni kapital (*NWC*).
- **Zaduženost:** `Neto dug / EBITDA` *(ključni pokazatelj za banke i investitore)*, `Debt-to-Equity`.
- **Profitabilnost:** `ROE` (povrat na kapital), `ROA` (povrat na imovinu), `EBITDA marža`, `Neto marža`.
- **Board Pack izvoz:** objedinjeni PDF i XLSX izvještaj spreman za sjednicu upravnog odbora.

### 2.6. Automatska detekcija anomalija i Drill-down (Revizorski trag)
- **Drill-down do stavke knjiženja:** klik na bilo koju poziciju u Upravljačkom P&L-u, Zakonskom BU/BS ili kartici anomalije otvara listu svih pojedinačnih knjiženja iz glavne knjige (`LedgerEntry`) koja ulaze u taj iznos, sortirano od najvećeg ka najmanjem, sa filtriranjem i izvozom.
- **Napredni alerti za anomalije:**
  - Automatsko označavanje konta koja su odstupila više od `X%` (podrazumijevano `20%`, podesivo) u odnosu na **pomični prosjek prethodnih mjeseci** (umjesto samo jednog uporednog perioda).
  - Detekcija **neprirodnih salda** (npr. aktiva u minusu izvan konta ispravki vrijednosti, obaveze sa dugovnim saldom, prihodi sa dugovnim saldom, neuobičajeni skokovi na „ostalim troškovima“).
  - Evidencija pregleda anomalije (`Otvoreno` / `Provjereno` + komentar računovođe/kontrolera) kao revizorski trag.

### 2.7. Forecast (Rolling Forecast) i "Šta-ako" (What-If) scenariji
- **YTD + Forecast (Reforecast):**
  - Automatsko spajanje ostvarenih mjeseci (npr. Jan–Jun `Actual`) sa korigovanim planom za ostatak godine (Jul–Dec `Forecast`).
  - Poređenje projekcije kraja godine (`Full Year Reforecast`) sa originalnim godišnjim budžetom i prethodnom godinom.
- **Interaktivna "Šta-ako" (What-If) simulacija:**
  - Klizači (*sliders*) u korisničkom interfejsu za simulaciju uticaja promjena ključnih varijabli (npr. `prihodi ±%`, `direktni troškovi ±%`, `plate ±%`, `ostali OPEX ±%`, `DSO/DPO ± dana`) na **Bruto dobit, EBITDA, Neto dobit i projekciju gotovine**.
  - Mogućnost snimanja i poređenja scenarija (*Bazni*, *Optimistični*, *Stresni*).

---

## 3. Šta već postoji u aplikaciji (polazna osnova)

| Oblast | Već implementirano u `FinIzv` | Šta dodajemo u ovoj dopuni |
|---|---|---|
| Periodične usporedbe | Poređenje sa 1 odabranim periodom (`compareFiscalPeriodId`) | Budžeti (Actual vs. Budget), automatski YoY, YTD, MoM, LTM |
| Upravljački P&L | Osnovni `GrossProfit`, `EBITDA`, `NetResult` u `KpiAndAnomalyEngine` | Kompletan Management P&L, kategorizacija OPEX-a, Cost Waterfall |
| Obrtni kapital | `DSO`, `DPO` i FIFO `Aging` (0–30/31–60/61–90/90+) u `LedgerService` | `DIO`, `CCC = DSO + DIO − DPO`, `NWC`, mjesečni trendovi |
| Dimenzije | Ne postoje (samo `AccountCode` i `PartnerName` na `LedgerEntry`) | `CostCenter`, `ProfitCenter`, `ProjectCode`, P&L matrica i Overhead alokacija |
| KPI Dashboard | `MonthlyOverviewPage` sa 12 osnovnih kartica bez semafora | Semafori + pragovi, `Quick Ratio`, `NWC`, `Net Debt / EBITDA`, `D/E`, `ROE`, `ROA`, Board Pack PDF/XLSX |
| Anomalije & Drill-down | Osnovne anomalije (30% vs. 1 period, gotovina < 0, dobavljači `432*`) | Drill-down do `LedgerEntry` iz svakog reda P&L-a, rolling prosjek (>20%), neprirodna salda po klasama, status pregleda |
| Forecast & What-If | Ne postoji | YTD + Forecast (Reforecast) i interaktivni What-If simulator sa snimanjem scenarija |

---

## 4. Plan realizacije (Faza 5 — BI / Controlling & Board Pack)

Svaka podfaza uključuje: EF Core migraciju (sa RLS politikama za sve nove multi-tenant tabele), deterministički C# engine, servis + REST kontroler, **100% MCP paritet** (odgovarajući MCP alati + zelen `McpParityTests`), React stranice usklađene sa `skill-neapp` (semantički tokeni, light/dark/print, responzivno na 390px), te unit i integracijske testove.

### Faza 5A — Temelj mjesečnih serija, Upravljački P&L, Cost Waterfall i Drill-down
**Cilj:** Najbrža isporuka visoke vrijednosti odmah nad postojećim bruto bilansom i glavnom knjigom.
1. **Model & Baza (EF migracija):**
   - `ManagementPnlRule` (mapiranje prefiksa konta na upravljačke grupe: Prihodi, COGS, Plate, Energenti, Marketing, Transport, Zakup/Održavanje, Usluge, Ostali OPEX, Amortizacija, Kamate/Finansijski, Porez) — sa automatskim FBiH i RS default pravilima.
   - `AnomalyReview` (status obrade anomalije i komentar kontrolera po firmi/periodu/kontu).
   - Indeksi na `ledger_entries (tenant_id, fiscal_period_id, posting_date, account_code)` za brzu mjesečnu agregaciju i drill-down.
2. **Engine & Servisi:**
   - `MonthlySeriesEngine`: ekstrakcija mjesečnih serija (Jan–Dec) iz `LedgerEntry` i/ili mjesečnih `TrialBalanceImport` zapisa; automatski obračun **MoM, YoY, YTD i LTM**.
   - `ManagementPnlEngine`: deterministički obračun **Bruto marže, EBITDA, EBIT, EBT, Neto dobiti** i **Cost Waterfall-a** (`%` prihoda).
   - `DrillDownService`: povratak stavki iz `LedgerEntry` za bilo koji red Upravljačkog P&L-a, zakonskog BU/BS ili anomalije, sortirano po `MAX(Debit, Credit) DESC`.
   - Nadogradnja `KpiAndAnomalyEngine`: poređenje sa pomičnim prosjekom prethodnih mjeseci (podesiv prag, default `20%`) + proširena pravila neprirodnih salda po klasama.
3. **API, MCP & UI:**
   - Endpoints: `GET /api/v1/controlling/management-pnl`, `GET /api/v1/controlling/cost-waterfall`, `GET /api/v1/controlling/drilldown`, `GET/PUT /api/v1/controlling/pnl-rules`, `POST /api/v1/controlling/anomalies/review`.
   - MCP alati: `upravljacki_bilans_uspjeha`, `struktura_troskova_waterfall`, `drilldown_stavke_knjizenja`, `anomalije_rolling_pregled`, `oznaci_anomaliju_pregledanom`.
   - UI: nova stranica **Upravljački P&L** (sa ugrađenim Cost Waterfall grafikonom i klikabilnim Drill-down drawer/modalom na svakoj poziciji) + nadogradnja liste anomalija.

### Faza 5B — Executive KPI Dashboard (semafori), Obrtni kapital (CCC) i Board Pack
**Cilj:** Kompletna naslovna stranica za upravni odbor i analiza zarobljenog novca.
1. **Model & Baza (EF migracija):**
   - `KpiThresholdConfig` (podesivi pragovi zeleno/žuto/crveno po firmi za svaki KPI, sa industrijskim defaultima).
2. **Engine & Servisi:**
   - Proširenje `KpiAndAnomalyEngine`: `Quick Ratio`, `NWC`, `Neto dug / EBITDA` (koristi LTM EBITDA kada postoji), `Debt-to-Equity`, `ROE`, `ROA`, plus status semafora (`good` / `warn` / `bad`) i formula za svaki indikator.
   - `WorkingCapitalEngine`: `DSO`, `DIO`, `DPO`, `CCC = DSO + DIO − DPO`, Operativni obrtni kapital, mjesečni trend CCC-a + povezanost sa Aging strukturom (0–30, 31–60, 61–90, 90+).
   - `BoardPackExportService`: objedinjeni PDF i XLSX **Board Pack** (Executive Summary + Upravljački P&L + CCC/Aging + Top anomalije).
3. **API, MCP & UI:**
   - Endpoints: `GET /api/v1/controlling/executive-kpis`, `PUT /api/v1/controlling/kpi-thresholds`, `GET /api/v1/controlling/working-capital`, `GET /api/v1/controlling/board-pack/pdf`, `GET /api/v1/controlling/board-pack/xlsx`.
   - MCP alati: `executive_kpi_semafori`, `obrtni_kapital_ccc`, `podesi_kpi_pragove`.
   - UI: nadogradnja **Executive Summary / Mjesečni pregled** sa semafor karticama i novim tabom/stranicom **Obrtni kapital (CCC)** + dugme za preuzimanje **Board Pack (PDF/XLSX)**.

### Faza 5C — Budžetiranje (Actual vs. Budget), Rolling Forecast i What-If simulator
**Cilj:** Planiranje, reforecast do kraja godine i simulacija scenarija za direktora.
1. **Model & Baza (EF migracija):**
   - `BudgetVersion` (naziv, fiskalna godina, tip: `Budget` / `Reforecast`, status: `Draft` / `Approved`, aktivna verzija).
   - `BudgetLine` (konto ili upravljačka kategorija + dimenzija opciono + iznosi za mjesece `1..12`).
   - `WhatIfScenario` (naziv scenarija, bazni period, JSON parametri klizača, sačuvani rezultati poređenja).
2. **Engine & Servisi:**
   - `BudgetService` + `BudgetFileParser` (XLSX/CSV import 12-mjesečnog budžeta + ručno uređivanje u mreži).
   - `VarianceEngine`: `Actual vs. Budget` (mjesečno, YTD, FY) sa apsolutnim/procentualnim odstupanjima.
   - `ForecastAndSimulationEngine`:
     - **YTD + Forecast (Reforecast):** spajanje `Actual` mjeseci (`1..M`) + `Budget/Forecast` mjeseci (`M+1..12`) → projekcija kraja godine vs. originalni budžet vs. prošla godina.
     - **What-If simulator:** deterministički preračun P&L-a i gotovine na osnovu pomjeranja prihoda, COGS-a, plata, OPEX-a i DSO/DPO dana.
3. **API, MCP & UI:**
   - Endpoints: CRUD za `/api/v1/budgets` (+ XLSX import), `GET /api/v1/controlling/variance`, `GET /api/v1/controlling/reforecast`, `POST /api/v1/controlling/what-if/simulate`, CRUD za `/api/v1/controlling/what-if/scenarios`.
   - MCP alati: `budzeti_lista`, `kreiraj_ili_azuriraj_budzet`, `analiza_odstupanja_plan_ostvarenje`, `reforecast_kraj_godine`, `simulacija_sta_ako`, `sacuvani_scenariji`.
   - UI: stranice **Budžet i Plan vs. Ostvarenje** i **Forecast & Šta-ako simulacija** (sa interaktivnim klizačima i trenutnim preračunom).

### Faza 5D — Profitni i Troškovni centri (Dimenzije) i Overhead alokacija
**Cilj:** Kontrola profitabilnosti po poslovnicama, sektorima i projektima.
1. **Model & Baza (EF migracija):**
   - Proširenje `ledger_entries`: kolone `cost_center`, `profit_center`, `project_code` (nullable, indeksirane).
   - `ControllingDimension` (šifarnik profitnih/troškovnih centara i projekata, uključujući opcionalne drajvere za alokaciju poput `Headcount` / broj zaposlenih).
   - `OverheadAllocationRule` (izvorna konta ili troškovni centri uprave/administracije, metod alokacije: `RevenueShare`, `Headcount`, `FixedPercentage`, i ciljni profitni centri sa težinama).
2. **Parser, Engine & Servisi:**
   - Proširenje `LedgerFileParser`: automatsko prepoznavanje kolona `Mjesto troška`, `MT`, `Troškovni centar`, `Profitni centar`, `PC`, `Poslovna jedinica`, `PJ`, `Projekat`, `Org. jedinica`.
   - `DimensionControllingEngine`: filtriranje Upravljačkog P&L-a po dimenziji, matrični prikaz po svim profitnim centrima, te obračun **prije** i **poslije** alokacije zajedničkih troškova (uz provjeru da zbir alociranog = 100% izvornog overhead-a, bez zaokruživačkih razlika).
3. **API, MCP & UI:**
   - Endpoints: CRUD za `/api/v1/controlling/dimensions` i `/api/v1/controlling/allocation-rules`, `GET /api/v1/controlling/pnl-by-dimension`.
   - MCP alati: `dimenzije_centri`, `pnl_po_profitnim_centrima`, `alokacija_zajednickih_troskova`.
   - UI: stranica **Profitni i troškovni centri** (matrica profitabilnosti, prekidač *Prije / Poslije alokacije*, podešavanje ključeva raspodjele).

---

## 5. Sigurnost, permisije i nefunkcionalni zahtjevi

- **RLS (Row-Level Security):** Sve nove tabele (`management_pnl_rules`, `anomaly_reviews`, `kpi_threshold_configs`, `budget_versions`, `budget_lines`, `what_if_scenarios`, `controlling_dimensions`, `overhead_allocation_rules`) moraju imati `tenant_id` i PostgreSQL RLS politiku.
- **RBAC permisije:** Nove granularne permisije (`controlling.assigned.read`, `controlling.assigned.write`, `budgets.assigned.write`, `budgets.assigned.approve`) dodijeljene postojećim ulogama po principu najmanjih privilegija (npr. *Eksterni revizor* ima isključivo read-only pristup svojoj dozvoljenoj godini `AllowedFiscalYear`).
- **Determinizam i nula halucinacija:** Nijedan KPI, odstupanje, alokacija, reforecast niti What-If rezultat ne računa LLM — isključivo C# `decimal(18,2)`.
- **MCP paritet:** Svaki novi read/write kontrolerski endpoint (osim binarnog PDF/XLSX preuzimanja označenog sa `[NoMcp]`) ima ekvivalentan MCP alat verifikovan kroz `McpParityTests`.

---

## 6. Usaglašene odluke prije realizacije

1. **Izvor mjesečnih podataka (YoY / YTD / MoM / LTM):** Podržavaju se **oba izvora** — glavna knjiga (`LedgerEntry`) po `Datum knjiženja` kao primarni izvor za mjesečno razbijanje (Jan–Dec), uz automatski fallback na mjesečne bruto bilanse ako glavna knjiga nije uvezena za taj period.
2. **Granularnost i unos Budžeta:** Podržavaju se **oba nivoa** — sintetička konta (3–4 cifre) i/ili upravljačke P&L grupe — sa 12 mjesečnih kolona (Jan–Dec) i opcijom unosa godišnjeg iznosa sa automatskom raspodjelom (ravnomjerno ili po sezonalnosti prethodne godine).
3. **Profitni i troškovni centri (Dimenzije):** Trenutno se ne koriste u produkciji — ostaju kao **posljednja faza (5D)**, dizajnirano potpuno opciono bez uticaja na klijente koji nemaju dimenzije u glavnoj knjizi.
4. **Redoslijed realizacije:** Ide se redom po planu: **5A** (Mjesečne serije, Upravljački P&L, Cost Waterfall, Drill-down, rolling anomalije) → **5B** (Executive KPI Dashboard sa semaforima, Obrtni kapital CCC, Board Pack PDF/XLSX) → **5C** (Budžeti, Plan vs. Ostvarenje, Rolling Forecast, What-If simulator) → **5D** (Profitni i troškovni centri + Overhead alokacija).
