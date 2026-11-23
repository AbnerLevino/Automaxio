import {
  Accordion, Alert, Anchor, Badge, Button, Card, Code, Group, List, Loader, SimpleGrid, Stack, Switch, Table, Text, Textarea, Timeline, Title,
} from '@mantine/core';
import { notifications } from '@mantine/notifications';
import { useState } from 'react';
import { Link, useParams } from 'react-router';
import type { ActionRecord, DiagnosticReport, SupportEvent, TicketDetail, TicketListItem, TimelineEntry } from '../api/client';
import { useTicket, useTicketAction, type TicketAction } from '../api/hooks';
import { Badges, CategoryBadge, DemoBadge, DriverBadge, RepeatBadge, ResultBadge, SupportBadge } from '../components/StatusBadges';
import { printersOf } from '../equipment';
import { dateTime, duration, relative, time } from '../format';
import { actionStatus, isOpen, supportEvent, timelineKind, verdict } from '../labels';
import { useTechnician } from '../technician';

export function TicketPage() {
  const number = Number(useParams().numero);
  const { data, isPending, isError, error } = useTicket(number);

  if (isPending) return <Group justify="center" p="xl"><Loader /></Group>;
  if (isError) return <Alert color="red" title={`Chamado #${number}`}>{error.message}</Alert>;

  const { ticket, report } = data;
  return (
    <Stack gap="md">
      <Anchor component={Link} to="/chamados" size="sm">← Voltar para a lista</Anchor>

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
      </Card>

      <SimpleGrid cols={{ base: 1, lg: 2 }}>
        <TimelineCard report={report} />
        <Stack gap="md">
          <EquipmentCard report={report} ticket={ticket} />
          <ActionsCard actions={report.actions ?? []} />
          <HistoryCard detail={data} />
        </Stack>
      </SimpleGrid>

      <SupportCard detail={data} />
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
            <Title order={2}>Chamado #{ticket.number}</Title>
            {ticket.isDemo && <DemoBadge />}
            <RepeatBadge count={ticket.repeatCount} />
          </Group>
          <Text c="dimmed" mt={4}>
            {ticket.clientName} · {ticket.machineName} · {dateTime(ticket.startedAtUtc)} · duração {duration(report.startedAtUtc, report.completedAtUtc)}
          </Text>
          {report.origin && <Text size="xs" c="dimmed">Automaxion {report.origin.appVersion}</Text>}
        </div>
        <Badges>
          <ResultBadge value={ticket.automationResult} />
          <SupportBadge value={ticket.supportStatus} assignedTo={ticket.assignedTo} />
        </Badges>
      </Group>
    </Card>
  );
}

function TimelineCard({ report }: { report: DiagnosticReport }) {
  const [technical, setTechnical] = useState(false);
  const entries = (report.timeline ?? []).filter(
    (e) => e.kind !== 'StepStarted' && (technical || e.kind !== 'TechnicalNote'),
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
          {entries.map((e, i) => <Timeline.Item key={i} bullet={<Bullet entry={e} />} title={<EntryTitle entry={e} />}>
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

function EntryTitle({ entry }: { entry: TimelineEntry }) {
  const color = entry.kind === 'StepFinished' ? verdict[entry.data?.verdict ?? '']?.color
    : entry.kind === 'CauseFound' ? 'red' : entry.kind === 'Answer' ? 'blue' : undefined;
  return (
    <Group gap={6}>
      <Text size="xs" c="dimmed">{time(entry.atUtc)}</Text>
      <Text size="sm" fw={600} c={color}>{kindOf(entry).label}</Text>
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
        <Text c="dimmed" size="sm">Nenhum outro chamado desta máquina.</Text>
      ) : (
        <Stack gap={6}>
          {detail.history.map((h) => (
            <Group key={h.number} gap="xs">
              <Anchor component={Link} to={`/chamados/${h.number}`} size="sm" fw={600}>#{h.number}</Anchor>
              <Text size="sm" c="dimmed">{relative(h.receivedAtUtc)}</Text>
              <Text size="sm">{h.printerName ?? '—'} · {h.causeTitle ?? 'sem causa'}</Text>
              <ResultBadge value={h.automationResult} />
            </Group>
          ))}
        </Stack>
      )}
    </Card>
  );
}

/** O trabalho do suporte: assumir, anotar, encerrar (com o que foi feito) e reabrir. */
function SupportCard({ detail }: { detail: TicketDetail }) {
  const { ticket, events } = detail;
  const [technician] = useTechnician();
  const [note, setNote] = useState('');
  const action = useTicketAction(ticket.number);
  const open = isOpen(ticket.supportStatus);

  const run = (a: TicketAction, done: string) =>
    action.mutate(a, {
      onSuccess: () => {
        setNote('');
        notifications.show({ message: done, color: 'green' });
      },
      onError: (e) => notifications.show({ title: 'Não foi possível', message: e.message, color: 'red' }),
    });

  return (
    <Card withBorder radius="md">
      <Title order={4} mb="sm">Trabalho do suporte</Title>
      <EventList events={events} />
      {!technician ? (
        <Alert color="blue" mt="sm">Informe seu nome no topo da página para assumir, anotar ou encerrar.</Alert>
      ) : (
        <Stack gap="sm" mt="sm">
          <Textarea
            label="Anotação"
            placeholder={open ? 'O que você verificou ou fez. Para encerrar, descreva o que resolveu.' : 'Observação sobre o chamado'}
            autosize minRows={2} maxLength={2000}
            value={note} onChange={(e) => setNote(e.currentTarget.value)}
          />
          <Group gap="sm">
            {open && ticket.assignedTo !== technician && (
              <Button variant="light" loading={action.isPending} onClick={() => run({ kind: 'assumir', technician }, 'Chamado assumido.')}>
                Assumir
              </Button>
            )}
            <Button variant="default" disabled={!note.trim()} loading={action.isPending}
              onClick={() => run({ kind: 'anotar', technician, text: note }, 'Anotação registrada.')}>
              Anotar
            </Button>
            {open ? (
              <Button color="teal" disabled={!note.trim()} loading={action.isPending}
                onClick={() => run({ kind: 'encerrar', technician, note }, 'Chamado encerrado.')}>
                Encerrar
              </Button>
            ) : (
              <Button color="yellow" variant="light" loading={action.isPending}
                onClick={() => run({ kind: 'reabrir', technician }, 'Chamado reaberto.')}>
                Reabrir
              </Button>
            )}
          </Group>
          {open && <Text size="xs" c="dimmed">Para encerrar, a anotação é obrigatória: ela mostra o que a automação ainda não resolve sozinha.</Text>}
        </Stack>
      )}
    </Card>
  );
}

function EventList({ events }: { events: SupportEvent[] }) {
  if (events.length === 0) return <Text c="dimmed" size="sm">Ninguém do suporte mexeu neste chamado ainda.</Text>;
  return (
    <Stack gap={6}>
      {events.map((e, i) => (
        <div key={i}>
          <Text size="sm"><b>{e.technician}</b> {supportEvent[e.kind] ?? e.kind} <Text span size="xs" c="dimmed">{dateTime(e.atUtc)}</Text></Text>
          {e.text && <Text size="sm" c="dimmed" style={{ whiteSpace: 'pre-wrap' }}>{e.text}</Text>}
        </div>
      ))}
    </Stack>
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
