---
name: skill-neapp
description: Standard za novu poslovnu web aplikaciju — izgled i ponašanje ekrana (svijetla i tamna tema) po uzoru na TimeHub, i MCP server u kojem je dostupno sve za šta korisnik ima prava u aplikaciji. Koristiti pri pravljenju nove aplikacije, novog ekrana, novog API endpointa ili MCP alata.
---

# Skill_neapp — standard nove aplikacije

Ovaj dokument opisuje **kako nova aplikacija izgleda** i **kako radi njen MCP server**. Ne vezuje se za nijedan
postojeći projekat; uzor je izgled i način rada aplikacije TimeHub.

Dva pravila nose sve ostalo:

1. **Izgled:** mirna, neutralna poslovna aplikacija. Boja nosi značenje, nikad ukras. Isti tokeni, iste
   komponente i isti raspored na svakom ekranu, u svijetloj i tamnoj temi.
2. **MCP paritet:** sve što korisnik smije u aplikaciji, smije i kroz chat (Claude), **i ništa više**. Svaka
   radnja na ekranu ima MCP alat sa **istim pravima**, osim izričito navedenih izuzetaka sa razlogom.

---

## 1. Tehnologija

| Sloj | Izbor |
|---|---|
| Server | ASP.NET Core 9, EF Core 9, SQL Server, ASP.NET Core Identity |
| MCP | `ModelContextProtocol.AspNetCore` (2.x), u **istom procesu** kao API, na `/mcp` |
| Web | React 19, Vite, TypeScript, Tailwind CSS 4, TanStack Query, React Router, date-fns |
| Isporuka | Jedan proces servira web (`wwwroot`), API (`/api/v1`) i MCP (`/mcp`). Nema CORS-a, a cookie je same-origin. |
| Slojevi | `Domain` → `Application` (servisi, pravila, prava) → `Infrastructure` (EF, Identity) → `Api` (kontroleri, MCP alati) → `Web` |

Kontroler i MCP alat su **tanki**: oba zovu **isti servis** iz `Application`. Poslovna logika nikad ne stoji u
kontroleru ni u alatu.

---

## 2. Vizuelni standard

### 2.1 Principi

- **Boja nosi značenje.** Akcent označava radnju i izbor, a `good` / `warn` / `bad` označavaju stanje. Ukrasnih boja nema.
- **Stanje se nikad ne prikazuje samo bojom.** Uz boju uvijek ide i tekst ili znak („✓ završeno“, „✕ kasni“).
- **Komponente koriste samo tokene** (`bg-surface`, `text-ink-soft`, `border-rule`). Sirove boje su zabranjene:
  `#fff`, `text-white`, `bg-gray-100`. Zbog tog pravila tamna tema radi bez ijedne izmjene u komponentama.
- **Ravno i tiho.** Uglovi su `rounded` (4 px), okviri tanki (`border-rule`). Sjenke se ne koriste, osim kod
  plutajućih elemenata (kalendar). Nema gradijenata ni animacija osim spinnera i izvlačenja menija.
- **Gusto, ali čitljivo.** Tekst ekrana je `text-sm`, pomoćni tekst `text-xs`. Aplikacija se koristi svaki dan,
  pa se ne razvlači.

### 2.2 Tokeni boja

Definišu se u `src/index.css` u bloku `@theme` (Tailwind 4), a tamna tema ih redefiniše pod
`:root[data-theme='dark']`.

| Token | Svijetla | Tamna | Upotreba |
|---|---|---|---|
| `ground` | `#f4f7f7` | `#0e1517` | pozadina stranice |
| `surface` | `#ffffff` | `#151f22` | kartice, meni, zaglavlje, polja |
| `surface-2` | `#edf2f2` | `#1c292c` | hover, neutralna oznaka, onemogućeno polje, blok koda |
| `ink` | `#131d1f` | `#e3ebec` | osnovni tekst |
| `ink-soft` | `#4c5f62` | `#a6b6b8` | opis, sporedni tekst, zaglavlje tabele |
| `ink-faint` | `#7c8c8e` | `#7f9295` | napomena, oznaka grupe u meniju (samo pomoćni tekst) |
| `rule` | `#d8e1e2` | `#26363a` | okviri i linije |
| `rule-strong` | `#b9c7c9` | `#3a4f53` | okvir sekundarnog dugmeta, linija ispod zaglavlja tabele |
| `accent` | `#0d5a66` | `#4cb2c1` | primarno dugme, veza, fokus, izabrano |
| `accent-ink` | `#0a464f` | `#8fd5df` | tekst na `accent-wash`, hover primarnog dugmeta |
| `accent-wash` | `#e2edef` | `#123238` | aktivna stavka menija, oznaka „u toku“ |
| `on-accent` | `#ffffff` | `#062328` | tekst na punom akcentu |
| `good` / `good-wash` | `#256b4b` / `#e6f2ec` | `#5fc393` / `#132c20` | uspjeh, završeno |
| `warn` / `warn-wash` | `#8f6210` / `#f7f0de` | `#e2b558` / `#33280f` | pažnja, čeka |
| `bad` / `bad-wash` | `#9e3227` / `#f8eae7` | `#f08d7f` / `#3a1a16` | greška, kasni, brisanje |
| `on-bad` | `#ffffff` | `#2a0a06` | tekst na punoj podlozi greške (dugme „Obriši“) |
| `scrim` | `rgb(19 29 31 / .4)` | `rgb(0 0 0 / .6)` | zamračenje ispod dijaloga i menija |
| `chart-1` … `chart-3` | `#00879e` `#7239c9` `#c05a3a` | `#3cc4da` `#a98bf0` `#ec8a68` | serije grafikona: identitet, ne stanje, fiksan redoslijed |

