import { Alert, Anchor, Card, Group, Loader, Progress, SimpleGrid, Stack, Text, Title } from '@mantine/core';
import { Link } from 'react-router';
import type { Overview } from '../api/client';
import { useOverview } from '../api/hooks';
import { dateTime, shortDay } from '../format';
import { destination } from '../labels';
import { usePeriod } from '../period';

/** A primeira tela: a automação está funcionando? Cada número leva aos atendimentos que o formam. */
export function OverviewPage() {
  const { period } = usePeriod();
  const { data, isPending, isError, error } = useOverview(period);

  if (isPending) return <Group justify="center" p="xl"><Loader /></Group>;
  if (isError) return <Alert color="red" title="Visão geral">Não consegui carregar a análise: {error.message}</Alert>;

  return (
    <Stack gap="md">
      <Headline overview={data} />
      {data.total > 0 && (
        <>
          <Destinations overview={data} />
          <SimpleGrid cols={{ base: 1, md: 2 }}>
            <ReactionCard overview={data} />
            <Stack gap="md">
              <BasisCard overview={data} />
              <AttentionCard overview={data} />
            </Stack>
          </SimpleGrid>
        </>
      )}
    </Stack>
  );
}

const count = (overview: Overview, value: keyof typeof destination) =>
  overview.destinations.find((d) => d.destination === value)?.count ?? 0;

function Headline({ overview }: { overview: Overview }) {
  if (overview.total === 0) {
    return (
      <Card withBorder radius="md">
        <Title order={2}>Ainda não há atendimentos neste recorte.</Title>
        <Text c="dimmed" mt={4}>Mude o período ou a origem (reais ou demonstração) no topo da página.</Text>
      </Card>
    );
  }
  const resolved = count(overview, 'ResolvedByAutomation');
  return (
    <Card withBorder radius="md">
      <Title order={2}>
        A automação fez {overview.total} {overview.total === 1 ? 'atendimento' : 'atendimentos'} e resolveu {resolved} sozinha.
      </Title>
      <Text c="dimmed" mt={4}>
        {resolved} de {overview.total}. Os outros foram encaminhados, cancelados, abandonados ou falharam: veja abaixo para onde cada um foi.
      </Text>
      {overview.previous && (
        <Text size="sm" mt={4}>
          Nos {days(overview.previous)} dias antes ({shortDay(overview.previous.from)} a {shortDay(overview.previous.to)}):{' '}
          {overview.previous.total} {overview.previous.total === 1 ? 'atendimento' : 'atendimentos'}, {overview.previous.resolved} resolvidos pela automação.
        </Text>
      )}
    </Card>
  );
}

/** Quantos dias tem o período anterior (de e até inclusivos). */
const days = (period: { from: string; to: string }) =>
  Math.round((new Date(`${period.to}T12:00:00`).getTime() - new Date(`${period.from}T12:00:00`).getTime()) / 86_400_000) + 1;

/** Para onde os atendimentos foram: uma barra só, com a contagem de cada destino na legenda (cada uma é um link). */
function Destinations({ overview }: { overview: Overview }) {
  const { withPeriod } = usePeriod();
  return (
    <Card withBorder radius="md">
      <Title order={4} mb="sm">Para onde foram os atendimentos</Title>
      <Progress.Root size={22} radius="md" aria-label="Destino dos atendimentos">
        {overview.destinations.filter((d) => d.count > 0).map((d) => (
          <Progress.Section key={d.destination} value={(d.count / overview.total) * 100} color={destination[d.destination].color}
            title={`${destination[d.destination].text}: ${d.count} de ${overview.total}`} />
        ))}
      </Progress.Root>
      <SimpleGrid cols={{ base: 1, sm: 3, lg: 5 }} mt="md">
        {overview.destinations.map((d) => (
          <div key={d.destination}>
            <Text size="xs" c="dimmed">{destination[d.destination].text}</Text>
            {d.count > 0 ? (
              <Anchor component={Link} to={withPeriod('/atendimentos', { destino: d.destination })} fw={700} size="lg">
                {d.count} de {overview.total}
              </Anchor>
            ) : (
              <Text fw={700} size="lg">0 de {overview.total}</Text>
            )}
          </div>
        ))}
      </SimpleGrid>
    </Card>
  );
}

