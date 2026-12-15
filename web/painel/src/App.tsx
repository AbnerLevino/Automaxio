import { createTheme, MantineProvider } from '@mantine/core';
import { Notifications } from '@mantine/notifications';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { type ReactNode, useState } from 'react';
import { BrowserRouter, Navigate, Route, Routes, useLocation, useParams } from 'react-router';
import { Layout } from './components/Layout';
import { JourneyPage } from './pages/JourneyPage';
import { OverviewPage } from './pages/OverviewPage';
import { ResolutionPage } from './pages/ResolutionPage';
import { TicketPage } from './pages/TicketPage';
import { TicketsPage } from './pages/TicketsPage';

export const theme = createTheme({
  primaryColor: 'blue',
  defaultRadius: 'md',
  fontFamily: "'Segoe UI', system-ui, -apple-system, sans-serif",
});

/** Os provedores (tema, dados, avisos) separados das rotas, para os testes montarem uma tela isolada. */
export function Providers({ children }: { children: ReactNode }) {
  const [queryClient] = useState(() => new QueryClient({ defaultOptions: { queries: { retry: 1, refetchOnWindowFocus: true } } }));
  return (
    <MantineProvider theme={theme} defaultColorScheme="auto">
      <Notifications position="top-right" />
      <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    </MantineProvider>
  );
}

/** Links antigos (/chamados, /chamados/7) continuam funcionando: levam ao atendimento, com os mesmos filtros. */
function OldTicketsRedirect() {
  const { numero } = useParams();
  const { search } = useLocation();
  return <Navigate to={`/atendimentos${numero ? `/${numero}` : ''}${search}`} replace />;
}

export function App() {
  return (
    <Providers>
      <BrowserRouter>
        <Routes>
          <Route element={<Layout />}>
            <Route path="/" element={<OverviewPage />} />
            <Route path="/jornada" element={<JourneyPage />} />
            <Route path="/resolucao" element={<ResolutionPage />} />
            <Route path="/atendimentos" element={<TicketsPage />} />
            <Route path="/atendimentos/:numero" element={<TicketPage />} />
            <Route path="/chamados" element={<OldTicketsRedirect />} />
            <Route path="/chamados/:numero" element={<OldTicketsRedirect />} />
            <Route path="*" element={<Navigate to="/" replace />} />
          </Route>
        </Routes>
      </BrowserRouter>
    </Providers>
  );
}
