import type { AutomationResult, SupportStatus, TimelineKind } from './api/client';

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

/** Em que pé o chamado está no suporte. */
export const supportStatus: Record<SupportStatus, Label> = {
  AwaitingSupport: { text: 'Aguardando suporte', color: 'yellow' },
  InProgress: { text: 'Em atendimento', color: 'blue' },
  ClosedBySupport: { text: 'Encerrado pelo suporte', color: 'teal' },
  ClosedAutomatically: { text: 'Fechado automaticamente', color: 'green' },
  CancelledByUser: { text: 'Cancelado pelo usuário', color: 'gray' },
};

/** As abas da lista. A primeira é a padrão: quem abre o painel quer ver o que precisa dele. */
export const tabs: { value: SupportStatus | 'todos'; label: string }[] = [
  { value: 'AwaitingSupport', label: 'Aguardando suporte' },
  { value: 'InProgress', label: 'Em atendimento' },
  { value: 'ClosedBySupport', label: 'Encerrados' },
  { value: 'ClosedAutomatically', label: 'Resolvidos sozinhos' },
  { value: 'CancelledByUser', label: 'Cancelados' },
  { value: 'todos', label: 'Todos' },
];

export const timelineKind: Record<TimelineKind, { label: string; symbol: string }> = {
  Narration: { label: 'Fala', symbol: '·' },
  TechnicalNote: { label: 'Nota técnica', symbol: '⚙' },
  StepStarted: { label: 'Começou a verificar', symbol: '…' },
  StepFinished: { label: 'Verificação', symbol: '✔' },
  PrintersFound: { label: 'Impressoras', symbol: '🖨' },
  PrinterStateChanged: { label: 'Estado da impressora', symbol: '◐' },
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

export const supportEvent: Record<string, string> = {
  Assigned: 'assumiu',
  Note: 'anotou',
  Closed: 'encerrou',
  Reopened: 'reabriu',
};

/** Chamado aberto no suporte: aceita assumir e encerrar. */
export const isOpen = (status: SupportStatus) => status === 'AwaitingSupport' || status === 'InProgress';
