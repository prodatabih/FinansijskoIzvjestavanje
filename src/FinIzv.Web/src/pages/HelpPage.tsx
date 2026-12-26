import { useNavigate } from 'react-router-dom';
import { Badge, Button, Card, CardHeader, Notice } from '../components/ui';

export function HelpPage() {
  const navigate = useNavigate();

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Uputstvo za rad u aplikaciji</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Jednostavan vodič korak po korak — od podešavanja firme i perioda, preko uvoza bilansa ili glavne knjige, do gotovih izvještaja i kontrolinga.
        </p>
      </div>

      <Notice tone="accent" title="Najbrži put do svih izvještaja (u 3 koraka)">
        Otvorite periode → uvezite <strong>Glavnu knjigu sa početnim stanjem</strong> (i potvrdite automatsko generisanje bruto bilansa) → odmah pogledajte Bilans stanja, Bilans uspjeha, Cash Flow, Executive KPI i Upravljački P&amp;L.
      </Notice>

      <div className="space-y-4">
        <Card>
          <CardHeader
            title="Korak 1 — Firma i osnovni podaci"
            actions={<Button variant="secondary" onClick={() => navigate('/firme')}>Otvori Firme</Button>}
          />
          <div className="space-y-2 p-4 text-sm text-ink">
            <p>
              Na ekranu <strong>Upravljanje → Firme</strong> vidite sve firme kojima imate pristup.
            </p>
            <ul className="list-disc space-y-1 pl-5 text-ink-soft">
              <li>Prilikom registracije automatski vam je otvorena vaša prva firma sa odabranim entitetom (<strong>Federacija BiH / RS / Brčko distrikt</strong>) i JIB-om.</li>
              <li>Podatke svoje firme (naziv, JIB, PDV status, veličinu, valutu) možete uvijek izmijeniti klikom na <strong>Uredi</strong>.</li>
              <li>Svaki korisnik ima definisan maksimalan broj firmi koje može sam otvoriti (podrazumijevano 1). Ako vodite više firmi, administrator vam u registru korisnika može povećati limit ili dodijeliti dodatne firme.</li>
            </ul>
          </div>
        </Card>

        <Card>
          <CardHeader
            title="Korak 2 — Otvaranje fiskalnih perioda"
            actions={<Button variant="secondary" onClick={() => navigate('/periodi')}>Otvori Periode</Button>}
          />
          <div className="space-y-2 p-4 text-sm text-ink">
            <p>
              Na ekranu <strong>Upravljanje → Periodi</strong> definišete godine i mjesece za koje unosite podatke.
            </p>
            <ul className="list-disc space-y-1 pl-5 text-ink-soft">
              <li>Kliknite <strong>Otvori periode</strong> i izaberite tip: <strong>Mjesečni</strong> (npr. broj perioda <code>12</code> jednim klikom otvara Jan–Dec), <strong>Kvartalni</strong> (<code>4</code>) ili <strong>Godišnji</strong>.</li>
              <li>Možete označiti i opciju <em>„Otvori i godišnji period za obuhvaćene godine“</em>. Već postojeći periodi se automatski preskaču.</li>
              <li>Kada su izvještaji završeni, period možete <strong>Zaključati</strong> da spriječite slučajne izmjene (otključavanje zahtijeva obrazloženje koje ide u revizijski log).</li>
            </ul>
          </div>
        </Card>

        <Card>
          <CardHeader
            title="Korak 3 — Uvoz podataka (dva načina)"
            actions={
              <div className="flex flex-wrap gap-2">
                <Button variant="primary" onClick={() => navigate('/kartice')}>Glavna knjiga / Kartice</Button>
                <Button variant="secondary" onClick={() => navigate('/bruto-bilans')}>Bruto bilans</Button>
              </div>
            }
          />
          <div className="space-y-3 p-4 text-sm text-ink">
            <div className="rounded border border-rule bg-ground p-3">
              <div className="flex items-center gap-2 font-semibold text-ink">
                <Badge tone="good">Preporučeno</Badge>
                <span>Način A — Uvoz cijele Glavne knjige (sa početnim stanjem)</span>
              </div>
              <p className="mt-1 text-ink-soft">
                Otvorite <strong>Podaci → Kartice konta</strong>, izaberite firmu i period (npr. godišnji) i kliknite <strong>Uvezi XLSX / CSV</strong>.
                Kada vas aplikacija pita da li fajl uključuje početno stanje, kliknite <strong>„Da — generiši i bruto bilanse“</strong>.
                Aplikacija će automatski otvoriti mjesečne periode i sračunati bruto bilanse za svaki mjesec i cijelu godinu — bez potrebe za zasebnim uvozom bilansa!
              </p>
            </div>

            <div className="rounded border border-rule bg-ground p-3">
              <div className="font-semibold text-ink">Način B — Uvoz Bruto bilansa po periodima</div>
              <p className="mt-1 text-ink-soft">
                Otvorite <strong>Podaci → Bruto bilans</strong>, izaberite firmu i period, pa kliknite <strong>Uvezi fajl (XLSX / CSV / XML)</strong>.
                Aplikacija automatski prepoznaje domaće ERP formate, provjerava ravnotežu (Duguje = Potražuje) i čuva istoriju svih verzija (ponovni uvoz za isti period ne briše stari nego ga čuva kao istorijsku verziju, dok izvještaji koriste samo najnoviji aktivni bilans).
              </p>
            </div>
          </div>
        </Card>

        <Card>
          <CardHeader
            title="Korak 4 — Mapiranje konta i poslovna politika"
            actions={
              <div className="flex flex-wrap gap-2">
                <Button variant="secondary" onClick={() => navigate('/mapiranje')}>Mapiranje konta</Button>
                <Button variant="secondary" onClick={() => navigate('/politika')}>Poslovna politika</Button>
              </div>
            }
          />
          <div className="space-y-2 p-4 text-sm text-ink">
            <ul className="list-disc space-y-1 pl-5 text-ink-soft">
              <li>Aplikacija dolazi sa ugrađenim zakonskim šemama mapiranja za <strong>FBiH (FIA)</strong> i <strong>RS (APIF)</strong>. Konta klasa <code>8</code> i <code>9</code> (vanbilansna i pogonska) automatski se isključuju iz zakonskog bilansa.</li>
              <li>Na ekranu <strong>Podaci → Mapiranje konta</strong> provjerite da li postoji neko nemapirano konto sa saldom različitim od nule — po potrebi ga mapirajte ili pokrenite automatski prijedlog.</li>
              <li>Na ekranu <strong>Podaci → Poslovna politika</strong> možete učitati PDF/DOCX dokument ili upisati tekst politike koji sistem koristi pri generisanju Bilješki uz FI.</li>
            </ul>
          </div>
        </Card>

        <Card>
          <CardHeader
            title="Korak 5 — Zakonski finansijski izvještaji"
            actions={<Button variant="secondary" onClick={() => navigate('/izvjestaji')}>Godišnji izvještaji</Button>}
          />
          <div className="space-y-2 p-4 text-sm text-ink">
            <p className="text-ink-soft">
              Na ekranu <strong>Izvještaji → Godišnji izvještaji</strong> birate firmu, tekući i uporedni period te jednim klikom pregledate:
            </p>
            <ul className="list-disc space-y-1 pl-5 text-ink-soft">
              <li><strong>Bilans stanja</strong> i <strong>Bilans uspjeha</strong> (sa razlaganjem na pojedinačna konta i Drill-downom do stavki glavne knjige).</li>
              <li><strong>Tokove gotovine</strong> (indirektna i direktna metoda) i <strong>Promjene na kapitalu</strong>.</li>
              <li><strong>Bilješke uz FI</strong> (automatski nacrt spreman za doradu i odobravanje).</li>
              <li>Sačuvane nacrte možete finalizovati i izvesti u <strong>PDF, XLSX, FIA/APIF XML i JSON</strong>.</li>
            </ul>
          </div>
        </Card>

        <Card>
          <CardHeader
            title="Korak 6 — Kontroling, Board Pack i Pitaj podatke"
            actions={
              <div className="flex flex-wrap gap-2">
                <Button variant="secondary" onClick={() => navigate('/mjesecni-pregled')}>Executive Summary</Button>
                <Button variant="secondary" onClick={() => navigate('/kontroling')}>Upravljački P&amp;L</Button>
                <Button variant="secondary" onClick={() => navigate('/budzet-forecast')}>Budžet i Šta-ako</Button>
                <Button variant="secondary" onClick={() => navigate('/pitaj-podatke')}>Pitaj podatke</Button>
              </div>
            }
          />
          <div className="space-y-2 p-4 text-sm text-ink">
            <ul className="list-disc space-y-1 pl-5 text-ink-soft">
              <li><strong>Mjesečni pregled (Executive Summary):</strong> KPI semafori (likvidnost, zaduženost, profitabilnost), rolling anomalije i preuzimanje objedinjenog <strong>Board Pack PDF / XLSX</strong> izvještaja.</li>
              <li><strong>Upravljački P&amp;L i CCC:</strong> Bruto marža, EBITDA, EBIT, Cost Waterfall, mjesečne usporedbe (MoM/YoY/YTD/LTM) i Obrtni kapital (DSO, DIO, DPO, CCC).</li>
              <li><strong>Budžet, Forecast i Šta-ako:</strong> Plan vs. Ostvarenje, Rolling Forecast do kraja godine i interaktivni klizači za simulaciju prihoda, troškova i keša.</li>
              <li><strong>Pitaj podatke:</strong> Postavite pitanje običnim jezikom (npr. <em>„Top 10 konta u klasi 5“</em>) bez ručnog pisanja formula.</li>
            </ul>
          </div>
        </Card>
      </div>
    </>
  );
}
