import type { AutomationResult, Destination, DriverStatus, PrinterCategory, TimelineKind } from './api/client';

interface Label {
  text: string;
  color: string;
}

/** O que a automação concluiu (vem do relatório e não muda). */
export const automationResult: Record<AutomationResult, Label> = {
  Resolved: { text: 'Resolvido pela automação', color: 'green' },
  NotResolved: { text: 'Não resolvido', color: 'red' },
  Inconclusive: { text: 'Inconclusivo', color: 'gray' },
  CancelledByUser: { text: 'Cancelado pelo usuário', color: 'gray' },
  Abandoned: { text: 'Abandonado', color: 'orange' },
  Failed: { text: 'Falhou', color: 'red' },
};

/** Para onde o atendimento foi quando a automação terminou com ele. A ordem é a da barra da Visão geral. */
export const destination: Record<Destination, Label> = {
  ResolvedByAutomation: { text: 'Resolvido pela automação', color: 'green' },
  ForwardedToSupport: { text: 'Encaminhado ao suporte', color: 'yellow' },
  CancelledByUser: { text: 'Cancelado pelo usuário', color: 'gray' },
  Abandoned: { text: 'Abandonado', color: 'orange' },
  Failed: { text: 'Falhou', color: 'red' },
};

/** Os tipos de pergunta do fluxo. Pedido físico fica à parte: demora por natureza (a pessoa precisa fazer algo). */
export const questionType: Record<string, string> = {
  confirm: 'Pedido de permissão',
  choose: 'Escolha',
  physical: 'Pedido físico',
  resolved: 'Conferência com o usuário',
};

export const timelineKind: Record<TimelineKind, { label: string; symbol: string }> = {
  Narration: { label: 'Fala', symbol: '·' },
  TechnicalNote: { label: 'Nota técnica', symbol: '⚙' },
  StepStarted: { label: 'Começou a verificar', symbol: '…' },
  StepFinished: { label: 'Verificação', symbol: '✔' },
  PrintersFound: { label: 'Impressoras', symbol: '🖨' },
  PrinterStateChanged: { label: 'Estado da impressora', symbol: '◐' },
  DriverFound: { label: 'Driver', symbol: '⚙' },
  Question: { label: 'Pergunta ao usuário', symbol: '?' },
  Answer: { label: 'Resposta do usuário', symbol: '↳' },
  CauseFound: { label: 'Causa encontrada', symbol: '!' },
  NoCauseFound: { label: 'Nenhuma causa', symbol: '○' },
  Action: { label: 'Ação', symbol: '⚡' },
  Closing: { label: 'Fechamento', symbol: '■' },
  Feedback: { label: 'Avaliação', symbol: '★' },
  Interrupted: { label: 'Interrompido', symbol: '⏸' },
};

/** O veredito de cada verificação, no item "Verificação" da linha do tempo. */
export const verdict: Record<string, { symbol: string; color: string }> = {
  Healthy: { symbol: '✔', color: 'green' },
  Problem: { symbol: '✖', color: 'red' },
  NotEvaluable: { symbol: '?', color: 'gray' },
};

export const actionStatus: Record<string, Label> = {
  Resolved: { text: 'Resolvido', color: 'green' },
  NotResolved: { text: 'Não resolvido', color: 'red' },
  Inconclusive: { text: 'Sem confirmação', color: 'gray' },
  NotConfirmed: { text: 'Não confirmada', color: 'gray' },
  PreconditionFailed: { text: 'Não era mais necessária', color: 'gray' },
  ExecutionFailed: { text: 'Falhou', color: 'red' },
  ElevationDenied: { text: 'Administrador não aprovou', color: 'orange' },
};

/** As três famílias do catálogo de homologadas. */
export const category: Record<PrinterCategory, Label> = {
  Fiscal: { text: 'Fiscal', color: 'violet' },
  Thermal: { text: 'Térmica', color: 'cyan' },
  Label: { text: 'Etiqueta', color: 'lime' },
};

/** O driver instalado contra o homologado. Sem versão homologada no catálogo, nunca diz "atualizado". */
export const driverStatus: Record<DriverStatus, Label> = {
  NotRead: { text: 'Driver não lido', color: 'gray' },
  NotCatalogued: { text: 'Modelo fora do catálogo', color: 'gray' },
  ApprovedVersionUnknown: { text: 'Versão homologada desconhecida', color: 'gray' },
  Matches: { text: 'Igual ao homologado', color: 'green' },
  Older: { text: 'Anterior ao homologado', color: 'red' },
  Newer: { text: 'Mais novo que o homologado', color: 'yellow' },
  Different: { text: 'Diferente do homologado', color: 'orange' },
};
