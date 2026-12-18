import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import type { DiagnosticReport, JourneyAnalysis, Overview, Resolution, SharingOverview, TicketDetail, TicketListItem, TicketPage } from '../api/client';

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
  destination: 'ForwardedToSupport',
  journey: { steps: 7, questions: 2, seconds: 260 },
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
  feedback: { rating: 4, comment: 'Foi rápido, mas não resolveu.' },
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
  history: [ticket({ number: 3, causeTitle: 'Serviço de impressão parado', automationResult: 'Resolved', destination: 'ResolvedByAutomation' })],
});

export const overview: Overview = {
  total: 10,
  destinations: [
    { destination: 'ResolvedByAutomation', count: 6 },
    { destination: 'ForwardedToSupport', count: 3 },
    { destination: 'CancelledByUser', count: 0 },
    { destination: 'Abandoned', count: 1 },
    { destination: 'Failed', count: 0 },
  ],
  reaction: {
    rated: 4,
    ratings: [{ rating: 1, count: 0 }, { rating: 2, count: 1 }, { rating: 3, count: 0 }, { rating: 4, count: 1 }, { rating: 5, count: 2 }],
    commented: 1,
    comments: [{ number: 9, rating: 2, text: 'Não resolveu o meu problema.', atUtc: at(0) }],
  },
  basis: { byUserAnswer: 2, byObjectiveReading: 4, notApplicable: 0 },
  attention: [{ code: 'cause-never-resolved', text: 'A causa “Impressora pausada” apareceu em 3 atendimentos e a automação não resolveu nenhum.', query: 'causa=printer.paused' }],
};

export const sharing: SharingOverview = {
  total: 6,
  sessions: 5,
  connected: 4,
  connectedFirstTry: 1,
  neededTargeted: 2,
  neededPackage: 2,
  pairs: [
    { error: '0x0000011B', stepId: 'printing.share.rpc-privacy-off', tried: 3, connected: 3 },
    { error: '0x00000035', stepId: 'printing.share.insecure-guest-on', tried: 2, connected: 0 },
  ],
  versions: [{ version: 1, sessions: 5, connected: 4 }],
  servers: [{ server: 'SERVIDOR', sessions: 4, connected: 3 }],
};

export const journey: JourneyAnalysis = {
  attendances: 10,
  withoutTimeline: 2,
  steps: [
    { key: 'spooler', label: 'Serviço de impressão', arrived: 8, continued: 7, stoppedHere: 0, duration: { samples: 8, medianSeconds: 2 } },
    { key: 'queue', label: 'Fila de impressão', arrived: 7, continued: 5, stoppedHere: 2, duration: { samples: 3, medianSeconds: null } },
  ],
  questions: [
    {
      key: 'choose:Qual impressora?', type: 'choose', text: 'Qual impressora?', asked: 6, answered: 5, stoppedHere: 1,
      answers: [{ answer: 'Epson', count: 4 }, { answer: 'Elgin', count: 1 }], responseTime: { samples: 5, medianSeconds: 7 },
    },
    {
      key: 'physical:Troque a bobina.', type: 'physical', text: 'Troque a bobina.', asked: 2, answered: 2, stoppedHere: 0,
      answers: [{ answer: 'Fiz', count: 2 }], responseTime: { samples: 2, medianSeconds: null },
    },
  ],
};

export const resolution: Resolution = {
  total: 10,
  withoutCause: 2,
  causes: [{ code: 'printer.paused', title: 'Impressora pausada', attendances: 5, resolved: 2, forwarded: 3, withoutCorrection: 4 }],
  actions: [{
    actionId: 'printing.printer.resume', displayName: 'Retomar a impressora', tried: 4, confirmed: 3, resolved: 2, notResolved: 0,
    inconclusive: 0, executionFailed: 0, elevationDenied: 0, preconditionFailed: 0, notConfirmed: 1,
  }],
  equipment: {
    categories: [{ category: 'Thermal', attendances: 6, resolved: 4 }, { category: null, attendances: 2, resolved: 0 }],
    models: [{ brand: 'Elgin', model: 'i9', category: 'Thermal', attendances: 6, resolved: 4 }],
    drivers: [{ status: 'ApprovedVersionUnknown', attendances: 6, resolved: 4 }, { status: 'NotCatalogued', attendances: 2, resolved: 0 }],
    repeating: 1,
  },
};

/** Os pedidos que chegaram à API falsa, para os testes conferirem. */
export const requests: { method: string; url: URL; body?: unknown }[] = [];

export const page = (items: TicketListItem[]): TicketPage => ({ items, total: items.length, page: 1, pageSize: 20 });

export const server = setupServer(
  http.get('*/api/chamados', ({ request }) => {
    requests.push({ method: 'GET', url: new URL(request.url) });
    return HttpResponse.json(page([ticket()]));
  }),
  http.get('*/api/chamados/:number', () => HttpResponse.json(detail())),
  http.get('*/api/analise/visao-geral', ({ request }) => {
    requests.push({ method: 'GET', url: new URL(request.url) });
    return HttpResponse.json(overview);
  }),
  http.get('*/api/analise/jornada', ({ request }) => {
    requests.push({ method: 'GET', url: new URL(request.url) });
    return HttpResponse.json(journey);
  }),
  http.get('*/api/analise/resolucao', ({ request }) => {
    requests.push({ method: 'GET', url: new URL(request.url) });
    return HttpResponse.json(resolution);
  }),
  http.get('*/api/analise/compartilhamento', ({ request }) => {
    requests.push({ method: 'GET', url: new URL(request.url) });
    return HttpResponse.json(sharing);
  }),
  http.get('*/api/clientes', () => HttpResponse.json([{ code: 'MERCADO-BOM', name: 'Mercado Bom', active: true }])),
  http.get('*/api/ambiente', () => HttpResponse.json({ version: '1.0.0', listeningOnNetwork: false, insecureHttpOnNetwork: false, repeatWindowDays: 30 })),
);
