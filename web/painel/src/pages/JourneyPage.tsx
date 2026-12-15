import { Alert, Anchor, Card, Group, Loader, Progress, Stack, Table, Text, Title } from '@mantine/core';
import { Link } from 'react-router';
import type { JourneyAnalysis, QuestionStat, Timing } from '../api/client';
import { useJourney } from '../api/hooks';
import { NotCollected } from '../components/StatusBadges';
import { seconds } from '../format';
import { questionType } from '../labels';
import { usePeriod } from '../period';

/** O laboratório de fluxo: onde as pessoas travam, passo a passo. Só mostra o que a linha do tempo registrou. */
export function JourneyPage() {
  const { period } = usePeriod();
  const { data, isPending, isError, error } = useJourney(period);

  if (isPending) return <Group justify="center" p="xl"><Loader /></Group>;
  if (isError) return <Alert color="red" title="Jornada">Não consegui carregar a análise: {error.message}</Alert>;

  const withTimeline = data.attendances - data.withoutTimeline;
  return (
    <Stack gap="md">
      <Card withBorder radius="md">
        <Title order={2}>Onde as pessoas travam</Title>
        <Text c="dimmed" mt={4}>
          {withTimeline} de {data.attendances} atendimentos têm linha do tempo e entram nesta análise.
          {data.withoutTimeline > 0 && ` ${data.withoutTimeline} são de uma versão anterior do relatório e ficam de fora dos passos.`}
        </Text>
      </Card>

      {withTimeline === 0 ? (
        <Card withBorder radius="md"><Text c="dimmed">Nenhum atendimento com linha do tempo neste recorte.</Text></Card>
      ) : (
        <>
          <StepsCard journey={data} total={withTimeline} />
          <QuestionsCard questions={data.questions.filter((q) => q.type !== 'physical')} title="Perguntas ao usuário" />
          <QuestionsCard
            questions={data.questions.filter((q) => q.type === 'physical')}
            title="Pedidos físicos"
            note="Aqui o tempo até responder inclui a pessoa fazer algo (trocar a bobina, ligar a impressora): demorar é esperado."
          />
          <StoppedCard journey={data} />
        </>
      )}
    </Stack>
  );
}

/** "45s", ou "poucos dados" quando a amostra é pequena demais para uma mediana (com quantas há). */
function TimingCell({ timing }: { timing: Timing }) {
  if (timing.medianSeconds == null) {
    return <Text size="sm" c="dimmed">{timing.samples === 0 ? '—' : `poucos dados (${timing.samples})`}</Text>;
  }
  return <Text size="sm" title={`Mediana de ${timing.samples} medidas`}>{seconds(timing.medianSeconds)}</Text>;
}

