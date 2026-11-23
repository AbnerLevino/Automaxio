import { render } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { Providers } from '../App';
import { TicketPage } from '../pages/TicketPage';
import { TicketsPage } from '../pages/TicketsPage';

/** Monta o painel numa rota, sem o cabeçalho (e sem a conexão de tempo real). */
export function renderAt(url: string, extra?: ReactNode) {
  return render(
    <Providers>
      <MemoryRouter initialEntries={[url]}>
        <Routes>
          <Route path="/chamados" element={<TicketsPage />} />
          <Route path="/chamados/:numero" element={<TicketPage />} />
        </Routes>
        {extra}
      </MemoryRouter>
    </Providers>,
  );
}
