import { Alert, Anchor, AppShell, Button, Container, Group, Text, TextInput, Title } from '@mantine/core';
import { useState } from 'react';
import { Link, Outlet } from 'react-router';
import { useEnvironment } from '../api/hooks';
import { useRealtime } from '../api/realtime';
import { useTechnician } from '../technician';

export function Layout() {
  useRealtime();
  const { data: environment } = useEnvironment();

  return (
    <AppShell header={{ height: 60 }} padding="md">
      <AppShell.Header>
        <Container size="xl" h="100%">
          <Group h="100%" justify="space-between">
            <Anchor component={Link} to="/chamados" underline="never" c="inherit">
              <Group gap={8}>
                <Title order={3}>Automaxion</Title>
                <Text c="dimmed">Painel do Suporte</Text>
              </Group>
            </Anchor>
            <TechnicianField />
          </Group>
        </Container>
      </AppShell.Header>
      <AppShell.Main>
        <Container size="xl">
          {environment?.listeningOnNetwork && (
            <Alert color="orange" mb="md" title="Painel aberto na rede">
              Outras máquinas da rede conseguem abrir este painel, e ele ainda não tem login.
              {environment.insecureHttpOnNetwork && ' O servidor também aceita conexões sem criptografia (modo de desenvolvimento).'}
            </Alert>
          )}
          <Outlet />
        </Container>
      </AppShell.Main>
    </AppShell>
  );
}

/** O nome do técnico (sem login ainda): fica guardado neste navegador e vai em cada ação. */
function TechnicianField() {
  const [name, save] = useTechnician();
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState('');

  if (name && !editing) {
    return (
      <Group gap="xs">
        <Text size="sm">
          Técnico: <b>{name}</b>
        </Text>
        <Button variant="subtle" size="compact-sm" onClick={() => { setDraft(name); setEditing(true); }}>
          trocar
        </Button>
      </Group>
    );
  }

  const confirm = () => {
    if (draft.trim()) {
      save(draft);
      setEditing(false);
    }
  };
  return (
    <Group gap="xs">
      <TextInput
        size="xs"
        placeholder="Seu nome, para registrar suas ações"
        value={draft}
        onChange={(e) => setDraft(e.currentTarget.value)}
        onKeyDown={(e) => e.key === 'Enter' && confirm()}
        aria-label="Nome do técnico"
        w={260}
      />
      <Button size="xs" onClick={confirm} disabled={!draft.trim()}>
        Salvar
      </Button>
    </Group>
  );
}
