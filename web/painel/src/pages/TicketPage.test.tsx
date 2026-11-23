import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { detail, server } from '../test/server';
import { renderAt } from '../test/render';
import { printersOf } from '../equipment';
import { report } from '../test/server';

describe('Chamado', () => {
  it('mostra o resumo, a pergunta com a resposta do usuário, a ficha, as ações e o histórico', async () => {
    renderAt('/chamados/7');

    expect(await screen.findByText('Chamado #7')).toBeInTheDocument();
    expect(screen.getByText('Você preferiu não corrigir agora. O problema continua.')).toBeInTheDocument();
    expect(screen.getByText('Posso retomar a impressora Elgin I9?')).toBeInTheDocument();
    expect(screen.getByText('Resposta do usuário')).toBeInTheDocument();
    expect(screen.getByText('causa')).toBeInTheDocument();
    expect(screen.getByText('Retomar a impressora')).toBeInTheDocument();
    expect(screen.getByText('sem confirmação do usuário')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: '#3' })).toHaveAttribute('href', '/chamados/3');
  });

  it('mostra o modelo homologado e o driver instalado sem dizer "atualizado" quando a versão homologada não é conhecida', async () => {
    renderAt('/chamados/7');

    expect(await screen.findByText('Elgin i9 · homologada')).toBeInTheDocument();
    expect(screen.getAllByText('ELGIN i9(USB)').length).toBeGreaterThan(0);
    expect(screen.getByText('não informada no catálogo')).toBeInTheDocument();
    expect(screen.getByText('Versão homologada desconhecida')).toBeInTheDocument();
    expect(screen.queryByText(/atualizado/i)).not.toBeInTheDocument();
  });

  it('impressora fora do catálogo é dita com clareza', async () => {
    server.use(http.get('*/api/chamados/:number', () => HttpResponse.json(detail({
      printerBrand: null, printerModel: null, printerCategory: null, driverStatus: 'NotCatalogued',
    }))));
    renderAt('/chamados/7');

    expect(await screen.findByText('Modelo não reconhecido no catálogo de homologadas')).toBeInTheDocument();
    expect(screen.getByText('Modelo fora do catálogo')).toBeInTheDocument();
  });

  it('esconde as notas técnicas da linha do tempo até o técnico pedir', async () => {
    renderAt('/chamados/7');
    const card = (await screen.findByRole('heading', { name: 'Linha do tempo' })).closest<HTMLElement>('.mantine-Card-root')!;
    expect(within(card).queryByText('Consultando Win32_Printer.')).not.toBeInTheDocument();

    await userEvent.click(within(card).getByLabelText('Notas técnicas'));

    expect(within(card).getByText('Consultando Win32_Printer.')).toBeInTheDocument();
  });

  it('tipo de evento que o painel não conhece (relatório mais novo) aparece pelo nome, sem derrubar a página', async () => {
    const novo = { atUtc: new Date().toISOString(), kind: 'AlgoNovo', text: 'Evento de uma versão mais nova.', data: null };
    const base = detail();
    server.use(http.get('*/api/chamados/:number', () => HttpResponse.json({
      ...base, report: { ...base.report, timeline: [...(base.report.timeline ?? []), novo] },
    })));
    renderAt('/chamados/7');

    expect(await screen.findByText('Evento de uma versão mais nova.')).toBeInTheDocument();
    expect(screen.getByText('AlgoNovo')).toBeInTheDocument();
  });

  it('sem o nome do técnico, pede o nome em vez de mostrar as ações', async () => {
    renderAt('/chamados/7');

    expect(await screen.findByText(/Informe seu nome no topo/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Encerrar' })).not.toBeInTheDocument();
  });

  it('encerrar exige anotação e envia o nome do técnico e o que foi feito', async () => {
    localStorage.setItem('automaxion.tecnico', 'Abner');
    let sent: unknown;
    server.use(http.post('*/api/chamados/:number/encerrar', async ({ request }) => {
      sent = await request.json();
      return HttpResponse.json(detail({ supportStatus: 'ClosedBySupport' }));
    }));
    renderAt('/chamados/7');

    const close = await screen.findByRole('button', { name: 'Encerrar' });
    expect(close).toBeDisabled();

    await userEvent.type(screen.getByLabelText('Anotação'), 'Atualizei o driver da Elgin I9.');
    await userEvent.click(close);

    await waitFor(() => expect(sent).toEqual({ technician: 'Abner', note: 'Atualizei o driver da Elgin I9.' }));
    expect(await screen.findByRole('button', { name: 'Reabrir' })).toBeInTheDocument();
  });

  it('mostra a explicação do servidor quando a ação é recusada', async () => {
    localStorage.setItem('automaxion.tecnico', 'Abner');
    server.use(http.post('*/api/chamados/:number/assumir', () =>
      HttpResponse.json({ title: 'Ação não permitida agora', detail: 'O chamado está fechado. Reabra antes de assumir.' }, { status: 409 })));
    renderAt('/chamados/7');

    await userEvent.click(await screen.findByRole('button', { name: 'Assumir' }));

    expect(await screen.findByText('O chamado está fechado. Reabra antes de assumir.')).toBeInTheDocument();
  });
});

describe('Ficha do equipamento', () => {
  it('monta as impressoras só com o que está na linha do tempo', () => {
    const rows = printersOf(report);

    expect(rows).toEqual([
      {
        name: 'Elgin I9', physical: true, isDefault: true, state: 'pausada', stateKind: 'Problem', isCause: true,
        driver: { name: 'ELGIN i9(USB)', version: '1.7.0.0', manufacturer: 'Elgin' },
      },
      { name: 'Microsoft Print to PDF', physical: false, isDefault: false, state: undefined, stateKind: undefined, isCause: false },
    ]);
  });

  it('sem linha do tempo (relatório antigo) não inventa impressora', () => {
    expect(printersOf({ ...report, timeline: [] })).toEqual([]);
  });
});