**Kontrast (WCAG), izmjeren za obje teme:**

| Par | Svijetla | Tamna |
|---|---|---|
| `ink` na `surface` | 17,2 : 1 | 13,9 : 1 |
| `ink-soft` na `surface` | 6,7 : 1 | 8,0 : 1 |
| `ink-faint` na `surface` | 3,5 : 1 | 5,2 : 1 |
| `accent` na `surface` | 7,9 : 1 | 6,8 : 1 |
| `on-accent` na `accent` | 7,9 : 1 | 6,6 : 1 |
| `good` / `warn` / `bad` na svom `*-wash` | 5,6 / 4,7 / 6,1 : 1 | 6,9 / 7,6 / 6,6 : 1 |

Ko mijenja token, ponovo mjeri ove parove. Za tekst je donja granica 4,5 : 1, a za `ink-faint` 3 : 1.

```css
@import 'tailwindcss';

@theme {
  --color-ground: #f4f7f7;   --color-surface: #ffffff;   --color-surface-2: #edf2f2;
  --color-ink: #131d1f;      --color-ink-soft: #4c5f62;  --color-ink-faint: #7c8c8e;
  --color-rule: #d8e1e2;     --color-rule-strong: #b9c7c9;
  --color-accent: #0d5a66;   --color-accent-ink: #0a464f; --color-accent-wash: #e2edef;
  --color-on-accent: #ffffff;
  --color-good: #256b4b;     --color-good-wash: #e6f2ec;
  --color-warn: #8f6210;     --color-warn-wash: #f7f0de;
  --color-bad: #9e3227;      --color-bad-wash: #f8eae7;  --color-on-bad: #ffffff;
  --color-scrim: rgb(19 29 31 / 0.4);
  --color-chart-1: #00879e;  --color-chart-2: #7239c9;   --color-chart-3: #c05a3a;
  --font-sans: 'Segoe UI', system-ui, -apple-system, sans-serif;
  --font-mono: 'Cascadia Mono', Consolas, ui-monospace, monospace;
}

@layer base {
  :root[data-theme='dark'] {
    --color-ground: #0e1517;   --color-surface: #151f22;   --color-surface-2: #1c292c;
    --color-ink: #e3ebec;      --color-ink-soft: #a6b6b8;  --color-ink-faint: #7f9295;
    --color-rule: #26363a;     --color-rule-strong: #3a4f53;
    --color-accent: #4cb2c1;   --color-accent-ink: #8fd5df; --color-accent-wash: #123238;
    --color-on-accent: #062328;
    --color-good: #5fc393;     --color-good-wash: #132c20;
    --color-warn: #e2b558;     --color-warn-wash: #33280f;
    --color-bad: #f08d7f;      --color-bad-wash: #3a1a16;  --color-on-bad: #2a0a06;
    --color-scrim: rgb(0 0 0 / 0.6);
    --color-chart-1: #3cc4da;  --color-chart-2: #a98bf0;   --color-chart-3: #ec8a68;
    color-scheme: dark;
  }
}

body { margin: 0; background: var(--color-ground); color: var(--color-ink); font-family: var(--font-sans); }
:focus-visible { outline: 2px solid var(--color-accent); outline-offset: 2px; }
.tabular { font-variant-numeric: tabular-nums; }
```

### 2.3 Tamna tema

- **Izbor** je u zaglavlju: tri dugmeta u grupi, **Sistem / Svijetla / Tamna**. „Sistem“ prati postavku
  računara i reaguje kad se ona promijeni.
