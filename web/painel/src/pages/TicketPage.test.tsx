import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { detail, report, server } from '../test/server';
import { renderAt } from '../test/render';
import { printersOf } from '../equipment';

describe('Atendimento', () => {
  it('mostra o resumo, a pergunta com a resposta do usuário, a ficha, as ações e o histórico', async () => {
    renderAt('/atendimentos/7');

    expect(await screen.findByRole('heading', { name: 'Atendimento #7' })).toBeInTheDocument();
    expect(screen.getByText('Você preferiu não corrigir agora. O problema continua.')).toBeInTheDocument();
    expect(screen.getByText('Posso retomar a impressora Elgin I9?')).toBeInTheDocument();
    expect(screen.getByText('Resposta do usuário')).toBeInTheDocument();
    expect(screen.getByText('causa')).toBeInTheDocument();
    expect(screen.getByText('Retomar a impressora')).toBeInTheDocument();
    expect(screen.getByText('sem confirmação do usuário')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: '#3' })).toHaveAttribute('href', '/atendimentos/3');
  });

  it('mostra para onde o atendimento foi, sem nada do trabalho do suporte', async () => {
    renderAt('/atendimentos/7');

    expect(await screen.findByText('A automação não resolveu e passou o atendimento adiante.')).toBeInTheDocument();
    expect(screen.queryByText('Trabalho do suporte')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Assumir|Encerrar|Reabrir|Anotar/ })).not.toBeInTheDocument();
  });

  it('mostra a nota e o comentário que o usuário deixou', async () => {
    renderAt('/atendimentos/7');

    expect(await screen.findByText(/Foi rápido, mas não resolveu\./)).toBeInTheDocument();
    expect(screen.getByText(/★ 4/)).toBeInTheDocument();
  });

  it('mostra o tempo entre os eventos e quanto o usuário levou para responder', async () => {
    renderAt('/atendimentos/7');

    expect(await screen.findByText('respondeu em 14s')).toBeInTheDocument();
  });

  it('mostra o modelo homologado e o driver instalado sem dizer "atualizado" quando a versão homologada não é conhecida', async () => {
    renderAt('/atendimentos/7');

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
    renderAt('/atendimentos/7');

    expect(await screen.findByText('Modelo não reconhecido no catálogo de homologadas')).toBeInTheDocument();
    expect(screen.getByText('Modelo fora do catálogo')).toBeInTheDocument();
  });

  it('esconde as notas técnicas da linha do tempo até a pessoa pedir', async () => {
    renderAt('/atendimentos/7');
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
    renderAt('/atendimentos/7');

    expect(await screen.findByText('Evento de uma versão mais nova.')).toBeInTheDocument();
    expect(screen.getByText('AlgoNovo')).toBeInTheDocument();
  });

  it('"Voltar" devolve a lista com os filtros em que a pessoa estava, e "anterior/próximo" andam por ela', async () => {
    renderAt('/atendimentos/7', undefined, { list: '?causa=printer.paused&destino=Abandoned', numbers: [9, 7, 5] });

    const back = await screen.findByRole('link', { name: /Voltar para os atendimentos/ });
    expect(back).toHaveAttribute('href', '/atendimentos?causa=printer.paused&destino=Abandoned');
    expect(screen.getByRole('link', { name: /anterior \(#9\)/ })).toHaveAttribute('href', '/atendimentos/9');
    expect(screen.getByRole('link', { name: /próximo \(#5\)/ })).toHaveAttribute('href', '/atendimentos/5');
  });

  it('aberto por link direto, sem lista de origem, não mostra anterior/próximo', async () => {
    renderAt('/atendimentos/7');

    expect(await screen.findByRole('link', { name: /Voltar para os atendimentos/ })).toHaveAttribute('href', '/atendimentos');
    expect(screen.queryByRole('link', { name: /anterior/ })).not.toBeInTheDocument();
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

  it('as tentativas de conexão do compartilhamento aparecem sem ligar as notas técnicas', async () => {
    server.use(http.get('*/api/chamados/7', () => HttpResponse.json({
      ...detail(),
      report: {
        ...report,
        timeline: [
          { atUtc: report.startedAtUtc, kind: 'TechnicalNote', text: 'Consultando Win32_Printer.' },
          { atUtc: report.startedAtUtc, kind: 'TechnicalNote', text: 'Tentativa 1 (primeira): erro 0x0000011B.',
            data: { type: 'connect-attempt', attempt: '1', phase: 'initial', result: 'failed', table: '1', error: '0x0000011B' } },
        ],
      },
    })));
    renderAt('/atendimentos/7');

    const timeline = (await screen.findByText('Linha do tempo')).closest('.mantine-Card-root') as HTMLElement;
    expect(within(timeline).getByText('Tentativa 1 (primeira): erro 0x0000011B.')).toBeInTheDocument();
    expect(within(timeline).queryByText('Consultando Win32_Printer.')).not.toBeInTheDocument();   // a nota comum continua atrás do botão da linha do tempo
  });
});
