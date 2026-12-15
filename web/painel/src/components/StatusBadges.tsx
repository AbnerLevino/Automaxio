import { Badge, Group } from '@mantine/core';
import type { AutomationResult, Destination, DriverStatus, PrinterCategory } from '../api/client';
import { automationResult, category, destination, driverStatus } from '../labels';

export function CategoryBadge({ value, onlySC }: { value?: PrinterCategory | null; onlySC?: boolean }) {
  if (!value) return null;
  return (
    <Badge color={category[value].color} variant="light" size="xs">
      {category[value].text}{onlySC ? ' · SC' : ''}
    </Badge>
  );
}

export function DriverBadge({ value }: { value: DriverStatus }) {
  return (
    <Badge color={driverStatus[value].color} variant="light" size="sm">
      {driverStatus[value].text}
    </Badge>
  );
}

export function ResultBadge({ value }: { value: AutomationResult }) {
  const l = automationResult[value];
  return (
    <Badge color={l.color} variant="light">
      {l.text}
    </Badge>
  );
}

/** Para onde o atendimento foi. */
export function DestinationBadge({ value }: { value: Destination }) {
  const l = destination[value];
  return (
    <Badge color={l.color} variant="dot">
      {l.text}
    </Badge>
  );
}

export function DemoBadge() {
  return (
    <Badge color="grape" variant="filled" size="xs">
      Demonstração
    </Badge>
  );
}

export function RepeatBadge({ count }: { count: number }) {
  if (count <= 0) return null;
  return (
    <Badge color="orange" variant="outline" size="xs" title="Outros atendimentos da mesma impressora nesta máquina nos últimos dias">
      🔁 {count} anterior{count > 1 ? 'es' : ''}
    </Badge>
  );
}

/** O que a automação ainda não coleta: aparece no lugar exato onde o dado vai entrar, em vez de um zero que pareceria real. */
export function NotCollected() {
  return (
    <Badge color="gray" variant="outline" size="xs" title="A janela do cliente ainda não registra este sinal">
      ainda não coletado
    </Badge>
  );
}

export function Badges({ children }: { children: React.ReactNode }) {
  return <Group gap={6}>{children}</Group>;
}
