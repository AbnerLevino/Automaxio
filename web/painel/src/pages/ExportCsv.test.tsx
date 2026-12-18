import { screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { exportUrl } from '../api/hooks';
import { renderAt } from '../test/render';

describe('Exportar CSV', () => {
  it('o endereço leva os mesmos filtros da lista e deixa a página de fora', () => {
    const url = exportUrl({ de: '2026-11-10', ate: '2026-11-23', destino: 'Abandoned', busca: 'caixa 1', pagina: 3 });

    expect(url).toBe('/api/chamados/exportar?de=2026-11-10&ate=2026-11-23&destino=Abandoned&busca=caixa+1');
  });

  it('sem filtros, é só a rota', () => {
    expect(exportUrl({ pagina: 1 })).toBe('/api/chamados/exportar');
  });

  it('a tela de atendimentos tem o link de exportação com o recorte atual', async () => {
    renderAt('/atendimentos?destino=Abandoned&de=2026-11-10&ate=2026-11-23&pagina=2');

    const link = await screen.findByRole('link', { name: 'Exportar CSV' });
    expect(link).toHaveAttribute('href', '/api/chamados/exportar?de=2026-11-10&ate=2026-11-23&destino=Abandoned');
  });
});
