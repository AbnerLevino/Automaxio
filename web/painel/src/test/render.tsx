import { render } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router';
import { Providers } from '../App';
import { JourneyPage } from '../pages/JourneyPage';
import { OverviewPage } from '../pages/OverviewPage';
import { ResolutionPage } from '../pages/ResolutionPage';
import { TicketPage } from '../pages/TicketPage';
import { TicketsPage } from '../pages/TicketsPage';

/** Mostra o endereço atual (caminho e filtros) numa tela de teste, para conferir o que mudou na barra de endereço. */
export function LocationProbe() {
  const { pathname, search } = useLocation();
  return <output aria-label="endereço">{pathname}{search}</output>;
}

/** Monta o painel numa rota, sem o cabeçalho (e sem a conexão de tempo real). `state` é o que a lista empurra para a ficha. */
export function renderAt(url: string, extra?: ReactNode, state?: unknown) {
  return render(
    <Providers>
      <MemoryRouter initialEntries={[{ pathname: url.split('?')[0], search: url.includes('?') ? `?${url.split('?')[1]}` : '', state }]}>
        <Routes>
          <Route path="/" element={<OverviewPage />} />
          <Route path="/jornada" element={<JourneyPage />} />
          <Route path="/resolucao" element={<ResolutionPage />} />
          <Route path="/atendimentos" element={<TicketsPage />} />
          <Route path="/atendimentos/:numero" element={<TicketPage />} />
        </Routes>
        <LocationProbe />
        {extra}
      </MemoryRouter>
    </Providers>,
  );
}
