import { Badge, Group } from '@mantine/core';
import type { AutomationResult, DriverStatus, PrinterCategory, SupportStatus } from '../api/client';
import { automationResult, category, driverStatus, supportStatus } from '../labels';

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

export function SupportBadge({ value, assignedTo }: { value: SupportStatus; assignedTo?: string | null }) {
  const l = supportStatus[value];
  return (
    <Badge color={l.color} variant="dot">
      {l.text}
      {value === 'InProgress' && assignedTo ? ` · ${assignedTo}` : ''}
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
    <Badge color="orange" variant="outline" size="xs" title="Outros chamados da mesma impressora nesta máquina nos últimos dias">
      🔁 {count} anterior{count > 1 ? 'es' : ''}
    </Badge>
  );
}

export function Badges({ children }: { children: React.ReactNode }) {
  return <Group gap={6}>{children}</Group>;
}
