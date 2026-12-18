import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it } from 'vitest';
import { Providers } from '../App';
import { PeriodBar } from '../components/PeriodBar';
import { LocationProbe, renderAt } from '../test/render';
import { journey, overview, requests, resolution, server } from '../test/server';

beforeEach(() => {
  requests.length = 0;
});

describe('Visão geral', () => {
  it('abre com a manchete: quantos atendimentos e quantos a automação resolveu sozinha, sempre "X de Y"', async () => {
    renderAt('/');

    expect(await screen.findByText('A automação fez 10 atendimentos e resolveu 6 sozinha.')).toBeInTheDocument();
    expect(screen.getByText(/6 de 10\./)).toBeInTheDocument();
  });

  it('compara com o período anterior só com contagens, sem porcentagem', async () => {
    server.use(http.get('*/api/analise/visao-geral', () => HttpResponse.json({
      ...overview, previous: { from: '2026-10-27', to: '2026-11-09', total: 7, resolved: 3 },
    })));
    renderAt('/?de=2026-11-10&ate=2026-11-23');

    expect(await screen.findByText('Nos 14 dias antes (27/10 a 09/11): 7 atendimentos, 3 resolvidos pela automação.')).toBeInTheDocument();
    expect(screen.queryByText(/%/)).not.toBeInTheDocument();
  });

  it('sem período anterior, não mostra a comparação', async () => {
    renderAt('/');

    await screen.findByText('A automação fez 10 atendimentos e resolveu 6 sozinha.');
    expect(screen.queryByText(/dias antes/)).not.toBeInTheDocument();
  });

  it('mostra cada destino como um link para os atendimentos que o formam', async () => {
    renderAt('/?de=2026-11-10&ate=2026-11-23');

    const forwarded = await screen.findByRole('link', { name: '3 de 10' });
    expect(forwarded).toHaveAttribute('href', '/atendimentos?destino=ForwardedToSupport&de=2026-11-10&ate=2026-11-23');
    expect(screen.getAllByText('0 de 10').length).toBe(2);   // cancelado e falhou: sem link, não há o que abrir
  });

  it('diz quantos avaliaram e não calcula média; o comentário leva ao atendimento', async () => {
    renderAt('/');

    expect(await screen.findByText(/4 de 10 avaliaram o atendimento · 1 deixaram comentário/)).toBeInTheDocument();
    expect(screen.queryByText(/média/i)).not.toBeInTheDocument();
    expect(screen.getByText('Não resolveu o meu problema.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: '#9' })).toHaveAttribute('href', '/atendimentos/9');
  });

  it('separa leitura do computador de palavra do usuário', async () => {
    renderAt('/');

    expect(await screen.findByText('4 de 6 resolvidos foram confirmados pela leitura do computador.')).toBeInTheDocument();
    expect(screen.getByText('2 de 6 só pela palavra do usuário.')).toBeInTheDocument();
  });

  it('as frases de atenção trazem o link que mostra os casos', async () => {
    renderAt('/');

    expect(await screen.findByText(/A causa “Impressora pausada” apareceu em 3 atendimentos/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'ver atendimentos' })).toHaveAttribute('href', '/atendimentos?causa=printer.paused');
  });

  it('sem atendimentos no recorte, diz isso e não mostra números zerados como se fossem análise', async () => {
    server.use(http.get('*/api/analise/visao-geral', () => HttpResponse.json({ ...overview, total: 0 })));
    renderAt('/');

    expect(await screen.findByText('Ainda não há atendimentos neste recorte.')).toBeInTheDocument();
    expect(screen.queryByText('Para onde foram os atendimentos')).not.toBeInTheDocument();
  });

  it('pede a análise com o período e o real/demonstração da barra de endereço', async () => {
    renderAt('/?de=2026-11-10&ate=2026-11-23&demo=true');

    await screen.findByText(/A automação fez/);
    const query = requests.find((r) => r.url.pathname === '/api/analise/visao-geral')!.url.searchParams;
    expect([query.get('de'), query.get('ate'), query.get('demo')]).toEqual(['2026-11-10', '2026-11-23', 'true']);
  });
});

describe('Jornada', () => {
  it('lista os passos com quem chegou, seguiu e parou, sempre contra o total', async () => {
    renderAt('/jornada');

    const row = (await screen.findByText('Fila de impressão')).closest('tr')!;
    expect(within(row).getByText('7 de 8')).toBeInTheDocument();     // chegaram, contra os 8 com linha do tempo
    expect(within(row).getByText('5 de 7')).toBeInTheDocument();     // seguiram, contra quem chegou
    expect(within(row).getByRole('link', { name: '2 de 7' })).toHaveAttribute('href', '/atendimentos?parouEm=queue');
  });

  it('diz quantos atendimentos ficaram de fora por não terem linha do tempo', async () => {
    renderAt('/jornada');

    expect(await screen.findByText(/8 de 10 atendimentos têm linha do tempo/)).toBeInTheDocument();
    expect(screen.getByText(/2 são de uma versão anterior do relatório/)).toBeInTheDocument();
  });

  it('com poucas amostras mostra "poucos dados" em vez de uma mediana', async () => {
    renderAt('/jornada');

    const row = (await screen.findByText('Fila de impressão')).closest('tr')!;
    expect(within(row).getByText('poucos dados (3)')).toBeInTheDocument();
    expect(within(screen.getByText('Serviço de impressão').closest('tr')!).getByText('2s')).toBeInTheDocument();
  });

  it('o que a janela ainda não registra aparece como "ainda não coletado", não como zero', async () => {
    renderAt('/jornada');

    await screen.findByText('Fila de impressão');
    expect(screen.getAllByText('ainda não coletado').length).toBeGreaterThanOrEqual(4);
    expect(within(screen.getByText('Boas-vindas e escolha da ajuda').closest('tr')!).getByText('ainda não coletado')).toBeInTheDocument();
  });

  it('as respostas de cada pergunta levam aos atendimentos que a deram', async () => {
    renderAt('/jornada');

    const answer = await screen.findByRole('link', { name: '“Epson”: 4 de 5' });
    expect(answer).toHaveAttribute('href', '/atendimentos?pergunta=choose%3AQual+impressora%3F&resposta=Epson');
  });

  it('pedido físico fica numa seção à parte, com a explicação de que demorar é esperado', async () => {
    renderAt('/jornada');

    expect(await screen.findByText('Pedidos físicos')).toBeInTheDocument();
    expect(screen.getByText(/demorar é esperado/)).toBeInTheDocument();
  });

  it('lista onde terminam os cancelamentos e os abandonos', async () => {
    renderAt('/jornada');

    expect(await screen.findByText(/pararam em “Fila de impressão”/)).toBeInTheDocument();
    expect(screen.getByText(/pararam em “Qual impressora\?”/)).toBeInTheDocument();
  });

  it('sem nenhum atendimento com linha do tempo, diz isso', async () => {
    server.use(http.get('*/api/analise/jornada', () => HttpResponse.json({ ...journey, attendances: 3, withoutTimeline: 3, steps: [], questions: [] })));
    renderAt('/jornada');

    expect(await screen.findByText('Nenhum atendimento com linha do tempo neste recorte.')).toBeInTheDocument();
  });
});

describe('Resolução', () => {
  it('mostra as causas com resolvidos e encaminhados, e quantos ficaram sem causa', async () => {
    renderAt('/resolucao');

    const table = (await screen.findByText('Por causa encontrada')).closest('.mantine-Card-root') as HTMLElement;
    const link = within(table).getByRole('link', { name: 'Impressora pausada' });
    const row = link.closest('tr')!;
    expect(within(row).getByText('2 de 5')).toBeInTheDocument();
    expect(within(row).getByText('3 de 5')).toBeInTheDocument();
    expect(link).toHaveAttribute('href', '/atendimentos?causa=printer.paused');
    expect(within(row).getByText('4 de 5')).toBeInTheDocument();   // sem correção tentada
    expect(screen.getByText(/Em 2 o fluxo não achou causa/)).toBeInTheDocument();
  });

  it('aponta o que automatizar a seguir: causas encaminhadas sem nenhuma correção tentada', async () => {
    renderAt('/resolucao');

    const card = (await screen.findByText('O que automatizar a seguir')).closest('.mantine-Card-root') as HTMLElement;
    expect(within(card).getByRole('link', { name: 'Impressora pausada' })).toHaveAttribute('href', '/atendimentos?causa=printer.paused');
    expect(within(card).getByText(/4 de 5 atendimentos sem correção tentada/)).toBeInTheDocument();
  });

  it('não mostra o bloco quando todas as causas encaminhadas já tiveram correção tentada', async () => {
    server.use(http.get('*/api/analise/resolucao', () => HttpResponse.json({
      ...resolution, causes: resolution.causes.map((c) => ({ ...c, withoutCorrection: 0 })),
    })));
    renderAt('/resolucao');

    await screen.findByText('Por causa encontrada');
    expect(screen.queryByText('O que automatizar a seguir')).not.toBeInTheDocument();
  });

  it('mostra o que aconteceu com cada correção tentada', async () => {
    renderAt('/resolucao');

    const row = (await screen.findByText('Retomar a impressora')).closest('tr')!;
    expect(within(row).getByText('3 de 4')).toBeInTheDocument();   // confirmadas pelo usuário
  });

  it('equipamento fora do catálogo aparece como "Não identificada", sem inventar categoria', async () => {
    renderAt('/resolucao');

    expect(await screen.findByText('Não identificada')).toBeInTheDocument();
    expect(screen.getByText('Modelo fora do catálogo')).toBeInTheDocument();
    expect(screen.getByText(/1 de 10 atendimentos são de impressoras que já tinham tido outro atendimento/)).toBeInTheDocument();
  });

  it('cada tela responde a uma pergunta diferente', async () => {
    server.use(http.get('*/api/analise/resolucao', () => HttpResponse.json({ ...resolution, total: 0, withoutCause: 0, causes: [], actions: [] })));
    renderAt('/resolucao');

    expect(await screen.findByRole('heading', { name: 'O que ela resolve e o que não resolve' })).toBeInTheDocument();
  });
});

describe('Barra de período', () => {
  const renderBar = (url: string) =>
    render(
      <Providers>
        <MemoryRouter initialEntries={[url]}>
          <PeriodBar />
          <LocationProbe />
        </MemoryRouter>
      </Providers>,
    );

  it('sem datas, o recorte é "Tudo"', () => {
    renderBar('/jornada');

    expect(screen.getByRole('radio', { name: 'Tudo' })).toBeChecked();
  });

  it('escolher 7 dias põe as datas na barra de endereço e mantém o resto', async () => {
    renderBar('/jornada?causa=x');

    await userEvent.click(screen.getByText('7 dias'));

    await waitFor(() => {
      const address = screen.getByLabelText('endereço').textContent!;
      expect(address).toMatch(/^\/jornada\?/);
      expect(address).toContain('causa=x');
      expect(address).toMatch(/de=\d{4}-\d{2}-\d{2}/);
      expect(address).toMatch(/ate=\d{4}-\d{2}-\d{2}/);
    });
  });

  it('voltar para "Tudo" tira as datas', async () => {
    renderBar('/jornada?de=2026-11-10&ate=2026-11-23');

    await userEvent.click(screen.getByText('Tudo'));

    await waitFor(() => expect(screen.getByLabelText('endereço').textContent).toBe('/jornada'));
  });

  it('escolher "Reais" ou "Demonstração" muda só o demo', async () => {
    renderBar('/jornada?de=2026-11-10');

    await userEvent.click(screen.getByText('Reais'));
    await waitFor(() => expect(screen.getByLabelText('endereço').textContent).toBe('/jornada?de=2026-11-10&demo=false'));

    await userEvent.click(screen.getByText('Todos'));
    await waitFor(() => expect(screen.getByLabelText('endereço').textContent).toBe('/jornada?de=2026-11-10'));
  });

  it('datas que não são um recorte pronto aparecem como período personalizado', () => {
    renderBar('/jornada?de=2026-11-10&ate=2026-11-23');

    expect(screen.getByText('2026-11-10 a 2026-11-23')).toBeInTheDocument();
  });
});

describe('Compartilhamento (na Resolução)', () => {
  it('mostra quantos conectaram e como: de primeira, com o comando do erro, só com o pacote', async () => {
    renderAt('/resolucao');

    const card = (await screen.findByText('Compartilhamento de impressora')).closest('.mantine-Card-root') as HTMLElement;
    expect(within(card).getByText(/4 de 5 conectaram\. 1 de 6 atendimentos não chegaram a tentar conectar\./)).toBeInTheDocument();
    expect(within(card).getByText('De primeira, sem ajuste: 1 de 5')).toBeInTheDocument();
    expect(within(card).getByText('Com o comando do erro: 2 de 5')).toBeInTheDocument();
    expect(within(card).getByText('Chegaram ao pacote completo: 2 de 5')).toBeInTheDocument();
  });

  it('mostra qual passo veio antes de cada conexão, com a ressalva de que é evidência e não prova', async () => {
    renderAt('/resolucao');

    const row = (await screen.findByText('printing.share.rpc-privacy-off')).closest('tr')!;
    expect(within(row).getByText('0x0000011B')).toBeInTheDocument();
    expect(within(row).getByText('3 de 3')).toBeInTheDocument();
    const failing = screen.getByText('printing.share.insecure-guest-on').closest('tr')!;
    expect(within(failing).getByText('0 de 2')).toBeInTheDocument();
    expect(screen.getByText(/é evidência, não prova/)).toBeInTheDocument();
  });

  it('compara as versões da tabela e lista os servidores pelo nome', async () => {
    renderAt('/resolucao');

    expect(await screen.findByText('v1: 4 de 5 conectaram')).toBeInTheDocument();
    expect(screen.getByText('SERVIDOR: 3 de 4 conectaram')).toBeInTheDocument();
  });

  it('sem atendimentos de compartilhamento, o cartão diz isso em vez de sumir', async () => {
    server.use(http.get('*/api/analise/compartilhamento', () => HttpResponse.json({
      total: 0, sessions: 0, connected: 0, connectedFirstTry: 0, neededTargeted: 0, neededPackage: 0, pairs: [], versions: [], servers: [],
    })));
    renderAt('/resolucao');

    expect(await screen.findByText('Nenhum atendimento de compartilhamento neste recorte.')).toBeInTheDocument();
  });

  it('se a rota do compartilhamento falhar, o resto da Resolução continua inteiro', async () => {
    server.use(http.get('*/api/analise/compartilhamento', () => HttpResponse.json({ title: 'erro' }, { status: 500 })));
    renderAt('/resolucao');

    expect(await screen.findByText('Por causa encontrada')).toBeInTheDocument();
    expect(screen.queryByText('Compartilhamento de impressora')).not.toBeInTheDocument();
  });
});
