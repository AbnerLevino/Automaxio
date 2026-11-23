import type { DiagnosticReport } from './api/client';

/** Uma impressora como o painel a mostra na ficha do equipamento. */
export interface PrinterRow {
  name: string;
  physical: boolean;
  isDefault: boolean;
  /** O último estado que a automação registrou ("pausada", "nada encontrado"...). */
  state?: string;
  stateKind?: string;
  isCause: boolean;
}

const SEPARATOR = ' | ';

/**
 * Monta a lista de impressoras só com o que a automação registrou na linha do tempo: as encontradas
 * (físicas e virtuais), a padrão, o último estado de cada uma e qual foi apontada como causa.
 * Nada é inventado: o que não está no relatório não aparece.
 */
export function printersOf(report: DiagnosticReport): PrinterRow[] {
  const timeline = report.timeline ?? [];
  const found = [...timeline].reverse().find((e) => e.kind === 'PrintersFound')?.data ?? {};
  const split = (value?: string) => (value ? value.split(SEPARATOR).filter(Boolean) : []);
  const causePrinter = [...timeline].reverse().find((e) => e.kind === 'CauseFound')?.data?.printer;

  const states = new Map<string, { text: string; kind?: string }>();
  for (const e of timeline) {
    if (e.kind === 'PrinterStateChanged' && e.data?.printer) {
      states.set(e.data.printer, { text: e.text.slice(e.data.printer.length + 2), kind: e.data.state });
    }
  }

  const rows = [
    ...split(found.physical).map((name) => ({ name, physical: true })),
    ...split(found.virtual).map((name) => ({ name, physical: false })),
  ];
  return rows.map(({ name, physical }) => ({
    name,
    physical,
    isDefault: found.default === name,
    state: states.get(name)?.text,
    stateKind: states.get(name)?.kind,
    isCause: causePrinter === name,
  }));
}