function StepsCard({ journey, total }: { journey: JourneyAnalysis; total: number }) {
  const { withPeriod } = usePeriod();
  return (
    <Card withBorder radius="md">
      <Title order={4} mb="sm">Os passos, em ordem</Title>
      <Table.ScrollContainer minWidth={720}>
        <Table verticalSpacing="xs">
          <Table.Thead>
            <Table.Tr>
              <Table.Th>Passo</Table.Th>
              <Table.Th>Chegaram</Table.Th>
              <Table.Th>Seguiram</Table.Th>
              <Table.Th>Pararam aqui</Table.Th>
              <Table.Th>Tempo mediano</Table.Th>
            </Table.Tr>
          </Table.Thead>
          <Table.Tbody>
            <Table.Tr>
              <Table.Td>Boas-vindas e escolha da ajuda</Table.Td>
              <Table.Td colSpan={4}><NotCollected /></Table.Td>
            </Table.Tr>
            {journey.steps.map((s) => (
              <Table.Tr key={s.key}>
                <Table.Td>{s.label}</Table.Td>
                <Table.Td>
                  <Text size="sm">{s.arrived} de {total}</Text>
                  <Progress value={(s.arrived / total) * 100} size="xs" aria-label={`Chegaram em ${s.label}`} />
                </Table.Td>
                <Table.Td><Text size="sm">{s.continued} de {s.arrived}</Text></Table.Td>
                <Table.Td>
                  {s.stoppedHere > 0 ? (
                    <Anchor component={Link} to={withPeriod('/atendimentos', { parouEm: s.key })} size="sm" fw={600}>
                      {s.stoppedHere} de {s.arrived}
                    </Anchor>
                  ) : <Text size="sm" c="dimmed">0 de {s.arrived}</Text>}
                </Table.Td>
                <Table.Td><TimingCell timing={s.duration} /></Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      </Table.ScrollContainer>
    </Card>
  );
}

function QuestionsCard({ questions, title, note }: { questions: QuestionStat[]; title: string; note?: string }) {
  const { withPeriod } = usePeriod();
  if (questions.length === 0) return null;
  return (
    <Card withBorder radius="md">
      <Title order={4} mb={4}>{title}</Title>
      {note && <Text size="sm" c="dimmed" mb="sm">{note}</Text>}
      <Stack gap="md" mt="xs">
        {questions.map((q) => (
          <div key={q.key}>
            <Group gap="xs" align="baseline">
              <Text fw={600}>{q.text}</Text>
              <Text size="xs" c="dimmed">{questionType[q.type] ?? q.type}</Text>
            </Group>
            <Group gap="lg" mt={2}>
              <Text size="sm">Perguntada em {q.asked} atendimentos · respondida em {q.answered}</Text>
              <Group gap={4}><Text size="sm" c="dimmed">tempo até responder:</Text><TimingCell timing={q.responseTime} /></Group>
              {q.stoppedHere > 0 && (
                <Anchor component={Link} to={withPeriod('/atendimentos', { parouEm: q.key })} size="sm">
                  {q.stoppedHere} pararam aqui
                </Anchor>
              )}
            </Group>
            {q.answers.length > 0 && (
              <Group gap="md" mt={4}>
                {q.answers.map((a) => (
                  <Anchor key={a.answer} component={Link} to={withPeriod('/atendimentos', { pergunta: q.key, resposta: a.answer })} size="sm">
                    “{a.answer}”: {a.count} de {q.answered}
                  </Anchor>
                ))}
              </Group>
            )}
          </div>
        ))}
      </Stack>
    </Card>
  );
}

/** Onde terminam os cancelamentos e os abandonos, e o que ainda não dá para saber sobre eles. */
function StoppedCard({ journey }: { journey: JourneyAnalysis }) {
  const { withPeriod } = usePeriod();
  const points = [
    ...journey.steps.filter((s) => s.stoppedHere > 0).map((s) => ({ key: s.key, label: s.label, count: s.stoppedHere })),
    ...journey.questions.filter((q) => q.stoppedHere > 0).map((q) => ({ key: q.key, label: q.text, count: q.stoppedHere })),
  ].sort((a, b) => b.count - a.count);

  return (
    <Card withBorder radius="md">
      <Title order={4} mb="sm">Onde terminam os cancelamentos e os abandonos</Title>
      {points.length === 0 ? (
        <Text size="sm" c="dimmed">Ninguém cancelou nem abandonou no meio do fluxo neste recorte.</Text>
      ) : (
        <Stack gap={4}>
          {points.map((p) => (
            <Group key={p.key} gap="xs">
              <Anchor component={Link} to={withPeriod('/atendimentos', { parouEm: p.key })} size="sm" fw={600}>{p.count}</Anchor>
              <Text size="sm">pararam em “{p.label}”</Text>
            </Group>
          ))}
        </Stack>
      )}
      <Stack gap={4} mt="md">
        <Group gap="xs"><Text size="sm">Janela aberta ou escondida quando expirou:</Text><NotCollected /></Group>
        <Group gap="xs"><Text size="sm">Quem voltou pelo ícone da bandeja:</Text><NotCollected /></Group>
        <Group gap="xs"><Text size="sm">Quem abriu a janela e fechou sem iniciar:</Text><NotCollected /></Group>
      </Stack>
    </Card>
  );
}
