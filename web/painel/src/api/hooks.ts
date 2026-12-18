import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api, unwrap, type AutomationResult, type Destination, type PrinterCategory } from './client';

/** O recorte que vale para todas as telas de análise: período (dias do calendário local) e real/demonstração. */
export interface PeriodFilter {
  de?: string;
  ate?: string;
  demo?: boolean;
}

/** Os filtros da lista de atendimentos, com os mesmos nomes da API (e da barra de endereço). */
export interface TicketFilters extends PeriodFilter {
  destino?: Destination;
  resultado?: AutomationResult;
  cliente?: string;
  categoria?: PrinterCategory;
  causa?: string;
  /** A chave do passo ou da pergunta onde o atendimento parou. */
  parouEm?: string;
  /** A chave de uma pergunta respondida e, junto, a resposta. */
  pergunta?: string;
  resposta?: string;
  busca?: string;
  pagina: number;
}

export const PAGE_SIZE = 20;

/** O endereço da exportação em CSV: os mesmos filtros da lista, sem a página (a planilha traz o recorte inteiro). */
export function exportUrl(filters: TicketFilters): string {
  const query = new URLSearchParams();
  for (const [key, value] of Object.entries(filters)) {
    if (key === 'pagina' || value === undefined || value === '') continue;
    query.set(key, String(value));
  }
  const text = query.toString();
  return text ? `/api/chamados/exportar?${text}` : '/api/chamados/exportar';
}

export const keys = {
  tickets: ['chamados'] as const,
  ticket: (n: number) => ['chamado', n] as const,
  analysis: ['analise'] as const,
};

export function useTickets(filters: TicketFilters) {
  return useQuery({
    queryKey: [...keys.tickets, filters],
    queryFn: async () =>
      unwrap(await api.GET('/api/chamados', { params: { query: { ...filters, tamanho: PAGE_SIZE } } })),
    placeholderData: keepPreviousData,
  });
}

export function useOverview(period: PeriodFilter) {
  return useQuery({
    queryKey: [...keys.analysis, 'visao-geral', period],
    queryFn: async () => unwrap(await api.GET('/api/analise/visao-geral', { params: { query: period } })),
    placeholderData: keepPreviousData,
  });
}

export function useJourney(period: PeriodFilter) {
  return useQuery({
    queryKey: [...keys.analysis, 'jornada', period],
    queryFn: async () => unwrap(await api.GET('/api/analise/jornada', { params: { query: period } })),
    placeholderData: keepPreviousData,
  });
}

export function useResolution(period: PeriodFilter) {
  return useQuery({
    queryKey: [...keys.analysis, 'resolucao', period],
    queryFn: async () => unwrap(await api.GET('/api/analise/resolucao', { params: { query: period } })),
    placeholderData: keepPreviousData,
  });
}

export function useTicket(number: number) {
  return useQuery({
    queryKey: keys.ticket(number),
    queryFn: async () => unwrap(await api.GET('/api/chamados/{number}', { params: { path: { number } } })),
  });
}

export function useClients() {
  return useQuery({
    queryKey: ['clientes'],
    queryFn: async () => unwrap(await api.GET('/api/clientes')),
    staleTime: 5 * 60_000,
  });
}

export function useEnvironment() {
  return useQuery({
    queryKey: ['ambiente'],
    queryFn: async () => unwrap(await api.GET('/api/ambiente')),
    staleTime: Infinity,
  });
}

/** O compartilhamento de impressora: o que a automação tentou, qual passo veio antes de cada conexão. */
export function useSharing(period: PeriodFilter) {
  return useQuery({
    queryKey: [...keys.analysis, 'compartilhamento', period],
    queryFn: async () => unwrap(await api.GET('/api/analise/compartilhamento', { params: { query: period } })),
    placeholderData: keepPreviousData,
  });
}