- **Stanje** je atribut `data-theme="light|dark"` na `<html>`. Izbor se pamti u `localStorage` (ključ `theme`),
  i to uvijek u `try/catch`, jer privatni prozor ne smije srušiti ekran.
- **Bez bljeska:** mali skript u `<head>` u `index.html` postavlja `data-theme` **prije prvog crtanja**, po istom
  ključu i istim pravilima.
- **Štampa je uvijek svijetla** (`@media print` vraća svijetle vrijednosti), jer je papir bijel.

### 2.4 Tipografija

| Element | Klase |
|---|---|
| Naziv aplikacije u meniju | `text-lg font-bold tracking-tight text-ink` + podnaslov `text-xs text-ink-faint` |
| Naslov ekrana (u sadržaju) | `text-xl font-semibold text-ink` + opis `text-sm text-ink-soft` |
| Naslov u zaglavlju | `text-sm font-semibold`, oblik **„Grupa · Stavka“** |
| Naslov kartice | `text-base font-semibold` + opis `mt-0.5 text-sm text-ink-soft` |
| Oznaka grupe u meniju | `text-[11px] font-semibold uppercase tracking-wider text-ink-faint` |
| Tekst, polja, dugmad, tabele | `text-sm` |
| Napomena, greška polja, oznaka, zaglavlje tabele | `text-xs` |
| Brojevi u kolonama | `tabular` + desno poravnanje |
| Kod, oznake, tokeni | `font-mono text-xs` |

### 2.5 Raspored (ljuska)

```
┌──────────────┬───────────────────────────────────────────────────────┐
│ Naziv        │ [Meni]  Grupa · Stavka        [stanje] [Sistem|Sv|Tm] │  ← zaglavlje: surface, border-b
│ podnaslov    ├───────────────────────────────────────────────────────┤
│──────────────│                                                       │
│ GRUPA        │   sadržaj: p-4, kartice jedna ispod druge (gap-4),    │
│  Stavka      │   široki ekrani max-w-5xl, forme max-w-4xl            │
│  Stavka ■    │                                                       │
│ GRUPA        │                                                       │
│  Stavka      │                                                       │
│──────────────│                                                       │
│ Ime Prezime  │                                                       │
│ e-mail       │                                                       │
│ Odjava       │                                                       │
└──────────────┴───────────────────────────────────────────────────────┘
  meni w-72 (288 px), surface, border-r            pozadina: ground
```

- **Meni** prikazuje **samo stavke za koje korisnik ima pravo**. Korisnik sa jednom permisijom vidi jednostavnu
  aplikaciju, ne ERP. Stavka ima listu permisija od kojih je dovoljna **bilo koja**, a uz to opcije
  `alwaysVisible` (Pomoć) i `hiddenWith` (skrij kad korisnik ima širi pogled drugdje).
- **Aktivna stavka:** `bg-accent-wash font-semibold text-accent-ink`. Ostale stavke:
  `text-ink-soft hover:bg-surface-2 hover:text-ink`.
- **Ispod `lg` (1024 px)** meni je skriven i izvlači se preko sadržaja dugmetom **„Meni“**, a ispod njega je
  `bg-scrim`. Stranica se nikad ne skroluje vodoravno.
- **Dno menija:** ime i e-mail prijavljenog korisnika i dugme **„Odjava“** (ghost).
- **Prva stranica poslije prijave** je prva stavka menija koju korisnik vidi.
- **Meni i zaglavlje se ne štampaju** (`print:hidden`). Sadržaj se štampa bez paddinga.

### 2.6 Komponente

Komponente se pišu ručno u `components/ui.tsx`, u duhu shadcn/ui: kod je naš i nema biblioteke komponenti.

