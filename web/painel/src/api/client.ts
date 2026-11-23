import createClient from 'openapi-fetch';
import type { components, paths } from './schema';

// Os tipos abaixo são GERADOS a partir da API (npm run api:tipos). Se o servidor mudar um campo,
// o TypeScript acusa aqui no painel: o contrato tem uma fonte só, o C#.
type S = components['schemas'];
export type TicketListItem = S['TicketListItem'];
export type TicketPage = S['TicketPage'];
export type TicketDetail = S['TicketDetail'];
export type TicketSummary = S['TicketSummary'];
export type DiagnosticReport = S['DiagnosticReport'];
export type TimelineEntry = S['TimelineEntry'];
export type ActionRecord = S['ActionRecord'];
export type SupportEvent = S['SupportEventDto'];
export type ClientInfo = S['ClientDto'];
export type EnvironmentInfo = S['EnvironmentInfo'];
export type AutomationResult = S['AutomationResult'];
export type SupportStatus = S['SupportStatus'];
export type TimelineKind = S['TimelineKind'];
export type PrinterCategory = S['PrinterCategory'];
export type DriverStatus = S['DriverStatus'];

export const api = createClient<paths>({
  baseUrl: typeof window === 'undefined' ? '' : window.location.origin,
  // Busca o fetch na hora de cada chamada (e não na criação), para os testes conseguirem interceptar.
  fetch: (request) => globalThis.fetch(request),
});

/** Erro de uma chamada à API, com a mensagem que o servidor mandou (ProblemDetails.detail) em português. */
export class ApiError extends Error {
  constructor(message: string, readonly status?: number) {
    super(message);
  }
}

type Result<T> = { data?: T; error?: unknown; response: Response };

/** Devolve os dados ou lança ApiError com a explicação do servidor. */
export function unwrap<T>({ data, error, response }: Result<T>): T {
  if (error !== undefined || data === undefined) {
    const detail = typeof error === 'object' && error !== null && 'detail' in error ? String(error.detail) : undefined;
    throw new ApiError(detail ?? `O servidor respondeu ${response.status}.`, response.status);
  }
  return data;
}