/** Notas e comentários. Avaliar é opcional: a tela diz quantos avaliaram e não calcula média. */
function ReactionCard({ overview }: { overview: Overview }) {
  const { withPeriod } = usePeriod();
  const { reaction, total } = overview;
  return (
    <Card withBorder radius="md">
      <Title order={4} mb={4}>Como as pessoas reagiram</Title>
      <Text size="sm" c="dimmed" mb="sm">
        {reaction.rated} de {total} avaliaram o atendimento · {reaction.commented} deixaram comentário.
      </Text>

      {reaction.rated > 0 && (
        <Stack gap={4} mb="md">
          {[...reaction.ratings].sort((a, b) => b.rating - a.rating).map((r) => (
            <Group key={r.rating} gap="xs" wrap="nowrap">
              <Text size="sm" w={50}>★ {r.rating}</Text>
              <Progress value={reaction.rated > 0 ? (r.count / reaction.rated) * 100 : 0} color="yellow" size="sm" style={{ flex: 1 }}
                aria-label={`Nota ${r.rating}`} />
              <Text size="sm" w={70} ta="right">{r.count} de {reaction.rated}</Text>
            </Group>
          ))}
        </Stack>
      )}

      <Text size="sm" fw={600} mb={4}>Comentários recentes</Text>
      {reaction.comments.length === 0 ? (
        <Text size="sm" c="dimmed">Nenhum comentário neste recorte.</Text>
      ) : (
        <Stack gap="xs">
          {reaction.comments.map((c) => (
            <div key={c.number}>
              <Group gap="xs">
                <Anchor component={Link} to={withPeriod(`/atendimentos/${c.number}`)} size="sm" fw={600}>#{c.number}</Anchor>
                {c.rating != null && <Text size="xs" c="dimmed">★ {c.rating}</Text>}
                <Text size="xs" c="dimmed">{dateTime(c.atUtc)}</Text>
              </Group>
              <Text size="sm" style={{ whiteSpace: 'pre-wrap' }}>{c.text}</Text>
            </div>
          ))}
        </Stack>
      )}
    </Card>
  );
}

/** Dos resolvidos, em que a conclusão se apoia: leitura do computador pesa mais que a palavra do usuário. */
function BasisCard({ overview }: { overview: Overview }) {
  const resolved = count(overview, 'ResolvedByAutomation');
  const { basis } = overview;
  return (
    <Card withBorder radius="md">
      <Title order={4} mb={4}>Em que a conclusão se apoia</Title>
      {resolved === 0 ? (
        <Text size="sm" c="dimmed">Nenhum atendimento resolvido neste recorte.</Text>
      ) : (
        <Stack gap={2}>
          <Text size="sm">{basis.byObjectiveReading} de {resolved} resolvidos foram confirmados pela leitura do computador.</Text>
          <Text size="sm">{basis.byUserAnswer} de {resolved} só pela palavra do usuário.</Text>
          {basis.notApplicable > 0 && <Text size="sm">{basis.notApplicable} de {resolved} sem nada a conferir.</Text>}
        </Stack>
      )}
    </Card>
  );
}

/** Frases geradas por regra sobre os números. Apontam o que os dados mostram, nunca o motivo. */
function AttentionCard({ overview }: { overview: Overview }) {
  const { withPeriod } = usePeriod();
  return (
    <Card withBorder radius="md">
      <Title order={4} mb={4}>Merece atenção</Title>
      {overview.attention.length === 0 ? (
        <Text size="sm" c="dimmed">Nenhuma regra de atenção disparou neste recorte.</Text>
      ) : (
        <Stack gap="xs">
          {overview.attention.map((a, i) => (
            <Text key={i} size="sm">
              {a.text}{' '}
              {a.query && <Anchor component={Link} to={withPeriod('/atendimentos', a.query)} size="sm">ver atendimentos</Anchor>}
            </Text>
          ))}
        </Stack>
      )}
    </Card>
  );
}