| Komponenta | Izgled i pravilo |
|---|---|
| **Button** | `rounded px-3 py-1.5 text-sm font-medium`. Varijante: **primary** (`bg-accent text-on-accent hover:bg-accent-ink`), **secondary** (`bg-surface border-rule-strong hover:bg-surface-2`), **ghost** (`text-ink-soft hover:bg-surface-2`), **danger** (`bg-bad text-on-bad`). Onemogućeno dugme ima `opacity-50`. **Jedno primarno dugme po ekranu ili dijalogu.** Tekst je glagol („Sačuvaj“), a dok radnja traje glagol u toku („Snimam…“). |
| **Field** | Oznaka iznad (`text-sm font-medium`), napomena ispod (`text-xs text-ink-faint`). **Greška zamjenjuje napomenu** (`text-xs text-bad`), da forma ne poskoči. |
| **Input / Select / Textarea** | `rounded border border-rule bg-surface px-2.5 py-1.5 text-sm`, placeholder `text-ink-faint`, onemogućeno `bg-surface-2`. |
| **Checkbox** | Kvačica s tekstom desno (`text-sm text-ink-soft`). Klik na tekst mijenja stanje. |
| **Badge** | `rounded border px-1.5 py-0.5 text-xs font-medium`. Tonovi: neutral, accent, good, warn, bad (`bg-*-wash text-* border-*`). **Uvijek nosi tekst.** |
| **Notice** | Obavijest u toku ekrana, nikad iskačuća: `rounded border px-3 py-2 text-sm` u tonu stanja. Greška ima `role="alert"`, ostalo `role="status"`. |
| **Card + CardHeader** | `rounded border border-rule bg-surface`. Zaglavlje kartice ima naslov, opis i radnju desno (npr. „Izvoz u Excel“), a ispod njega `border-b`. |
| **Toolbar** | Traka filtera iznad tabele: `flex flex-wrap items-end gap-3 border-b px-4 py-3`. Polja su u redu, a dugmad desno. |
| **Table** | Zaglavlje je `text-xs text-ink-soft font-semibold` uz `border-b border-rule-strong`, red ima `border-b border-rule`, ćelija `px-3 py-2`. Brojevi su desno i `tabular`. Red na koji se klikće ima `hover:bg-surface-2`. Na uskom ekranu tabela je u `overflow-x-auto`, a stranica se ne širi. |
| **EmptyState** | Centriran naslov, objašnjenje **i izlaz** (dugme). **Nikad prazna tabela.** |
| **Spinner** | Krug `border-rule-strong border-t-accent` i tekst „Učitavanje…“. |
| **ErrorNotice** | `border-bad bg-bad-wash`: naslov, poruka, **„Oznaka zahtjeva: …“** (`font-mono text-xs`) i „Pokušaj ponovo“. |
| **Modal** | Dijalog sa formom: širina `max-w-lg` (široki `max-w-3xl`), nikad viši od ekrana. Polja su u mreži od dvije kolone i skroluju se unutar dijaloga. Dugmad **„Odustani“ / „Sačuvaj“** stoje desno u podnožju. `Escape` zatvara dijalog, a **klik izvan njega ne zatvara**, da nehotičan klik ne baci unos. Fokus ide na prvo polje. |
| **ConfirmDialog** | Za radnju koja se ne vraća. Kaže tačno šta će se desiti: „Zapis X se briše sa svim stavkama. Ovo se ne može vratiti.“, a ne „Jeste li sigurni?“. Dugme je danger i nosi naziv radnje. |
| **ReasonDialog** | Potvrda sa **obaveznim obrazloženjem** (najmanje 5 znakova) za radnje koje mijenjaju brojeve koje su drugi već vidjeli. Obrazloženje ide u audit log. |
| **DateInput** | **Tekstualno polje `dd.mm.gggg`**, ne nativni `<input type="date">`. Nativno polje se crta po jeziku pregledača, pa `06.09.` tiho postane 9. juni. Prihvata `6.9.26`, `06.09.2026`, `06092026` i ISO, a izlaskom iz polja prikaz se sredi u `dd.MM.yyyy`. Neispravan unos briše vrijednost, umjesto da zadrži staru koja se ne vidi. Uz polje je dugme 📅 koje otvara **vlastiti kalendar**: sedmica počinje ponedjeljkom, vikend i praznici su osjenčeni (praznik ima i tačku), dugmad su „danas“, „+1 d“ i „+7 d“. Kalendar radi i tastaturom (strelice, PageUp/PageDown, Enter, Escape) i crta se iznad stranice (portal), pa ga tabela ne siječe. |

### 2.7 Stanja ekrana

Svaki ekran koji čita podatke ima **četiri stanja**: učitavanje (`Spinner`), greška (`ErrorNotice` sa oznakom
zahtjeva i „Pokušaj ponovo“), prazno (`EmptyState` sa izlazom) i podaci.

Ishod radnje se prikazuje kao `Notice` na mjestu radnje, nikad kao iskačući prozor koji nestane.

### 2.8 Tekst, jezik i formati

- **Ekrani i poruke su na bosanskom (ijekavica).** Imena u kodu su na engleskom, a komentari na bosanskom.
- **Poruka kaže šta uraditi.** Primjer: „Šifra već postoji — izaberite drugu.“, a ne „Greška 409“.
- Prijava ima **istu poruku** za nepostojeći nalog i pogrešnu lozinku. Zaključan nalog se javlja jasno („za
  15 minuta“).
