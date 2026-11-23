import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, unwrap, type AutomationResult, type PrinterCategory, type SupportStatus, type TicketDetail } from './client';

/** Os filtros da lista, com os mesmos nomes da API (e da barra de endereço). */
export interface TicketFilters {
  situacao?: SupportStatus;
  resultado?: AutomationResult;
  cliente?: string;
  categoria?: PrinterCategory;
  de?: string;
  ate?: string;
  demo?: boolean;
  busca?: string;
  pagina: number;
}

export const PAGE_SIZE = 20;

export const keys = {
  tickets: ['chamados'] as const,
  ticket: (n: number) => ['chamado', n] as const,
  summary: ['resumo'] as const,
};

export function useTickets(filters: TicketFilters) {
  return useQuery({
    queryKey: [...keys.tickets, filters],
    queryFn: async () =>
      unwrap(await api.GET('/api/chamados', { params: { query: { ...filters, tamanho: PAGE_SIZE } } })),
    placeholderData: keepPreviousData,
  });
}

export function useSummary(demo?: boolean) {
  return useQuery({
    queryKey: [...keys.summary, demo],
    queryFn: async () => unwrap(await api.GET('/api/chamados/resumo', { params: { query: { demo } } })),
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

export type TicketAction =
  | { kind: 'assumir'; technician: string }
  | { kind: 'anotar'; technician: string; text: string }
  | { kind: 'encerrar'; technician: string; note: string }
  | { kind: 'reabrir'; technician: string };

/** As ações do suporte. A resposta já é o chamado atualizado: a tela troca na hora, sem buscar de novo. */
export function useTicketAction(number: number) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (action: TicketAction): Promise<TicketDetail> => {
      const path = { params: { path: { number } } };
      switch (action.kind) {
        case 'assumir':
          return unwrap(await api.POST('/api/chamados/{number}/assumir', { ...path, body: { technician: action.technician } }));
        case 'anotar':
          return unwrap(await api.POST('/api/chamados/{number}/anotacoes', { ...path, body: { technician: action.technician, text: action.text } }));
        case 'encerrar':
          return unwrap(await api.POST('/api/chamados/{number}/encerrar', { ...path, body: { technician: action.technician, note: action.note } }));
        case 'reabrir':
          return unwrap(await api.POST('/api/chamados/{number}/reabrir', { ...path, body: { technician: action.technician } }));
      }
    },
    onSuccess: (detail) => {
      queryClient.setQueryData(keys.ticket(number), detail);
      void queryClient.invalidateQueries({ queryKey: keys.tickets });
      void queryClient.invalidateQueries({ queryKey: keys.summary });
    },
  });
}
