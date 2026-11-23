import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeEach, describe, expect, it } from 'vitest';
import { page, requests, server, ticket } from '../test/server';
import { renderAt } from '../test/render';

describe('Lista de chamados', () => {
  beforeEach(() => {
    requests.length = 0;
  });

  it('abre na aba "Aguardando suporte" e pede só esses chamados', async () => {
    renderAt('/chamados');

    expect(await screen.findByText('Impressora pausada')).toBeInTheDocument();
    const list = requests.filter((r) => r.url.pathname === '/api/chamados');
    expect(list[0].url.searchParams.get('situacao')).toBe('AwaitingSupport');
    expect(screen.getByRole('tab', { name: 'Aguardando suporte' })).toHaveAttribute('aria-selected', 'true');
  });

  it('mostra cliente, máquina, impressora, selos de demonstração e de repetição', async () => {
    server.use(http.get('*/api/chamados', () => HttpResponse.json(page([ticket({ isDemo: true, repeatCount: 2 })]))));
    renderAt('/chamados');

    const row = (await screen.findByText('#7')).closest('tr')!;
    expect(within(row).getByText('Mercado Bom')).toBeInTheDocument();
    expect(within(row).getByText('CAIXA-02')).toBeInTheDocument();
    expect(within(row).getByText('Elgin I9')).toBeInTheDocument();
    expect(within(row).getByText('Demonstração')).toBeInTheDocument();
    expect(within(row).getByText(/2 anteriores/)).toBeInTheDocument();
    expect(within(row).getByText('Não resolvido')).toBeInTheDocument();
  });

  it('mostra os contadores do topo com a porcentagem resolvida sozinha', async () => {
    renderAt('/chamados');

    expect(await screen.findByText('70% dos atendimentos')).toBeInTheDocument();
    expect(screen.getByText('+ 3 de demonstração')).toBeInTheDocument();
  });

  it('na aba "Todos" não filtra por situação', async () => {
    renderAt('/chamados');
    await screen.findByText('#7');

    await userEvent.click(screen.getByRole('tab', { name: 'Todos' }));

    await waitFor(() => {
      const last = requests.filter((r) => r.url.pathname === '/api/chamados').at(-1)!;
      expect(last.url.searchParams.has('situacao')).toBe(false);
    });
  });

  it('impressora que a automação não identificou aparece como "não identificada"', async () => {
    server.use(http.get('*/api/chamados', () => HttpResponse.json(page([ticket({ printerName: null })]))));
    renderAt('/chamados');

    expect(await screen.findByText('não identificada')).toBeInTheDocument();
  });
});