- **Formati** su na jednom mjestu (`lib/format.ts`):

  | Šta | Format |
  |---|---|
  | Datum | `dd.MM.yyyy` |
  | Datum i vrijeme | `dd.MM.yyyy. HH:mm` |
  | Decimale | zapeta, hiljade tačkom |
  | Trajanje | `h:mm`, a sabira se uvijek u minutama |
  | Procenat | cijeli broj |
  | Prazna vrijednost | `—` |
  | Nemjerljiva vrijednost | `n/a`, nikad `0 %` |

- Nazivi u meniju i na dugmadi su kratki i bez tačke na kraju.

### 2.9 Pristupačnost

- Fokus je uvijek vidljiv (`outline 2px accent`). Forme se mogu proći tastaturom.
- Stanje nikad nije samo boja. Ikonično dugme ima `aria-label` i `title`.
- Dijalog ima `role="dialog" aria-modal="true"`. Greška ima `role="alert"`.
- `prefers-reduced-motion` gasi animacije.

### 2.10 Ekrani koje svaka aplikacija ima

| Ekran | Napomena |
|---|---|
| **Prijava** | Kartica `max-w-sm`: naziv aplikacije, e-mail, lozinka sa dugmetom „Prikaži“, „Zapamti me“ (isključeno po defaultu), „Zaboravljena lozinka?“. Kad sesija istekne, prikazuje se poruka „Sesija je istekla…“ i korisnik se vraća na isti ekran. |
| **Promjena lozinke** | Kad je promjena obavezna, ovo je jedini ekran koji korisnik vidi. Branu drži server. |
| **Nalog nije povezan** | Nalog za prijavu postoji, ali nema korisnika u aplikaciji. Ekran jasno kaže šta uraditi. |
| **Nemate pristup / Stranica ne postoji** | `EmptyState` u kartici. |
| **Pristup iz chata** | Vidi odjeljak 4.8. |
| **Log poziva iz chata** | Za onoga ko čita audit log. |
| **Pregled dizajna** (`/dizajn`, samo u razvoju) | Sve komponente u svim stanjima na jednom ekranu. Provjerava se u obje teme poslije svake izmjene tokena. |

---

## 3. Prava

- **Permisija** je string oblika `oblast.opseg.radnja` (`records.own.read`, `records.all.write`). Sve stoje u
  jednoj klasi `Permissions` sa konstantama i `Exists()`, a ista imena su u `web/src/lib/permissions.ts`.
- **Rola** je imenovani skup permisija. Pojedinačne dodjele i oduzimanja se dodaju na rolu, a oduzimanje
  pobjeđuje. **Kod nikad ne pita za rolu, uvijek za permisiju.**
- **Jedna fabrika claimova** (`UserClaimsPrincipalFactory`) puni permisije kao claimove, i to **i za prijavu
  lozinkom i za prijavu tokenom**. Zato su prava u chatu i na ekranu ista po konstrukciji, ne po dogovoru.
- **Vrata** (smije li uopšte) postavlja atribut na akciji: `[HasPermission(P.X)]` ili
  `[HasAnyPermission(P.X, P.Y)]`. Policy provider gradi policy iz imena, a nepoznato ime ne pravi policy, da
  tipfeler ne zatvori vrata svima tiho.
- **Opseg** (čije podatke vidi i mijenja) računa **servis** iz prava korisnika: „svoje“ ili „sve“.
- **Frontend permisije koristi samo da sakrije UI.** Skriveno dugme nije zaštita.
- Tuđi zapis bez prava vraća isti odgovor kao nepostojeći („nije pronađen“), da se ne otkrije šta postoji.

---

## 4. MCP standard — sve što imam pravo, ima i chat

### 4.1 Pravilo pariteta

1. **Svaka akcija kontrolera** ima MCP alat koji je zrcali (`[McpMirrors(typeof(XController), nameof(XController.Akcija))]`)
   **ili** oznaku `[NoMcp("razlog")]`.
2. **Svaki alat** zrcali bar jednu akciju **ili** ima `[McpOwn("razlog")]` (alat bez ekrana, npr. `ko_sam_ja`).
3. **Alat traži ISTE permisije** kao akcija koju zrcali. Atribut se kopira, ne piše se „slično“.
4. **Alat čita ako i samo ako je akcija GET** (`ReadOnly = true`). Upis ima `ReadOnly = false`, a brisanje i
   `Destructive = true`.
5. **Svaka klasa alata je registrovana** u MCP serveru.

Paritet čuva **automatski test** (odjeljak 4.9). Novi endpoint bez alata ne prolazi build.

