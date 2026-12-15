import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeEach, describe, expect, it } from 'vitest';
import { page, requests, server, ticket } from '../test/server';
import { renderAt } from '../test/render';

const lastList = () => requests.filter((r) => r.url.pathname === '/api/chamados').at(-1)!;

describe('Atendimentos', () => {
  beforeEach(() => {
    requests.length = 0;
  });

  it('abre sem filtrar por situação de suporte: a lista é o registro de tudo que a automação atendeu', async () => {
    renderAt('/atendimentos');

    expect(await screen.findByText('Impressora pausada')).toBeInTheDocument();
    expect(lastList().url.searchParams.has('situacao')).toBe(false);
    expect(screen.queryByRole('tab')).not.toBeInTheDocument();
  });

  it('mostra cliente, máquina, impressora, percurso, destino e nota', async () => {
    server.use(http.get('*/api/chamados', () => HttpResponse.json(page([ticket({ rating: 4 })]))));
    renderAt('/atendimentos');

    const row = (await screen.findByText('#7')).closest('tr')!;
    expect(within(row).getByText('Mercado Bom')).toBeInTheDocument();
    expect(within(row).getByText('CAIXA-02')).toBeInTheDocument();
    expect(within(row).getByText('Elgin I9')).toBeInTheDocument();
    expect(within(row).getByText('7 etapas · 2 perguntas · 4min 20s')).toBeInTheDocument();
    expect(within(row).getByText('Encaminhado ao suporte')).toBeInTheDocument();
    expect(within(row).getByText('★ 4')).toBeInTheDocument();
  });

  it('mostra os selos de demonstração e de repetição', async () => {
    server.use(http.get('*/api/chamados', () => HttpResponse.json(page([ticket({ isDemo: true, repeatCount: 2 })]))));
    renderAt('/atendimentos');

    const row = (await screen.findByText('#7')).closest('tr')!;
    expect(within(row).getByText('Demonstração')).toBeInTheDocument();
    expect(within(row).getByText(/2 anteriores/)).toBeInTheDocument();
  });

  it('atendimento sem linha do tempo diz isso, em vez de inventar um percurso', async () => {
    server.use(http.get('*/api/chamados', () => HttpResponse.json(page([ticket({ journey: { steps: 0, questions: 0, seconds: 30 } })]))));
    renderAt('/atendimentos');

    expect(await screen.findByText('sem linha do tempo')).toBeInTheDocument();
  });

  it('impressora que a automação não identificou aparece como "não identificada"', async () => {
    server.use(http.get('*/api/chamados', () => HttpResponse.json(page([ticket({ printerName: null })]))));
    renderAt('/atendimentos');

    expect(await screen.findByText('não identificada')).toBeInTheDocument();
  });

  it('os filtros que vieram de um link (causa, onde parou) vão para a API e aparecem como etiquetas', async () => {
    renderAt('/atendimentos?causa=printer.paused&parouEm=queue&destino=Abandoned');

    await screen.findByText('#7');
    const query = lastList().url.searchParams;
    expect(query.get('causa')).toBe('printer.paused');
    expect(query.get('parouEm')).toBe('queue');
    expect(query.get('destino')).toBe('Abandoned');
    expect(screen.getByText('Causa: printer.paused')).toBeInTheDocument();
    expect(screen.getByText('Parou em: queue')).toBeInTheDocument();
  });

  it('remover uma etiqueta tira o filtro da barra de endereço e da pergunta à API', async () => {
    renderAt('/atendimentos?causa=printer.paused&parouEm=queue');
    await screen.findByText('Causa: printer.paused');

    await userEvent.click(screen.getByRole('button', { name: 'Remover filtro Causa: printer.paused' }));

    await waitFor(() => expect(screen.getByLabelText('endereço').textContent).toBe('/atendimentos?parouEm=queue'));
    await waitFor(() => expect(lastList().url.searchParams.has('causa')).toBe(false));
  });

  it('o período e o real/demonstração da barra de endereço também vão para a API', async () => {
    renderAt('/atendimentos?de=2026-11-10&ate=2026-11-23&demo=false');

    await screen.findByText('#7');
    const query = lastList().url.searchParams;
    expect([query.get('de'), query.get('ate'), query.get('demo')]).toEqual(['2026-11-10', '2026-11-23', 'false']);
  });

  it('escolher um destino pede só esse destino', async () => {
    renderAt('/atendimentos');
    await screen.findByText('#7');

    await userEvent.click(screen.getByRole('combobox', { name: 'Destino' }));
    await userEvent.click(await screen.findByRole('option', { name: 'Abandonado', hidden: true }));

    await waitFor(() => expect(lastList().url.searchParams.get('destino')).toBe('Abandoned'));
  });

  it('clicar numa linha abre o atendimento', async () => {
    renderAt('/atendimentos');

    await userEvent.click(await screen.findByText('#7'));

    expect(await screen.findByRole('heading', { name: 'Atendimento #7' })).toBeInTheDocument();
  });
});
