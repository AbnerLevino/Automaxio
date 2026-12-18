import { Alert, Anchor, Card, Code, Group, Loader, Stack, Table, Text, Title } from '@mantine/core';
import { Link } from 'react-router';
import type { Resolution, SharingOverview } from '../api/client';
import { useResolution, useSharing } from '../api/hooks';
import { category, driverStatus } from '../labels';
import { usePeriod } from '../period';

/** O que a automação resolve e o que não resolve: a lista do que automatizar a seguir. */
export function ResolutionPage() {
  const { period } = usePeriod();
  const { data, isPending, isError, error } = useResolution(period);

  if (isPending) return <Group justify="center" p="xl"><Loader /></Group>;
  if (isError) return <Alert color="red" title="Resolução">Não consegui carregar a análise: {error.message}</Alert>;

  return (
    <Stack gap="md">
      <Card withBorder radius="md">
        <Title order={2}>O que ela resolve e o que não resolve</Title>
        <Text c="dimmed" mt={4}>
          {data.total} atendimentos neste recorte. Em {data.withoutCause} o fluxo não achou causa: é o que ele ainda não sabe diagnosticar.
        </Text>
      </Card>
      {data.total > 0 && (
        <>
          <Next resolution={data} />
          <Causes resolution={data} />
          <Actions resolution={data} />
          <EquipmentCards resolution={data} />
        </>
      )}
      <SharingCard />
    </Stack>
  );
}

/**
 * O compartilhamento de impressora: quantos conectaram (de primeira, com o comando do erro, só com o pacote) e, por erro, qual
 * passo veio antes de cada conexão. É o que o cérebro estuda. Contagens sempre como "X de Y"; nada de porcentagem.
 */
function SharingCard() {
  const { period } = usePeriod();
  const { data, isPending, isError } = useSharing(period);
  if (isPending || isError) return null;   // um aviso a mais não pode atrapalhar o resto da página
  return <SharingBody sharing={data} />;
}

function SharingBody({ sharing }: { sharing: SharingOverview }) {
  return (
    <Card withBorder radius="md">
      <Title order={4} mb={4}>Compartilhamento de impressora</Title>
      {sharing.total === 0 ? (
        <Text size="sm" c="dimmed">Nenhum atendimento de compartilhamento neste recorte.</Text>
      ) : (
        <Stack gap="sm">
          <Text size="sm" c="dimmed">
            {sharing.connected} de {sharing.sessions} conectaram.
            {sharing.total > sharing.sessions && ` ${sharing.total - sharing.sessions} de ${sharing.total} atendimentos não chegaram a tentar conectar.`}
          </Text>
          <Group gap="xl">
            <Text size="sm">De primeira, sem ajuste: {sharing.connectedFirstTry} de {sharing.sessions}</Text>
            <Text size="sm">Com o comando do erro: {sharing.neededTargeted} de {sharing.sessions}</Text>
            <Text size="sm">Chegaram ao pacote completo: {sharing.neededPackage} de {sharing.sessions}</Text>
          </Group>

          {sharing.pairs.length > 0 && (
            <div>
              <Text size="sm" fw={600} mb={4}>Qual passo veio antes de cada conexão</Text>
              <Table.ScrollContainer minWidth={560}>
                <Table verticalSpacing="xs">
                  <Table.Thead>
                    <Table.Tr><Table.Th>Erro</Table.Th><Table.Th>Passo aplicado</Table.Th><Table.Th>Aplicado</Table.Th><Table.Th>Conectou depois</Table.Th></Table.Tr>
                  </Table.Thead>
                  <Table.Tbody>
                    {sharing.pairs.map((p) => (
                      <Table.Tr key={`${p.error}-${p.stepId}`}>
                        <Table.Td>{p.error ? <Code>{p.error}</Code> : <Text size="sm" c="dimmed">sem código</Text>}</Table.Td>
                        <Table.Td><Code>{p.stepId}</Code></Table.Td>
                        <Table.Td>{p.tried}</Table.Td>
                        <Table.Td>{p.connected} de {p.tried}</Table.Td>
                      </Table.Tr>
                    ))}
                  </Table.Tbody>
                </Table>
              </Table.ScrollContainer>
              <Text size="xs" c="dimmed" mt={4}>
                Num ajuste aplicado junto com outros, o resultado é do conjunto: é evidência, não prova de qual deles resolveu.
              </Text>
            </div>
          )}

          <Group gap="xl" align="start">
            <div>
              <Text size="sm" fw={600}>Versão da tabela de conhecimento</Text>
              {sharing.versions.map((v) => <Text key={v.version} size="sm">v{v.version}: {v.connected} de {v.sessions} conectaram</Text>)}
            </div>
            {sharing.servers.length > 0 && (
              <div>
                <Text size="sm" fw={600}>Servidores (pelo nome)</Text>
                {sharing.servers.map((s) => <Text key={s.server} size="sm">{s.server}: {s.connected} de {s.sessions} conectaram</Text>)}
              </div>
            )}
          </Group>
        </Stack>
      )}
    </Card>
  );
}