**Dozvoljeni razlozi za `[NoMcp]`:** prijava i lozinke; upravljanje tokenima za chat (chat sam sebi ne otvara
vrata); preuzimanje fajla (izvoz), kad isti podaci već postoje kao alat; tehnički endpoint (health, verzija);
radnja koju korisnik mora uraditi sam. „Nije stiglo“ nije razlog.

### 4.2 Arhitektura

- MCP server radi **u istom procesu** kao API, na `/mcp`, sa transportom **Streamable HTTP, stateless**. Svaki
  poziv je zaseban zahtjev, pa recikliranje app poola ne prekida razgovor.
- Alat zove **isti servis** kao ekran, kroz zajednički `McpToolRunner`.
- **Ograničenje:** 60 poziva u minuti po tokenu (`RequireRateLimiting`), uz odgovor 429.

```csharp
services.AddMcpServer(o => { o.ServerInfo = new() { Name = "neapp", Title = "NeApp", Version = "…" };
                             o.ServerInstructions = Instructions; })
    .WithHttpTransport(o => o.Stateless = true)
    .AddAuthorizationFilters()                 // poštuje [HasPermission]/[HasAnyPermission] na alatu
    .WithTools<McpGeneralTools>(McpOutput.Json)
    .WithTools<McpRecordTools>(McpOutput.Json);

app.MapMcp("/mcp").RequireAuthorization("Mcp").RequireRateLimiting("mcp");
```

### 4.3 Prijava ličnim tokenom

- **Token:** 256 bita slučajnog sa prepoznatljivim početkom (npr. `neappmcp_…`), da se prepozna kad se
  zalijepi na pogrešno mjesto. Baza čuva **samo SHA-256 otisak**, a token se vidi **jednom**, pri pravljenju.
- Token **važi 90 dana**. Korisnik ima najviše 10 aktivnih tokena i za svaki računar ili program pravi
  poseban token. Opoziv važi odmah.
- **Šema prijave** `McpToken` čita `Authorization: Bearer <token>`. Token kaže **ko** je korisnik, a **šta smije**
  se računa **istom fabrikom claimova** kao pri prijavi lozinkom, i to pri svakom pozivu. Oduzeta permisija,
  zaključan nalog ili obavezna promjena lozinke važe od sljedećeg poziva.
- **Policy `Mcp`** prima samo tu šemu, **nikad cookie** (chat ne smije „posuditi“ sesiju iz pregledača), i
  traži permisiju `mcp.use`.
- Nepoznat, istekao i opozvan token daju **isti** odgovor (401).

### 4.4 Prava po alatu

Na metodi alata stoji **isti atribut** kao na akciji. `AddAuthorizationFilters()` ga primjenjuje:

- korisnik u `tools/list` **vidi samo alate za koje ima pravo**, isto kao meni aplikacije;
- poziv tuđeg alata, i kad chat zna njegovo ime, se odbija.

Runner **nema svoju listu prava**: druga lista je drugo mjesto koje se zaboravi uskladiti. Opseg računa servis.

### 4.5 Obrazac alata

```csharp
[McpServerToolType]
public sealed class McpRecordTools(McpToolRunner runner, RecordService records)
{
    [McpMirrors(typeof(RecordsController), nameof(RecordsController.List))]
    [HasAnyPermission(Permissions.RecordsOwnRead, Permissions.RecordsAllRead)]   // kopija sa akcije
    [McpServerTool(Name = "zapisi", ReadOnly = true, Title = "Zapisi")]
    [Description("Zapisi za period (od–do, ISO datumi) i pretragu po nazivu. Trajanje je u minutama.")]
    public Task<string> Zapisi(DateOnly? od = null, DateOnly? @do = null, string? pretraga = null,
        CancellationToken ct = default) =>
        runner.RunAsync("zapisi", new { od, @do, pretraga },
            () => records.ListAsync(new RecordFilter(od, @do, pretraga), ct), ct);

    [McpMirrors(typeof(RecordsController), nameof(RecordsController.Delete))]
    [HasAnyPermission(Permissions.RecordsOwnWrite, Permissions.RecordsAllWrite)]
    [McpServerTool(Name = "obrisi_zapis", ReadOnly = false, Destructive = true, Title = "Obriši zapis")]
    [Description("Briše zapis po Id-u. Prije poziva pokaži korisniku šta se briše i traži izričitu potvrdu.")]
    public Task<string> ObrisiZapis(int id, CancellationToken ct = default) =>
        runner.RunAsync("obrisi_zapis", new { id }, () => records.DeleteAsync(id, ct), ct);
}
```

