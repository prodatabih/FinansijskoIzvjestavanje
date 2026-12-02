import { useNavigate } from 'react-router-dom';
import { Button, Card, EmptyState } from '../components/ui';

export function UnlinkedAccountPage({ onLogout }: { onLogout: () => void }) {
  return (
    <div className="flex min-h-screen items-center justify-center bg-ground p-4">
      <Card className="w-full max-w-md">
        <EmptyState
          title="Nalog nije povezan"
          description="Vaš nalog za prijavu postoji, ali još nije povezan sa korisničkim profilom i firmama u aplikaciji. Obratite se glavnom računovođi servisa radi dovršetka dodjele."
          action={
            <Button variant="secondary" onClick={onLogout}>
              Odjava
            </Button>
          }
        />
      </Card>
    </div>
  );
}

export function NoAccessPage({ fallbackPath }: { fallbackPath: string }) {
  const navigate = useNavigate();
  return (
    <Card>
      <EmptyState
        title="Nemate pristup"
        description="Vaš korisnički nalog nema potrebnu permisiju za pregled ovog ekrana."
        action={
          <Button variant="secondary" onClick={() => navigate(fallbackPath)}>
            Nazad na početak
          </Button>
        }
      />
    </Card>
  );
}

export function NotFoundPage({ fallbackPath }: { fallbackPath: string }) {
  const navigate = useNavigate();
  return (
    <Card>
      <EmptyState
        title="Stranica ne postoji"
        description="Adresa koju ste otvorili ne odgovara nijednom ekranu u aplikaciji."
        action={
          <Button variant="secondary" onClick={() => navigate(fallbackPath)}>
            Nazad na početak
          </Button>
        }
      />
    </Card>
  );
}
