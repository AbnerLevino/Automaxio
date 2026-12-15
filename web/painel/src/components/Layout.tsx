import { Alert, Anchor, AppShell, Container, Group, Text, Title } from '@mantine/core';
import type { ReactNode } from 'react';
import { Link, Outlet, useLocation } from 'react-router';
import { useEnvironment } from '../api/hooks';
import { useRealtime } from '../api/realtime';
import { usePeriod } from '../period';
import { Aurora } from './Aurora';
import { PeriodBar } from './PeriodBar';

/** As quatro seções. Cada uma responde a uma pergunta sobre a automação (ver o desenho em docs/superpowers/specs). */
const sections = [
  { to: '/', label: 'Visão geral', end: true },
  { to: '/jornada', label: 'Jornada' },
  { to: '/resolucao', label: 'Resolução' },
  { to: '/atendimentos', label: 'Atendimentos' },
];

export function Layout() {
  useRealtime();
  const { data: environment } = useEnvironment();

  return (
    <AppShell header={{ height: 64 }} padding="md">
      <Aurora />
      <AppShell.Header>
        <Container size="xl" h="100%">
          <Group h="100%" justify="space-between" wrap="nowrap">
            <Group gap="xl" wrap="nowrap">
              <Anchor component={Link} to="/" underline="never" c="inherit">
                <Group gap={8} wrap="nowrap">
                  <Title order={3}>Automaxion</Title>
                  <Text c="dimmed" visibleFrom="lg">Análise da automação</Text>
                </Group>
              </Anchor>
              <Group gap="lg" component="nav" aria-label="Seções" wrap="nowrap">
                {sections.map((s) => <SectionLink key={s.to} {...s}>{s.label}</SectionLink>)}
              </Group>
            </Group>
            <PeriodBar />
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

/** Um link de seção: leva junto o período e o real/demonstração escolhidos, e marca a seção em que se está. */
function SectionLink({ to, end, children }: { to: string; end?: boolean; children: ReactNode }) {
  const { withPeriod } = usePeriod();
  const { pathname } = useLocation();
  const active = end ? pathname === to : pathname.startsWith(to);

  return (
    <Anchor component={Link} to={withPeriod(to)} underline="never" fw={active ? 700 : 500} c={active ? undefined : 'dimmed'}
      aria-current={active ? 'page' : undefined}>
      {children}
    </Anchor>
  );
}
