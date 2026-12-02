import { useState } from 'react';
import { ApiError } from '../lib/api';
import { formatDate, formatDecimal, formatPercent } from '../lib/format';
import { DateInput } from '../components/DateInput';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  Checkbox,
  ConfirmDialog,
  EmptyState,
  ErrorNotice,
  Field,
  Input,
  Modal,
  Notice,
  ReasonDialog,
  Select,
  Spinner,
  Table,
  Td,
  Th,
  Tr,
} from '../components/ui';

/**
 * Ekran /dizajn (samo u razvoju, SKILL.md 2.10) za provjeru svih komponenti i tokena u svijetloj i tamnoj temi.
 */
export function DesignPreviewPage() {
  const [sampleDate, setSampleDate] = useState<string | null>('2026-12-02');
  const [modalOpen, setModalOpen] = useState(false);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [reasonOpen, setReasonOpen] = useState(false);
  const [lastReason, setLastReason] = useState<string | null>(null);

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Pregled dizajna (razvoj)</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Sve komponente u svim stanjima na jednom ekranu — prebacite temu u zaglavlju za provjeru kontrasta.
        </p>
      </div>

      <Card>
        <CardHeader title="Dugmad i oznake (Badge)" />
        <div className="space-y-4 p-4">
          <div className="flex flex-wrap gap-2">
            <Button variant="primary">Sačuvaj</Button>
            <Button variant="secondary">Izvoz u Excel</Button>
            <Button variant="ghost">Odustani</Button>
            <Button variant="danger">Obriši</Button>
            <Button variant="primary" disabled>Snimam…</Button>
          </div>
          <div className="flex flex-wrap gap-2">
            <Badge tone="neutral">Neutralno</Badge>
            <Badge tone="accent">U toku</Badge>
            <Badge tone="good">✓ Uravnoteženo</Badge>
            <Badge tone="warn">⚠ Čeka potvrdu</Badge>
            <Badge tone="bad">✕ Razlika</Badge>
          </div>
        </div>
      </Card>

      <Card>
        <CardHeader title="Polja forme i DateInput (dd.mm.gggg)" />
        <div className="grid grid-cols-1 gap-4 p-4 sm:grid-cols-2">
          <Field label="Tekstualno polje" hint="Pomoćna napomena ispod polja.">
            <Input placeholder="Unesite šifru…" />
          </Field>
          <Field label="Polje sa greškom" error="Šifra već postoji — izaberite drugu.">
            <Input defaultValue="TRG-01" />
          </Field>
          <Field label="Datum knjiženja" hint={`ISO vrijednost: ${sampleDate ?? 'prazno'} · Prikaz: ${formatDate(sampleDate)}`}>
            <DateInput value={sampleDate} onChange={setSampleDate} />
          </Field>
          <Field label="Izbor entiteta">
            <Select defaultValue="FBiH">
              <option value="FBiH">FBiH (FIA)</option>
              <option value="RS">Republika Srpska (APIF)</option>
            </Select>
          </Field>
          <div className="sm:col-span-2">
            <Checkbox label="Primijeni pravilo na sve otvorene periode" defaultChecked />
          </div>
        </div>
      </Card>

      <Card>
        <CardHeader title="Obavijesti (Notice), stanja i dijalozi" />
        <div className="space-y-3 p-4">
          <Notice tone="good">✓ Bruto bilans je uspješno uvezen i uravnotežen.</Notice>
          <Notice tone="warn">⚠ Pronađena su 3 nemapirana konta sa saldom različitim od nule.</Notice>
          <Notice tone="bad">✕ Aktiva i pasiva nisu u ravnoteži.</Notice>
          <ErrorNotice
            error={new ApiError(500, 'INTERNAL_SERVER_ERROR', 'Demo greška za provjeru prikaza oznake zahtjeva.', 'demo9f2a1c0b')}
            onRetry={() => undefined}
          />
          <div className="flex flex-wrap gap-2 pt-2">
            <Button variant="secondary" onClick={() => setModalOpen(true)}>Otvori Modal</Button>
            <Button variant="secondary" onClick={() => setConfirmOpen(true)}>Otvori ConfirmDialog</Button>
            <Button variant="secondary" onClick={() => setReasonOpen(true)}>Otvori ReasonDialog</Button>
          </div>
          {lastReason && <Notice tone="accent">Uneseno obrazloženje: {lastReason}</Notice>}
        </div>
      </Card>

      <Card>
        <CardHeader title="Tabela sa numeričkim kolonama i serije grafikona" />
        <Table>
          <thead>
            <tr>
              <Th>Konto</Th>
              <Th>Naziv pozicije</Th>
              <Th numeric>Duguje (KM)</Th>
              <Th numeric>Potražuje (KM)</Th>
              <Th numeric>Učešće</Th>
            </tr>
          </thead>
          <tbody>
            <Tr>
              <Td className="font-mono text-xs">6010</Td>
              <Td>Prihodi od prodaje robe</Td>
              <Td numeric>{formatDecimal(0)}</Td>
              <Td numeric>{formatDecimal(125430.5)}</Td>
              <Td numeric>{formatPercent(64.2)}</Td>
            </Tr>
            <Tr>
              <Td className="font-mono text-xs">5010</Td>
              <Td>Nabavna vrijednost prodate robe</Td>
              <Td numeric>{formatDecimal(78200.25)}</Td>
              <Td numeric>{formatDecimal(0)}</Td>
              <Td numeric>{formatPercent(null)}</Td>
            </Tr>
          </tbody>
        </Table>
        <div className="flex gap-3 p-4">
          <div className="flex items-center gap-2 text-xs text-ink-soft">
            <span className="h-3 w-3 rounded bg-chart-1" /> Serija 1 (chart-1)
          </div>
          <div className="flex items-center gap-2 text-xs text-ink-soft">
            <span className="h-3 w-3 rounded bg-chart-2" /> Serija 2 (chart-2)
          </div>
          <div className="flex items-center gap-2 text-xs text-ink-soft">
            <span className="h-3 w-3 rounded bg-chart-3" /> Serija 3 (chart-3)
          </div>
        </div>
      </Card>

      <Card>
        <Spinner />
        <EmptyState
          title="Primjer praznog stanja"
          description="Nikad prazna tabela — uvijek naslov, objašnjenje i izlazno dugme."
          action={<Button variant="primary">Dodaj stavku</Button>}
        />
      </Card>

      <Modal
        open={modalOpen}
        title="Primjer dijaloga"
        onClose={() => setModalOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)}>Odustani</Button>
            <Button variant="primary" onClick={() => setModalOpen(false)}>Sačuvaj</Button>
          </>
        }
      >
        <Field label="Naziv">
          <Input placeholder="Klik van dijaloga ne zatvara; Escape zatvara." />
        </Field>
      </Modal>

      <ConfirmDialog
        open={confirmOpen}
        title="Primjer potvrde brisanja"
        message="Zapis DEMO-01 se trajno briše sa svim stavkama. Ovo se ne može vratiti."
        confirmLabel="Obriši zapis"
        onCancel={() => setConfirmOpen(false)}
        onConfirm={() => setConfirmOpen(false)}
      />

      <ReasonDialog
        open={reasonOpen}
        title="Otključavanje zaključanog perioda"
        message="Otključavanjem perioda 2026-03 omogućavate izmjenu podataka koje su drugi već vidjeli."
        confirmLabel="Otključaj period"
        onCancel={() => setReasonOpen(false)}
        onConfirm={(r) => {
          setLastReason(r);
          setReasonOpen(false);
        }}
      />
    </>
  );
}
