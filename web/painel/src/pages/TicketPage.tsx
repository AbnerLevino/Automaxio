import {
  Accordion, Alert, Anchor, Badge, Card, Code, Group, List, Loader, SimpleGrid, Stack, Switch, Table, Text, Timeline, Title,
} from '@mantine/core';
import { useState } from 'react';
import { Link, useLocation, useParams } from 'react-router';
import type { ActionRecord, DiagnosticReport, TicketDetail, TicketListItem, TimelineEntry } from '../api/client';
import { useTicket } from '../api/hooks';
import { CategoryBadge, DemoBadge, DestinationBadge, DriverBadge, RepeatBadge } from '../components/StatusBadges';
import { printersOf } from '../equipment';
import { dateTime, duration, relative, seconds, time } from '../format';
import { actionStatus, timelineKind, verdict } from '../labels';
import { usePeriod } from '../period';
import type { ListState } from './TicketsPage';

export function TicketPage() {
  const number = Number(useParams().numero);
  const { data, isPending, isError, error } = useTicket(number);
  const { withPeriod } = usePeriod();
  const from = (useLocation().state as ListState | null) ?? null;

  if (isPending) return <Group justify="center" p="xl"><Loader /></Group>;
  if (isError) return <Alert color="red" title={`Atendimento #${number}`}>{error.message}</Alert>;

  const { ticket, report } = data;
  // Voltar leva à lista exatamente como estava (com os filtros); "anterior" e "próximo" andam dentro dessa página da lista.
  const back = from ? `/atendimentos${from.list}` : withPeriod('/atendimentos');
  const index = from?.numbers.indexOf(number) ?? -1;
  const previous = index > 0 ? from!.numbers[index - 1] : undefined;
  const next = index >= 0 && index < from!.numbers.length - 1 ? from!.numbers[index + 1] : undefined;
  const go = (n: number) => ({ pathname: `/atendimentos/${n}`, state: from });

  return (
    <Stack gap="md">
      <Group justify="space-between">
        <Anchor component={Link} to={back} size="sm">← Voltar para os atendimentos</Anchor>
        <Group gap="md">
          {previous !== undefined && <Anchor component={Link} to={go(previous)} size="sm">‹ anterior (#{previous})</Anchor>}
          {next !== undefined && <Anchor component={Link} to={go(next)} size="sm">próximo (#{next}) ›</Anchor>}
        </Group>
      </Group>

      <Header detail={data} />

      <Card withBorder radius="md">
        <Title order={4} mb={6}>Resumo</Title>
        <Text>{report.closing?.message ?? ticket.summary}</Text>
        <Text size="sm" c="dimmed" mt={6}>{report.summary}</Text>
        {report.closing && (
          <Text size="xs" c="dimmed" mt={6}>
            Conclusão baseada em: {report.closing.basis === 'UserAnswer' ? 'resposta do usuário'
              : report.closing.basis === 'ObjectiveVerification' ? 'leitura do computador' : 'nada a conferir'}
          </Text>
        )}
        {report.feedback && (report.feedback.rating != null || report.feedback.comment) && (
          <Text size="sm" mt="sm">
            <b>Avaliação do usuário:</b> {report.feedback.rating != null ? `★ ${report.feedback.rating}` : 'sem nota'}
            {report.feedback.comment ? ` — “${report.feedback.comment}”` : ''}
          </Text>
        )}
      </Card>

      <SimpleGrid cols={{ base: 1, lg: 2 }}>
        <TimelineCard report={report} />
        <Stack gap="md">
          <EquipmentCard report={report} ticket={ticket} />
          <ActionsCard actions={report.actions ?? []} />
          <HistoryCard detail={data} />
        </Stack>
      </SimpleGrid>

      <TechnicalCard report={report} />
    </Stack>
  );
}

function Header({ detail }: { detail: TicketDetail }) {
  const { ticket, report } = detail;
  return (
    <Card withBorder radius="md">
      <Group justify="space-between" align="start">
        <div>
          <Group gap="sm">
            <Title order={2}>Atendimento #{ticket.number}</Title>
            {ticket.isDemo && <DemoBadge />}
            <RepeatBadge count={ticket.repeatCount} />
          </Group>
          <Text c="dimmed" mt={4}>
            {ticket.clientName} · {ticket.machineName} · {dateTime(ticket.startedAtUtc)} · duração {duration(report.startedAtUtc, report.completedAtUtc)}
          </Text>
          {report.origin && <Text size="xs" c="dimmed">Automaxion {report.origin.appVersion}</Text>}
        </div>
        <Stack gap={4} align="end">
          <Text size="xs" c="dimmed">Destino</Text>
          <DestinationBadge value={ticket.destination} />
          <Text size="xs" c="dimmed">{destinationNote[ticket.destination]}</Text>
        </Stack>
      </Group>
    </Card>
  );
}

/** O que o destino quer dizer, em uma linha. Este painel registra o que a automação fez; quem atende depois é outro painel. */
const destinationNote: Record<TicketListItem['destination'], string> = {
  ResolvedByAutomation: 'A automação resolveu; ninguém precisou agir.',
  ForwardedToSupport: 'A automação não resolveu e passou o atendimento adiante.',
  CancelledByUser: 'A pessoa parou o atendimento.',
  Abandoned: 'O atendimento ficou sem resposta e foi encerrado.',
  Failed: 'A execução falhou.',
};

/** As tentativas de conexão do compartilhamento são o centro desse atendimento: aparecem sem ligar as notas técnicas. */
const isConnectAttempt = (entry: TimelineEntry) => entry.data?.type === 'connect-attempt';

function TimelineCard({ report }: { report: DiagnosticReport }) {
  const [technical, setTechnical] = useState(false);
  const entries = (report.timeline ?? []).filter(
    (e) => e.kind !== 'StepStarted' && (technical || e.kind !== 'TechnicalNote' || isConnectAttempt(e)),
  );

  return (
    <Card withBorder radius="md">
      <Group justify="space-between" mb="sm">
        <Title order={4}>Linha do tempo</Title>
        <Switch size="xs" label="Notas técnicas" checked={technical} onChange={(e) => setTechnical(e.currentTarget.checked)} />
      </Group>
      {entries.length === 0 ? (
        <Text c="dimmed" size="sm">Este relatório não tem linha do tempo (versão anterior à 1.4).</Text>
      ) : (
        <Timeline bulletSize={22} lineWidth={2}>
          {entries.map((e, i) => <Timeline.Item key={i} bullet={<Bullet entry={e} />} title={<EntryTitle entry={e} before={before(report, e)} />}>
            <Text size="sm" c={e.kind === 'TechnicalNote' ? 'dimmed' : undefined}>{e.text}</Text>
          </Timeline.Item>)}
        </Timeline>
      )}
    </Card>
  );
}

/** O servidor aceita qualquer relatório 1.x: um tipo que este painel ainda não conhece aparece pelo nome, sem derrubar a página. */
function kindOf(entry: TimelineEntry) {
  return timelineKind[entry.kind] ?? { label: entry.kind, symbol: '·' };
}

function Bullet({ entry }: { entry: TimelineEntry }) {
  const symbol = entry.kind === 'StepFinished' ? verdict[entry.data?.verdict ?? '']?.symbol ?? '✔' : kindOf(entry).symbol;
  return <Text size="xs" fw={700}>{symbol}</Text>;
}

/** O evento que veio logo antes na linha do tempo completa (mesmo o que a tela esconde), para medir o tempo entre os dois. */
function before(report: DiagnosticReport, entry: TimelineEntry): TimelineEntry | undefined {
  const all = report.timeline ?? [];
  const index = all.indexOf(entry);
  return index > 0 ? all[index - 1] : undefined;
}

/** "+3s" desde o evento anterior; na resposta do usuário, "respondeu em 14s". Menos de 1 segundo não aparece. */
function elapsed(entry: TimelineEntry, previous?: TimelineEntry): string | null {
  if (!previous) return null;
  const gap = (new Date(entry.atUtc).getTime() - new Date(previous.atUtc).getTime()) / 1000;
  if (gap < 1) return null;
  return entry.kind === 'Answer' && previous.kind === 'Question' ? `respondeu em ${seconds(gap)}` : `+${seconds(gap)}`;
}

function EntryTitle({ entry, before: previous }: { entry: TimelineEntry; before?: TimelineEntry }) {
  const color = entry.kind === 'StepFinished' ? verdict[entry.data?.verdict ?? '']?.color
    : entry.kind === 'CauseFound' ? 'red' : entry.kind === 'Answer' ? 'blue' : undefined;
  const gap = elapsed(entry, previous);
  return (
    <Group gap={6}>
      <Text size="xs" c="dimmed">{time(entry.atUtc)}</Text>
      <Text size="sm" fw={600} c={color}>{kindOf(entry).label}</Text>
      {gap && <Text size="xs" c="dimmed">{gap}</Text>}
    </Group>
  );
}

function EquipmentCard({ report, ticket }: { report: DiagnosticReport; ticket: TicketListItem }) {
  const printers = printersOf(report);
  return (
    <Card withBorder radius="md">
      <Title order={4} mb="sm">Ficha do equipamento</Title>
      <MainPrinter ticket={ticket} />
      {printers.length === 0 ? (
        <Text c="dimmed" size="sm">A automação não chegou a listar as impressoras.</Text>
      ) : (
        <Table>
          <Table.Thead>
            <Table.Tr><Table.Th>Impressora</Table.Th><Table.Th>Tipo</Table.Th><Table.Th>Estado registrado</Table.Th></Table.Tr>
          </Table.Thead>
          <Table.Tbody>
            {printers.map((p) => (
              <Table.Tr key={p.name}>
                <Table.Td>
                  <Text size="sm" fw={p.isCause ? 700 : 400}>{p.name}</Text>
                  <Group gap={4}>
                    {p.isDefault && <Badge size="xs" variant="light">padrão</Badge>}
                    {p.isCause && <Badge size="xs" color="red" variant="light">causa</Badge>}
                  </Group>
                </Table.Td>
                <Table.Td>
                  <Text size="sm">{p.physical ? 'Física' : 'Virtual'}</Text>
                  {p.driver?.name && (
                    <Text size="xs" c="dimmed">{p.driver.name}{p.driver.version ? ` · ${p.driver.version}` : ''}</Text>
                  )}
                </Table.Td>
                <Table.Td>
                  <Text size="sm" c={p.stateKind === 'Problem' ? 'red' : p.stateKind === 'Ok' ? 'green' : 'dimmed'}>
                    {p.state ?? 'não registrado'}
                  </Text>
                </Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      )}
    </Card>
  );
}

/** A impressora do chamado contra o catálogo de homologadas: modelo, categoria e o driver instalado × homologado. */
function MainPrinter({ ticket }: { ticket: TicketListItem }) {
  if (!ticket.printerName) return null;
  return (
    <Card withBorder radius="sm" mb="sm" bg="var(--mantine-color-default-hover)">
      <Group justify="space-between" align="start">
        <div>
          <Text size="xs" c="dimmed">Impressora do chamado</Text>
          <Text fw={600}>{ticket.printerName}</Text>
          <Text size="sm">
            {ticket.printerModel ? `${ticket.printerBrand} ${ticket.printerModel} · homologada` : 'Modelo não reconhecido no catálogo de homologadas'}
          </Text>
        </div>
        <CategoryBadge value={ticket.printerCategory} onlySC={ticket.onlySantaCatarina} />
      </Group>
      <SimpleGrid cols={3} mt="xs" spacing="xs">
        <Field label="Driver instalado" value={ticket.driverName} />
        <Field label="Versão" value={ticket.driverVersion} />
        <Field label="Homologada" value={ticket.approvedDriverVersion ?? (ticket.printerModel ? 'não informada no catálogo' : undefined)} />
      </SimpleGrid>
      <Group mt="xs"><DriverBadge value={ticket.driverStatus} /></Group>
    </Card>
  );
}

function Field({ label, value }: { label: string; value?: string | null }) {
  return (
    <div>
      <Text size="xs" c="dimmed">{label}</Text>
      <Text size="sm">{value ?? '—'}</Text>
    </div>
  );
}

function ActionsCard({ actions }: { actions: ActionRecord[] }) {
  return (
    <Card withBorder radius="md">
      <Title order={4} mb="sm">Ações tentadas</Title>
      {actions.length === 0 ? (
        <Text c="dimmed" size="sm">Nenhuma: a automação não tinha correção para esta causa, ou não chegou a propor.</Text>
      ) : (
        <Stack gap="sm">
          {actions.map((a, i) => (
            <div key={i}>
              <Group gap="xs">
                <Text size="sm" fw={600}>{a.displayName}</Text>
                <Badge size="sm" color={actionStatus[a.status]?.color} variant="light">{actionStatus[a.status]?.text ?? a.status}</Badge>
                {!a.confirmed && <Badge size="sm" color="gray" variant="outline">sem confirmação do usuário</Badge>}
              </Group>
              <Text size="sm">{a.summary}</Text>
              <List size="xs" c="dimmed">
                {a.printerName && <List.Item>Impressora: {a.printerName}</List.Item>}
                {a.preconditionDetail && <List.Item>Condição: {a.preconditionDetail}</List.Item>}
                {a.executionDetail && <List.Item>Execução: {a.executionDetail}</List.Item>}
                {a.verificationDetail && <List.Item>Conferência: {a.verificationDetail}</List.Item>}
              </List>
            </div>
          ))}
        </Stack>
      )}
    </Card>
  );
}

function HistoryCard({ detail }: { detail: TicketDetail }) {
  return (
    <Card withBorder radius="md">
      <Title order={4} mb="sm">Histórico desta máquina</Title>
      {detail.history.length === 0 ? (
        <Text c="dimmed" size="sm">Nenhum outro atendimento desta máquina.</Text>
      ) : (
        <Stack gap={6}>
          {detail.history.map((h) => (
            <Group key={h.number} gap="xs">
              <Anchor component={Link} to={`/atendimentos/${h.number}`} size="sm" fw={600}>#{h.number}</Anchor>
              <Text size="sm" c="dimmed">{relative(h.startedAtUtc)}</Text>
              <Text size="sm">{h.printerName ?? '—'} · {h.causeTitle ?? 'sem causa'}</Text>
              <DestinationBadge value={h.destination} />
            </Group>
          ))}
        </Stack>
      )}
    </Card>
  );
}

function TechnicalCard({ report }: { report: DiagnosticReport }) {
  const notes = (report.timeline ?? []).filter((e) => e.kind === 'TechnicalNote');
  return (
    <Card withBorder radius="md">
      <Title order={4} mb="sm">Detalhes técnicos</Title>
      <Accordion variant="contained" multiple>
        <Accordion.Item value="evidencias">
          <Accordion.Control>Evidências ({report.evidence?.length ?? 0})</Accordion.Control>
          <Accordion.Panel>
            <List size="sm">{(report.evidence ?? []).map((e) => <List.Item key={e.id}><Code>{e.source}</Code> {e.description}</List.Item>)}</List>
          </Accordion.Panel>
        </Accordion.Item>
        <Accordion.Item value="achados">
          <Accordion.Control>Achados ({report.findings?.length ?? 0})</Accordion.Control>
          <Accordion.Panel>
            <List size="sm">{(report.findings ?? []).map((f) => <List.Item key={f.id}><b>{f.title}</b> ({f.severity}, {f.confidence}): {f.description}</List.Item>)}</List>
          </Accordion.Panel>
        </Accordion.Item>
        <Accordion.Item value="fontes">
          <Accordion.Control>Fontes consultadas ({report.sources?.length ?? 0})</Accordion.Control>
          <Accordion.Panel>
            <List size="sm">{(report.sources ?? []).map((s, i) => <List.Item key={i}>{s.name}: {s.status}{s.detail ? ` (${s.detail})` : ''}</List.Item>)}</List>
          </Accordion.Panel>
        </Accordion.Item>
        <Accordion.Item value="limitacoes">
          <Accordion.Control>Limitações ({report.limitations?.length ?? 0})</Accordion.Control>
          <Accordion.Panel>
            <List size="sm">{(report.limitations ?? []).map((l, i) => <List.Item key={i}>{l}</List.Item>)}</List>
          </Accordion.Panel>
        </Accordion.Item>
        <Accordion.Item value="notas">
          <Accordion.Control>Notas técnicas ({notes.length})</Accordion.Control>
          <Accordion.Panel>
            <List size="sm">{notes.map((n, i) => <List.Item key={i}>{n.text}</List.Item>)}</List>
          </Accordion.Panel>
        </Accordion.Item>
        <Accordion.Item value="json">
          <Accordion.Control>Relatório original (JSON, versão {report.schemaVersion})</Accordion.Control>
          <Accordion.Panel>
            <Code block style={{ maxHeight: 400, overflow: 'auto' }}>{JSON.stringify(report, null, 2)}</Code>
          </Accordion.Panel>
        </Accordion.Item>
      </Accordion>
    </Card>
  );
}