- **Ime alata** je na bosanskom, malim slovima, u `snake_case`. Alat koji čita nosi imenicu (`zapisi`,
  `sifarnici`), a alat koji upisuje glagol (`upisi_zapis`, `obrisi_zapis`).
- **Opis** kaže šta alat vraća, kako se filtrira i u kojim jedinicama. Za upis opis uvijek završava sa
  „Prije poziva pokaži korisniku … i traži izričitu potvrdu.“
- **Parametri** imaju bosanska imena i `[Description]`. Datum je ISO, a trajanje u minutama.
- **Tijelo alata** je samo `runner.Run…(ime, argumenti, () => servis…)`, bez logike.

### 4.6 Runner i izlaz za chat

`McpToolRunner` na jednom mjestu:

1. poziva servis i neuspjeh (`OperationResult`, `DomainException`) pretvara u poruku alata na bosanskom;
2. neočekivanu grešku upisuje u log servera, a chat dobija samo „Greška na serveru. Oznaka: …“;
3. priprema izlaz (`McpOutput`):
   - najviše **500 redova po listi**, uz napomenu „suzi filter“;
   - najviše **90 000 znakova**: najduža lista se skraćuje dok odgovor ne stane, a ako ni tada ne stane,
     vraća se greška sa uputom da se suzi filter;
   - polja `…Url` ostaju samo kad je odgovor jedan zapis;
   - polja označena **`[NotForChat]`** na DTO-u se **nikad** ne šalju (zdravstveni i lični podaci, interne
     napomene). Sve što chat dobije odlazi van firme, pa se ta odluka donosi po polju, ne po alatu.
     Implementacija: modifikator `JsonTypeInfoResolver` koji izbacuje ta polja;
   - JSON ostavlja čitljiva slova č, ć, š, ž i đ (`UnsafeRelaxedJsonEscaping`), a enumi idu kao tekst;
4. **upisuje poziv u log** (`McpCalls`): vrijeme, korisnik, token, alat, argumenti, trajanje, broj redova i
   ishod. Log se čuva 90 dana, a upis u log ne smije oboriti odgovor.

### 4.7 Uputa serveru (`ServerInstructions`)

Uputu chat dobija pri spajanju. Piše se za aplikaciju i uvijek sadrži:

- jednu rečenicu o tome šta aplikacija vodi; „Odgovaraj na bosanskom.“;
- da se zapisi korisniku navode **nazivom i oznakom**, a interni Id-evi se ne prikazuju;
- da se za današnji datum i prava pozove `ko_sam_ja`;
- „Kad alat odbije, ne pokušavaj zaobići drugim alatom.“;
- ograničenje od 500 redova i „suzi filter“;
- **„Prije SVAKOG alata koji upisuje, mijenja ili briše pokaži korisniku tačno šta se mijenja (staro i novo) i
  traži izričitu potvrdu. Bez potvrde ne pozivaj.“**

### 4.8 Ekran „Pristup iz chata“ (uz `mcp.use`)

- **Novi token:** polje „Gdje se koristi“ (npr. „Laptop, Claude Desktop“). Poslije pravljenja token se
  prikaže **jednom**, uz dugmad „Kopiraj“ i gotove tekstove:
  - Claude Code:
    `claude mcp add --scope user --transport http <ime> <origin>/mcp --header "Authorization: Bearer <token>"`
  - Claude Desktop: unos u `claude_desktop_config.json` preko `npx -y mcp-remote <origin>/mcp --header
    Authorization:${IME_AUTH}`, sa tokenom u `env` (razmak u argumentu se na Windowsu lomi).
- **Moji tokeni:** naziv, kada je napravljen, do kada važi, zadnja upotreba, stanje (aktivan / opozvan /
  istekao) i „Opozovi“ uz potvrdu.
- **Šta chat može za vas:** popis alata koje korisnik ima, sa oznakom „čita“ ili „upisuje“. Server ga računa
  **istom provjerom** kao `tools/list` (`GET /api/v1/mcp/tools`), pa ekran i chat ne mogu reći različito.
- Uvodni tekst kaže da chat ima tačno prava korisnika, da prije upisa traži potvrdu i da sadržaj razgovora
  odlazi u Claude.
- Administrator korisnika opoziva i tuđe tokene. Log poziva čita onaj ko čita audit log.

### 4.9 Test pariteta (obavezan, na CI-u)

Refleksijom nad Api sklopom:

