import { Group, SegmentedControl, Text } from '@mantine/core';
import { presets, usePeriod } from '../period';

/** O período e o real/demonstração: valem para todas as telas e ficam na barra de endereço. */
export function PeriodBar() {
  const { period, preset, setPreset, setDemo } = usePeriod();

  return (
    <Group gap="sm" wrap="nowrap">
      <SegmentedControl
        size="xs"
        aria-label="Período"
        value={preset === 'custom' ? '' : preset}
        onChange={setPreset}
        data={presets.map((p) => ({ value: p.value, label: p.label }))}
      />
      {preset === 'custom' && <Text size="xs" c="dimmed">{period.de} a {period.ate}</Text>}
      <SegmentedControl
        size="xs"
        aria-label="Origem dos atendimentos"
        value={period.demo === undefined ? 'todos' : String(period.demo)}
        onChange={setDemo}
        data={[
          { value: 'todos', label: 'Todos' },
          { value: 'false', label: 'Reais' },
          { value: 'true', label: 'Demonstração' },
        ]}
      />
    </Group>
  );
}
