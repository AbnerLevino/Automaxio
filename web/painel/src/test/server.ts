import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import type { DiagnosticReport, TicketDetail, TicketListItem, TicketPage, TicketSummary } from '../api/client';

// Uma API falsa para os testes do painel: as telas fazem as mesmas chamadas, e os testes conferem o que foi pedido.

export const ticket = (over: Partial<TicketListItem> = {}): TicketListItem => ({
  number: 7,
  receivedAtUtc: new Date().toISOString(),
  startedAtUtc: new Date().toISOString(),
  clientCode: 'MERCADO-BOM',
  clientName: 'Mercado Bom',
  machineName: 'CAIXA-02',
  isDemo: false,
  printerName: 'Elgin I9',
  printerBrand: 'Elgin',
  printerModel: 'i9',
  printerCategory: 'Thermal',
  onlySantaCatarina: false,
  driverName: 'ELGIN i9(USB)',
  driverVersion: '1.7.0.0',
  driverManufacturer: 'Elgin',
  approvedDriverVersion: null,
  driverStatus: 'ApprovedVersionUnknown',
  causeCode: 'printer.paused',
  causeTitle: 'Impressora pausada',
  automationResult: 'NotResolved',
  supportStatus: 'AwaitingSupport',
  assignedTo: null,
  rating: null,
  summary: 'Você preferiu não corrigir agora.',
  repeatCount: 0,
  ...over,
});

const at = (s: number) => new Date(Date.UTC(2026, 10, 23, 12, 0, s)).toISOString();

export const report: DiagnosticReport = {
  schemaVersion: '1.4',
  reportId: '6f1c1e1e-1111-4a4a-9b9b-000000000001',
  origin: { clientCode: 'MERCADO-BOM', machineName: 'CAIXA-02', appVersion: '1.0.0', isDemo: false },
  diagnosticId: 'printing.not-printing',
  executionStatus: 'Completed',
  overallStatus: 'ProblemConfirmed',
  startedAtUtc: at(0),
  completedAtUtc: at(48),
  summary: 'Sintoma investigado: impressora não está imprimindo.',
  findings: [{ id: 'f1', title: 'Impressora pausada', description: 'A fila está pausada.', severity: 'High', confidence: 'Confirmed', evidenceIds: [] }],
  evidence: [{ id: 'state.1', source: 'Win32_Printer', description: 'Elgin I9: pausada' }],
  sources: [{ name: 'WMI Win32_Printer', status: 'Consulted', detail: null }],
  limitations: ['Ausência de erro não prova que a impressão funciona.'],
  recommendations: [],
  actions: [{
    actionId: 'printing.printer.resume', displayName: 'Retomar a impressora', level: 'N1', printerName: 'Elgin I9',
    startedAtUtc: at(20), completedAtUtc: at(21), status: 'NotConfirmed', confirmed: false,
    summary: 'Nada foi alterado: a ação não foi confirmada.', preconditionDetail: null, executionDetail: null, verificationDetail: null,
  }],
  feedback: null,
  closing: { result: 'NotResolved', basis: 'None', message: 'Você preferiu não corrigir agora. O problema continua.' },
  errorMessage: null,
  timeline: [
    { atUtc: at(1), kind: 'PrintersFound', text: 'Impressoras encontradas: Elgin I9 (padrão), Microsoft Print to PDF (virtual).',
      data: { count: '2', physical: 'Elgin I9', virtual: 'Microsoft Print to PDF', default: 'Elgin I9' } },
    { atUtc: at(2), kind: 'StepFinished', text: 'Fila de impressão: nenhum trabalho preso.', data: { step: 'queue', verdict: 'Healthy' } },
    { atUtc: at(2), kind: 'DriverFound', text: "Elgin I9: driver 'ELGIN i9(USB)' versão 1.7.0.0.",
      data: { printer: 'Elgin I9', driver: 'ELGIN i9(USB)', version: '1.7.0.0', manufacturer: 'Elgin' } },
    { atUtc: at(3), kind: 'TechnicalNote', text: 'Consultando Win32_Printer.' },
    { atUtc: at(4), kind: 'CauseFound', text: 'Impressora pausada: a fila está pausada.', data: { code: 'printer.paused', title: 'Impressora pausada', printer: 'Elgin I9' } },
    { atUtc: at(5), kind: 'PrinterStateChanged', text: 'Elgin I9: pausada', data: { printer: 'Elgin I9', state: 'Problem' } },
    { atUtc: at(6), kind: 'Question', text: 'Posso retomar a impressora Elgin I9?', data: { type: 'confirm' } },
    { atUtc: at(20), kind: 'Answer', text: 'Não', data: { type: 'confirm', answer: 'no' } },
    { atUtc: at(21), kind: 'Closing', text: 'Você preferiu não corrigir agora.', data: { result: 'NotResolved', basis: 'None' } },
  ],
};

export const detail = (over: Partial<TicketListItem> = {}): TicketDetail => ({
  ticket: ticket(over),
  report,
  events: [],
  history: [ticket({ number: 3, causeTitle: 'Serviço de impressão parado', automationResult: 'Resolved', supportStatus: 'ClosedAutomatically' })],
});

export const summary: TicketSummary = {
  from: '2026-11-10',
  to: '2026-11-23',
  real: { total: 10, resolvedAutomatically: 7, awaitingSupport: 2, inProgress: 1, closedBySupport: 0, cancelledByUser: 0 },
  demo: { total: 3, resolvedAutomatically: 3, awaitingSupport: 0, inProgress: 0, closedBySupport: 0, cancelledByUser: 0 },
  daily: [{ date: '2026-11-23', resolvedAutomatically: 7, forwarded: 3 }],
};

/** Os pedidos que chegaram à API falsa, para os testes conferirem. */
export const requests: { method: string; url: URL; body?: unknown }[] = [];

export const page = (items: TicketListItem[]): TicketPage => ({ items, total: items.length, page: 1, pageSize: 20 });

export const server = setupServer(
  http.get('*/api/chamados', ({ request }) => {
    requests.push({ method: 'GET', url: new URL(request.url) });
    return HttpResponse.json(page([ticket()]));
  }),
  http.get('*/api/chamados/resumo', () => HttpResponse.json(summary)),
  http.get('*/api/chamados/:number', () => HttpResponse.json(detail())),
  http.get('*/api/clientes', () => HttpResponse.json([{ code: 'MERCADO-BOM', name: 'Mercado Bom', active: true }])),
  http.get('*/api/ambiente', () => HttpResponse.json({ version: '1.0.0', listeningOnNetwork: false, insecureHttpOnNetwork: false, repeatWindowDays: 30 })),
);