| Provjera | Poruka kad padne |
|---|---|
| Svaka akcija sa `[Http*]` ima `[McpMirrors]` nekog alata ili `[NoMcp]` | „`XController.Akcija` — dodajte MCP alat sa `[McpMirrors(…)]` ili `[NoMcp("razlog")]`.“ |
| Razlog izuzeća je rečenica (najmanje 10 znakova) | „Razlog izuzeća mora biti rečenica.“ |
| Svaki alat ima `[McpMirrors]` ili `[McpOwn]`, a zrcaljena akcija postoji | „`alat` — zrcali `X.Y`, a ta akcija ne postoji.“ |
| Skup prava alata = skup prava akcije (atributi klase i metode; „a,b“ je ILI, više atributa je I) | „`alat` — prava […], a `X.Y` traži […]. Kopirajte atribut prava sa akcije.“ |
| `ReadOnly` alata = akcija je GET | „`alat` — ReadOnly = false, a `X.Y` je GET.“ |
| Javna akcija (`[AllowAnonymous]`) se ne zrcali | „javne akcije se označe `[NoMcp]`“ |

**Integracioni test** pravi stvaran MCP poziv (`WebApplicationFactory` i MCP klijent sa tokenom), sa
**generičkim korisnicima** (`citac`, `radnik`, `bez.chata`):

- `citac` u `tools/list` vidi samo alate za čitanje, a `radnik` vidi i alate za upis;
- `citac` ne može pozvati alat za upis ni kad zna njegovo ime;
- polje sa `[NotForChat]` nije u odgovoru;
- token korisnika bez `mcp.use` dobija 401;
- svaka klasa alata je registrovana.

---

## 5. Greške

- Svaka greška API-ja ima oblik **RFC 7807 (ProblemDetails)**, uz `code` (za poruku na ekranu) i `correlationId`
  (za tehničara). Oznaka se šalje i u zaglavlju `X-Correlation-Id` na svakom odgovoru.
- Prekršeno pravilo (`DomainException`) vraća 404 / 403 / 412 / 409 / 400, a poruka je za korisnika.
- Sve ostalo vraća **500 bez detalja, ali sa oznakom**. Stack trace ne izlazi iz procesa.
- Frontend prikazuje poruku **po kodu**. Kod 401 sa isteklom sesijom briše keš i vodi na prijavu na istoj
  adresi. Zahtjevi koji vrate 4xx se ne ponavljaju, a mreža i 5xx dobijaju dva pokušaja.

---

## 6. Kontrolne liste

**Nov ekran**

- [ ] Stavka u meniju sa permisijama; ekran u ljusci; naslov u obliku „Grupa · Stavka“.
- [ ] Sva četiri stanja: učitavanje, greška sa oznakom, prazno sa izlazom, podaci.
- [ ] Samo tokeni i komponente iz `ui.tsx`, bez sirovih boja.
- [ ] Provjereno u **svijetloj i tamnoj** temi i na širini telefona (bez vodoravnog skrola stranice).
- [ ] Unos ide kroz `Modal`; radnja koja se ne vraća ide kroz `ConfirmDialog`; datum ide kroz `DateInput`.

**Nov endpoint**

- [ ] Atribut prava na akciji; opseg računa servis.
- [ ] **MCP alat** sa `[McpMirrors]` i **istim** atributom prava, ili `[NoMcp("razlog")]`.
- [ ] Alat registrovan u `AddNeAppMcp` (`WithTools<…>`).
- [ ] Osjetljiva polja DTO-a imaju `[NotForChat]`.
- [ ] Test pariteta i integracioni MCP test prolaze.

**Nov MCP alat**

- [ ] Ime na bosanskom u `snake_case`; `Title`; opis sa jedinicama; parametri sa `[Description]`.
- [ ] `ReadOnly` / `Destructive` tačno postavljeni; opis upisa traži potvrdu.
- [ ] Tijelo je samo runner i servis.
- [ ] Uputa serveru dopunjena ako alat uvodi novo pravilo.

**Prije isporuke**

- [ ] `tsc`, lint i testovi (web i server) prolaze.
- [ ] `/mcp` odbija cookie i token bez `mcp.use`.
- [ ] Ekran „Pristup iz chata“ prikazuje alate tačno po pravima.

---

## 7. Zabranjeno

- Sirove boje u komponentama; nova boja bez tokena za obje teme.
- Stanje prikazano samo bojom.
- Nativni `<input type="date">`.
- Prava provjerena samo na frontendu; druga lista prava u MCP runneru.
- MCP alat sa drugačijim pravima od akcije koju zrcali; endpoint bez alata i bez razloga.
- Cookie prijava na `/mcp`; token u adresi (URL); token u repozitoriju ili logu.
- Upis kroz chat bez prethodnog prikaza i izričite potvrde.
- Stvarna imena ljudi i podaci sa žive instance u kodu, testovima i dokumentaciji. Testovi koriste generičke
  korisnike.
