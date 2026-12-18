import {
  Alert, Anchor, Badge, CloseButton, Group, Loader, Pagination, Paper, Select, Stack, Table, Text, TextInput, Title,
} from '@mantine/core';
import { useDebouncedValue } from '@mantine/hooks';
import { useEffect, useState } from 'react';
import { useLocation, useNavigate, useSearchParams } from 'react-router';
import type { Destination, PrinterCategory, TicketListItem } from '../api/client';
import { PAGE_SIZE, exportUrl, useClients, useTickets, type TicketFilters } from '../api/hooks';
import { Badges, CategoryBadge, DemoBadge, DestinationBadge, RepeatBadge } from '../components/StatusBadges';
import { relative, seconds } from '../format';
import { category, destination } from '../labels';
import { usePeriod } from '../period';

/** O que a tela empurra para a ficha, para "Voltar" e "próximo" continuarem no recorte em que a pessoa estava. */
export interface ListState {
  list: string;
  numbers: number[];
}

/** Lê os filtros da barra de endereço (assim um link de lista filtrada pode ser mandado para um colega). */
function useFilters(): [TicketFilters, (changes: Record<string, string | undefined>) => void] {
  const [params, setParams] = useSearchParams();
  const { period } = usePeriod();
  const filters: TicketFilters = {
    ...period,
    destino: (params.get('destino') as Destination | null) ?? undefined,
    cliente: params.get('cliente') ?? undefined,
    categoria: (params.get('categoria') as PrinterCategory | null) ?? undefined,
    causa: params.get('causa') ?? undefined,
    parouEm: params.get('parouEm') ?? undefined,
    pergunta: params.get('pergunta') ?? undefined,
    resposta: params.get('resposta') ?? undefined,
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
  return [filters, change];
}

/** O registro dos atendimentos: o que a automação fez em cada um e para onde ele foi. */
export function TicketsPage() {
  const [filters, change] = useFilters();
  const tickets = useTickets(filters);
  const pages = Math.max(1, Math.ceil((tickets.data?.total ?? 0) / PAGE_SIZE));

  return (
    <Stack gap="md">
      <Paper withBorder p="md" radius="md">
        <Group justify="space-between" align="start" wrap="nowrap">
          <div>
            <Title order={2} mb={4}>Atendimentos</Title>
            <Text c="dimmed" mb="md">
              {tickets.data ? `${tickets.data.total} neste recorte.` : 'Carregando…'} Clique num atendimento para ver o percurso e o laudo.
            </Text>
          </div>
          <Anchor href={exportUrl(filters)} download size="sm" title="Baixa a lista deste recorte para abrir no Excel (sem comentários dos usuários)">
            Exportar CSV
          </Anchor>
        </Group>

        <Filters filters={filters} change={change} />

        {tickets.isError && <Alert color="red" mt="md">Não consegui carregar os atendimentos: {tickets.error.message}</Alert>}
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

function Filters({ filters, change }: { filters: TicketFilters; change: (c: Record<string, string | undefined>) => void }) {
  const { data: clients } = useClients();
  const [search, setSearch] = useState(filters.busca ?? '');
  const [debounced] = useDebouncedValue(search, 350);

  // Só reage ao texto digitado (depois de uma pausa), não a cada mudança dos outros filtros.
  useEffect(() => {
    if ((filters.busca ?? '') !== debounced) change({ busca: debounced });
  }, [debounced]);

  // Os filtros que vêm de um clique nas outras telas (causa, onde parou, resposta) aparecem como etiquetas que se removem.
  const chips: { label: string; clear: Record<string, undefined> }[] = [];
  if (filters.causa) chips.push({ label: `Causa: ${filters.causa}`, clear: { causa: undefined } });
  if (filters.parouEm) chips.push({ label: `Parou em: ${filters.parouEm}`, clear: { parouEm: undefined } });
  if (filters.pergunta) {
    chips.push({
      label: filters.resposta ? `Respondeu “${filters.resposta}”` : 'Respondeu a uma pergunta',
      clear: { pergunta: undefined, resposta: undefined },
    });
  }

  return (
    <Stack gap="sm">
      <Group gap="sm" align="end" wrap="wrap">
        <TextInput label="Buscar" placeholder="Máquina, impressora, causa ou #número" value={search}
          onChange={(e) => setSearch(e.currentTarget.value)} w={280} />
        <Select label="Destino" placeholder="Todos" clearable w={230} value={filters.destino ?? null}
          data={Object.entries(destination).map(([value, l]) => ({ value, label: l.text }))}
          onChange={(v) => change({ destino: v ?? undefined })} />
        <Select label="Cliente" placeholder="Todos" clearable w={200} value={filters.cliente ?? null}
          data={(clients ?? []).map((c) => ({ value: c.code, label: c.name }))}
          onChange={(v) => change({ cliente: v ?? undefined })} />
        <Select label="Categoria" placeholder="Todas" clearable w={150} value={filters.categoria ?? null}
          data={Object.entries(category).map(([value, l]) => ({ value, label: l.text }))}
          onChange={(v) => change({ categoria: v ?? undefined })} />
      </Group>
      {chips.length > 0 && (
        <Group gap="xs">
          {chips.map((c) => (
            <Badge key={c.label} variant="light" size="lg" rightSection={<CloseButton size="xs" aria-label={`Remover filtro ${c.label}`} onClick={() => change(c.clear)} />}>
              {c.label}
            </Badge>
          ))}
        </Group>
      )}
    </Stack>
  );
}

/** "7 etapas · 2 perguntas · 4min 20s". Sem linha do tempo, diz isso (não inventa um percurso). */
function journeyText(t: TicketListItem): string {
  const { steps, questions, seconds: total } = t.journey;
  if (steps === 0 && questions === 0) return 'sem linha do tempo';
  const parts = [`${steps} ${steps === 1 ? 'etapa' : 'etapas'}`, `${questions} ${questions === 1 ? 'pergunta' : 'perguntas'}`];
  if (total != null) parts.push(seconds(total));
  return parts.join(' · ');
}

function TicketTable({ items }: { items: TicketListItem[] }) {
  const navigate = useNavigate();
  const { search } = useLocation();
  if (items.length === 0) return <Text c="dimmed" ta="center" p="xl">Nenhum atendimento com esses filtros.</Text>;

  const open = (number: number) =>
    navigate(`/atendimentos/${number}`, { state: { list: search, numbers: items.map((i) => i.number) } satisfies ListState });

  return (
    <Table.ScrollContainer minWidth={1000} mt="md">
      <Table highlightOnHover verticalSpacing="sm">
        <Table.Thead>
          <Table.Tr>
            <Table.Th>#</Table.Th>
            <Table.Th>Quando</Table.Th>
            <Table.Th>Cliente / máquina</Table.Th>
            <Table.Th>Impressora</Table.Th>
            <Table.Th>Causa encontrada</Table.Th>
            <Table.Th>Percurso</Table.Th>
            <Table.Th>Destino</Table.Th>
            <Table.Th>Nota</Table.Th>
          </Table.Tr>
        </Table.Thead>
        <Table.Tbody>
          {items.map((t) => (
            <Table.Tr key={t.number} onClick={() => open(t.number)} style={{ cursor: 'pointer' }}>
              <Table.Td fw={600}>#{t.number}</Table.Td>
              <Table.Td title={t.startedAtUtc}>{relative(t.startedAtUtc)}</Table.Td>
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
              <Table.Td><Text size="sm" c="dimmed">{journeyText(t)}</Text></Table.Td>
              <Table.Td><DestinationBadge value={t.destination} /></Table.Td>
              <Table.Td>{t.rating != null ? <Text size="sm">★ {t.rating}</Text> : <Text size="sm" c="dimmed">—</Text>}</Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
    </Table.ScrollContainer>
  );
}
