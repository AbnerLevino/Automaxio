import { BarChart } from '@mantine/charts';
import {
  Alert, Card, Group, Loader, Pagination, Paper, SegmentedControl, Select, SimpleGrid, Stack, Table, Tabs, Text, TextInput, Title,
} from '@mantine/core';
import { useDebouncedValue } from '@mantine/hooks';
import { useEffect, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router';
import type { AutomationResult, PrinterCategory, SupportStatus, TicketListItem } from '../api/client';
import { PAGE_SIZE, useClients, useSummary, useTickets, type TicketFilters } from '../api/hooks';
import { Badges, CategoryBadge, DemoBadge, RepeatBadge, ResultBadge, SupportBadge } from '../components/StatusBadges';
import { relative, shortDay } from '../format';
import { automationResult, category, tabs } from '../labels';

const DEFAULT_TAB = 'AwaitingSupport';

/** Lê os filtros da barra de endereço (assim um link de lista filtrada pode ser mandado para um colega). */
function useFilters(): [TicketFilters, string, (changes: Record<string, string | undefined>) => void] {
  const [params, setParams] = useSearchParams();
  const tab = params.get('situacao') ?? DEFAULT_TAB;
  const demo = params.get('demo');
  const filters: TicketFilters = {
    situacao: tab === 'todos' ? undefined : (tab as SupportStatus),
    resultado: (params.get('resultado') as AutomationResult | null) ?? undefined,
    cliente: params.get('cliente') ?? undefined,
    categoria: (params.get('categoria') as PrinterCategory | null) ?? undefined,
    de: params.get('de') ?? undefined,
    ate: params.get('ate') ?? undefined,
    demo: demo === null ? undefined : demo === 'true',
    busca: params.get('busca') ?? undefined,
    pagina: Number(params.get('pagina') ?? '1') || 1,
  };
  const change = (changes: Record<string, string | undefined>) =>
    setParams((current) => {
      const next = new URLSearchParams(current);
      for (const [k, v] of Object.entries(changes)) {
        if (v === undefined || v === '') next.delete(k);
        else next.set(k, v);
      }
      if (!('pagina' in changes)) next.delete('pagina');   // mudou filtro: volta para a primeira página
      return next;
    });
  return [filters, tab, change];
}

export function TicketsPage() {
  const [filters, tab, change] = useFilters();
  const tickets = useTickets(filters);
  const pages = Math.max(1, Math.ceil((tickets.data?.total ?? 0) / PAGE_SIZE));

  return (
    <Stack gap="md">
      <Overview demo={filters.demo} />

      <Paper withBorder p="md" radius="md">
        <Tabs value={tab} onChange={(v) => change({ situacao: v ?? undefined })} mb="md">
          <Tabs.List>
            {tabs.map((t) => (
              <Tabs.Tab key={t.value} value={t.value}>
                {t.label}
              </Tabs.Tab>
            ))}
          </Tabs.List>
        </Tabs>

        <Filters filters={filters} change={change} />

        {tickets.isError && <Alert color="red" mt="md">Não consegui carregar os chamados: {tickets.error.message}</Alert>}
        {tickets.isPending ? (
          <Group justify="center" p="xl"><Loader /></Group>
        ) : (
          <TicketTable items={tickets.data?.items ?? []} />
        )}

        {pages > 1 && (
          <Group justify="center" mt="md">
            <Pagination total={pages} value={filters.pagina} onChange={(p) => change({ pagina: String(p) })} />
          </Group>
        )}
      </Paper>
    </Stack>
  );
}

/** Os contadores e o gráfico: quanto a automação resolve sozinha e quanto vai para o suporte. */
function Overview({ demo }: { demo?: boolean }) {
  const { data } = useSummary(demo);
  if (!data) return null;
  const r = data.real;
  const share = r.total > 0 ? Math.round((r.resolvedAutomatically / r.total) * 100) : null;

  return (
    <SimpleGrid cols={{ base: 1, md: 2 }}>
      <SimpleGrid cols={2}>
        <Stat label="Atendimentos (14 dias)" value={r.total} hint={data.demo.total > 0 ? `+ ${data.demo.total} de demonstração` : undefined} />
        <Stat label="Resolvidos sozinhos" value={r.resolvedAutomatically} hint={share !== null ? `${share}% dos atendimentos` : undefined} color="green" />
        <Stat label="Aguardando suporte" value={r.awaitingSupport} color="yellow" />
        <Stat label="Em atendimento" value={r.inProgress} color="blue" />
      </SimpleGrid>
      <Card withBorder radius="md">
        <Text size="sm" fw={600} mb="xs">Por dia: resolvidos sozinhos × encaminhados ao suporte</Text>
        <BarChart
          h={160}
          data={data.daily.map((d) => ({ dia: shortDay(d.date), 'Resolvidos sozinhos': d.resolvedAutomatically, Encaminhados: d.forwarded }))}
          dataKey="dia"
          type="stacked"
          series={[
            { name: 'Resolvidos sozinhos', color: 'green.6' },
            { name: 'Encaminhados', color: 'yellow.6' },
          ]}
          withLegend
        />
      </Card>
    </SimpleGrid>
  );
}

function Stat({ label, value, hint, color }: { label: string; value: number; hint?: string; color?: string }) {
  return (
    <Card withBorder radius="md">
      <Text size="xs" c="dimmed" tt="uppercase" fw={600}>{label}</Text>
      <Title order={2} c={color}>{value}</Title>
      {hint && <Text size="xs" c="dimmed">{hint}</Text>}
    </Card>
  );
}

function Filters({ filters, change }: { filters: TicketFilters; change: (c: Record<string, string | undefined>) => void }) {
  const { data: clients } = useClients();
  const [search, setSearch] = useState(filters.busca ?? '');
  const [debounced] = useDebouncedValue(search, 350);

  // Só reage ao texto digitado (depois de uma pausa), não a cada mudança dos outros filtros.
  useEffect(() => {
    if ((filters.busca ?? '') !== debounced) change({ busca: debounced });
  }, [debounced]);

  return (
    <Group gap="sm" align="end" wrap="wrap">
      <TextInput label="Buscar" placeholder="Máquina, impressora, causa ou #número" value={search}
        onChange={(e) => setSearch(e.currentTarget.value)} w={280} />
      <Select label="Cliente" placeholder="Todos" clearable w={200} value={filters.cliente ?? null}
        data={(clients ?? []).map((c) => ({ value: c.code, label: c.name }))}
        onChange={(v) => change({ cliente: v ?? undefined })} />
      <Select label="Categoria" placeholder="Todas" clearable w={150} value={filters.categoria ?? null}
        data={Object.entries(category).map(([value, l]) => ({ value, label: l.text }))}
        onChange={(v) => change({ categoria: v ?? undefined })} />
      <Select label="Resultado da automação" placeholder="Todos" clearable w={210} value={filters.resultado ?? null}
        data={Object.entries(automationResult).map(([value, l]) => ({ value, label: l.text }))}
        onChange={(v) => change({ resultado: v ?? undefined })} />
      <TextInput type="date" label="De" value={filters.de ?? ''} onChange={(e) => change({ de: e.currentTarget.value })} />
      <TextInput type="date" label="Até" value={filters.ate ?? ''} onChange={(e) => change({ ate: e.currentTarget.value })} />
      <SegmentedControl
        value={filters.demo === undefined ? 'todos' : String(filters.demo)}
        onChange={(v) => change({ demo: v === 'todos' ? undefined : v })}
        data={[
          { value: 'todos', label: 'Todos' },
          { value: 'false', label: 'Reais' },
          { value: 'true', label: 'Demonstração' },
        ]}
      />
    </Group>
  );
}

function TicketTable({ items }: { items: TicketListItem[] }) {
  const navigate = useNavigate();
  if (items.length === 0) return <Text c="dimmed" ta="center" p="xl">Nenhum chamado com esses filtros.</Text>;

  return (
    <Table.ScrollContainer minWidth={900} mt="md">
      <Table highlightOnHover verticalSpacing="sm">
        <Table.Thead>
          <Table.Tr>
            <Table.Th>#</Table.Th>
            <Table.Th>Recebido</Table.Th>
            <Table.Th>Cliente / máquina</Table.Th>
            <Table.Th>Impressora</Table.Th>
            <Table.Th>Causa encontrada</Table.Th>
            <Table.Th>Automação</Table.Th>
            <Table.Th>Suporte</Table.Th>
          </Table.Tr>
        </Table.Thead>
        <Table.Tbody>
          {items.map((t) => (
            <Table.Tr key={t.number} onClick={() => navigate(`/chamados/${t.number}`)} style={{ cursor: 'pointer' }}>
              <Table.Td fw={600}>#{t.number}</Table.Td>
              <Table.Td title={t.receivedAtUtc}>{relative(t.receivedAtUtc)}</Table.Td>
              <Table.Td>
                <Text size="sm" fw={500}>{t.clientName}</Text>
                <Text size="xs" c="dimmed">{t.machineName}</Text>
              </Table.Td>
              <Table.Td>
                <Text size="sm">{t.printerName ?? <Text span c="dimmed" size="sm">não identificada</Text>}</Text>
                {t.printerModel && <Text size="xs" c="dimmed">{t.printerBrand} {t.printerModel}</Text>}
                <Badges>
                  <CategoryBadge value={t.printerCategory} onlySC={t.onlySantaCatarina} />
                  {t.isDemo && <DemoBadge />}
                  <RepeatBadge count={t.repeatCount} />
                </Badges>
              </Table.Td>
              <Table.Td><Text size="sm">{t.causeTitle ?? '—'}</Text></Table.Td>
              <Table.Td><ResultBadge value={t.automationResult} /></Table.Td>
              <Table.Td><SupportBadge value={t.supportStatus} assignedTo={t.assignedTo} /></Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
    </Table.ScrollContainer>
  );
}