/** As causas que mais foram para o suporte sem nenhuma correção tentada: onde automatizar rende mais. Aponta o lugar, não diz como. */
function Next({ resolution }: { resolution: Resolution }) {
  const { withPeriod } = usePeriod();
  const candidates = resolution.causes
    .filter((c) => c.forwarded > 0 && c.withoutCorrection > 0)
    .sort((a, b) => b.withoutCorrection - a.withoutCorrection || b.forwarded - a.forwarded)
    .slice(0, 3);
  if (candidates.length === 0) return null;

  return (
    <Card withBorder radius="md">
      <Title order={4} mb={4}>O que automatizar a seguir</Title>
      <Text size="sm" c="dimmed" mb="sm">
        Causas que foram para o suporte e em que o fluxo não tentou nenhuma correção. É onde ele ainda não age.
      </Text>
      <Stack gap={4}>
        {candidates.map((c) => (
          <Text key={c.code} size="sm">
            <Anchor component={Link} to={withPeriod('/atendimentos', { causa: c.code })} size="sm" fw={600}>{c.title}</Anchor>
            {': '}{c.withoutCorrection} de {c.attendances} atendimentos sem correção tentada.
          </Text>
        ))}
      </Stack>
    </Card>
  );
}

function Causes({ resolution }: { resolution: Resolution }) {
  const { withPeriod } = usePeriod();
  return (
    <Card withBorder radius="md">
      <Title order={4} mb="sm">Por causa encontrada</Title>
      {resolution.causes.length === 0 ? (
        <Text size="sm" c="dimmed">Nenhuma causa foi encontrada neste recorte.</Text>
      ) : (
        <Table.ScrollContainer minWidth={560}>
          <Table verticalSpacing="xs">
            <Table.Thead>
              <Table.Tr><Table.Th>Causa</Table.Th><Table.Th>Atendimentos</Table.Th><Table.Th>Resolvidos</Table.Th><Table.Th>Encaminhados</Table.Th><Table.Th>Sem correção tentada</Table.Th></Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {resolution.causes.map((c) => (
                <Table.Tr key={c.code}>
                  <Table.Td>
                    <Anchor component={Link} to={withPeriod('/atendimentos', { causa: c.code })} size="sm" fw={600}>{c.title}</Anchor>
                  </Table.Td>
                  <Table.Td>{c.attendances}</Table.Td>
                  <Table.Td>{c.resolved} de {c.attendances}</Table.Td>
                  <Table.Td>{c.forwarded} de {c.attendances}</Table.Td>
                  <Table.Td>{c.withoutCorrection} de {c.attendances}</Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
      )}
    </Card>
  );
}

function Actions({ resolution }: { resolution: Resolution }) {
  return (
    <Card withBorder radius="md">
      <Title order={4} mb="sm">Por correção tentada</Title>
      {resolution.actions.length === 0 ? (
        <Text size="sm" c="dimmed">Nenhuma correção foi tentada neste recorte.</Text>
      ) : (
        <Table.ScrollContainer minWidth={860}>
          <Table verticalSpacing="xs">
            <Table.Thead>
              <Table.Tr>
                <Table.Th>Correção</Table.Th><Table.Th>Tentativas</Table.Th><Table.Th>Confirmadas pelo usuário</Table.Th>
                <Table.Th>Resolveram</Table.Th><Table.Th>Não resolveram</Table.Th><Table.Th>Sem conferir</Table.Th>
                <Table.Th>Falharam</Table.Th><Table.Th>Administrador não aprovou</Table.Th>
                <Table.Th>Não eram mais necessárias</Table.Th><Table.Th>Não confirmadas</Table.Th>
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {resolution.actions.map((a) => (
                <Table.Tr key={a.actionId}>
                  <Table.Td><Text size="sm" fw={600}>{a.displayName}</Text></Table.Td>
                  <Table.Td>{a.tried}</Table.Td>
                  <Table.Td>{a.confirmed} de {a.tried}</Table.Td>
                  <Table.Td>{a.resolved}</Table.Td>
                  <Table.Td>{a.notResolved}</Table.Td>
                  <Table.Td>{a.inconclusive}</Table.Td>
                  <Table.Td>{a.executionFailed}</Table.Td>
                  <Table.Td>{a.elevationDenied}</Table.Td>
                  <Table.Td>{a.preconditionFailed}</Table.Td>
                  <Table.Td>{a.notConfirmed}</Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
      )}
    </Card>
  );
}

/** Categoria, modelo e driver contra o catálogo de homologadas. Modelo fora do catálogo é dito como tal. */
function EquipmentCards({ resolution }: { resolution: Resolution }) {
  const { equipment } = resolution;
  return (
    <Card withBorder radius="md">
      <Title order={4} mb={4}>Por equipamento</Title>
      <Text size="sm" c="dimmed" mb="sm">
        {equipment.repeating} de {resolution.total} atendimentos são de impressoras que já tinham tido outro atendimento recente na mesma máquina.
      </Text>
      <Group align="start" grow>
        <Table.ScrollContainer minWidth={240}>
          <Table verticalSpacing="xs">
            <Table.Thead><Table.Tr><Table.Th>Categoria</Table.Th><Table.Th>Atendimentos</Table.Th><Table.Th>Resolvidos</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>
              {equipment.categories.map((c) => (
                <Table.Tr key={c.category ?? 'none'}>
                  <Table.Td>{c.category ? category[c.category].text : 'Não identificada'}</Table.Td>
                  <Table.Td>{c.attendances}</Table.Td>
                  <Table.Td>{c.resolved} de {c.attendances}</Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
        <Table.ScrollContainer minWidth={240}>
          <Table verticalSpacing="xs">
            <Table.Thead><Table.Tr><Table.Th>Driver</Table.Th><Table.Th>Atendimentos</Table.Th><Table.Th>Resolvidos</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>
              {equipment.drivers.map((d) => (
                <Table.Tr key={d.status}>
                  <Table.Td>{driverStatus[d.status].text}</Table.Td>
                  <Table.Td>{d.attendances}</Table.Td>
                  <Table.Td>{d.resolved} de {d.attendances}</Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
      </Group>
      {equipment.models.length > 0 && (
        <Table.ScrollContainer minWidth={420} mt="md">
          <Table verticalSpacing="xs">
            <Table.Thead><Table.Tr><Table.Th>Modelo homologado</Table.Th><Table.Th>Atendimentos</Table.Th><Table.Th>Resolvidos</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>
              {equipment.models.map((m) => (
                <Table.Tr key={`${m.brand}|${m.model}`}>
                  <Table.Td>{m.brand} {m.model}</Table.Td>
                  <Table.Td>{m.attendances}</Table.Td>
                  <Table.Td>{m.resolved} de {m.attendances}</Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
      )}
    </Card>
  );
}
