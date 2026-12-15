import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { notifications } from '@mantine/notifications';
import { useQueryClient } from '@tanstack/react-query';
import { useEffect } from 'react';
import { keys } from './hooks';

/**
 * Mantém a conexão de tempo real com o servidor (SignalR). Quando um atendimento chega ou muda, as telas
 * abertas são atualizadas sozinhas, sem o técnico recarregar a página.
 */
export function useRealtime() {
  const queryClient = useQueryClient();

  useEffect(() => {
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/chamados')
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();

    connection.on('ChamadoCriado', (number: number) => {
      void queryClient.invalidateQueries({ queryKey: keys.tickets });
      void queryClient.invalidateQueries({ queryKey: keys.analysis });
      notifications.show({ title: 'Atendimento novo', message: `O atendimento #${number} acabou de chegar.`, color: 'blue' });
    });

    connection.on('ChamadoAtualizado', (number: number) => {
      void queryClient.invalidateQueries({ queryKey: keys.tickets });
      void queryClient.invalidateQueries({ queryKey: keys.analysis });
      void queryClient.invalidateQueries({ queryKey: keys.ticket(number) });
    });

    // Sem conexão em tempo real o painel continua funcionando: só não se atualiza sozinho.
    connection.start().catch(() => undefined);
    return () => {
      void connection.stop();
    };
  }, [queryClient]);
}
