import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { notifications } from '@mantine/notifications';
import { useQueryClient } from '@tanstack/react-query';
import { useEffect } from 'react';
import { keys } from './hooks';

/** Quanto tempo esperar por mais avisos antes de atualizar as telas. Uma rajada de chegadas vira uma atualização só. */
export const BATCH_DELAY_MS = 1500;

/**
 * Junta os valores que chegam em rajada e entrega todos de uma vez, depois de `delayMs` sem novidade (debounce).
 * Em Java seria um `ScheduledExecutorService` com `schedule` cancelado e reagendado a cada evento.
 * Sem isso, 30 atendimentos chegando juntos recarregariam as telas 30 vezes e mostrariam 30 avisos.
 */
export function createBatcher<T>(delayMs: number, onFlush: (items: T[]) => void) {
  let pending: T[] = [];
  let timer: ReturnType<typeof setTimeout> | undefined;

  return {
    add(item: T) {
      pending.push(item);
      clearTimeout(timer);
      timer = setTimeout(() => {
        const items = pending;
        pending = [];
        timer = undefined;
        onFlush(items);
      }, delayMs);
    },
    /** Descarta o que ainda não foi entregue (a tela foi fechada). */
    cancel() {
      clearTimeout(timer);
      timer = undefined;
      pending = [];
    },
  };
}

/** O aviso na tela: um número só, ou a contagem quando chegaram vários juntos. */
export function arrivalMessage(numbers: number[]): string {
  return numbers.length === 1
    ? `O atendimento #${numbers[0]} acabou de chegar.`
    : `Chegaram ${numbers.length} atendimentos novos (do #${Math.min(...numbers)} ao #${Math.max(...numbers)}).`;
}

/**
 * Mantém a conexão de tempo real com o servidor (SignalR). Quando um atendimento chega ou muda, as telas
 * abertas são atualizadas sozinhas, sem recarregar a página. Avisos em rajada são juntados (ver `createBatcher`).
 */
export function useRealtime() {
  const queryClient = useQueryClient();

  useEffect(() => {
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/chamados')
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();

    const refresh = () => {
      void queryClient.invalidateQueries({ queryKey: keys.tickets });
      void queryClient.invalidateQueries({ queryKey: keys.analysis });
    };

    const created = createBatcher<number>(BATCH_DELAY_MS, (numbers) => {
      refresh();
      notifications.show({ title: 'Atendimento novo', message: arrivalMessage(numbers), color: 'blue' });
    });

    const updated = createBatcher<number>(BATCH_DELAY_MS, (numbers) => {
      refresh();
      for (const number of new Set(numbers)) void queryClient.invalidateQueries({ queryKey: keys.ticket(number) });
    });

    connection.on('ChamadoCriado', (number: number) => created.add(number));
    connection.on('ChamadoAtualizado', (number: number) => updated.add(number));

    // Sem conexão em tempo real o painel continua funcionando: só não se atualiza sozinho.
    connection.start().catch(() => undefined);
    return () => {
      created.cancel();
      updated.cancel();
      void connection.stop();
    };
  }, [queryClient]);
}
