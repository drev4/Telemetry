import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';
import { App } from './App';
import { DeviceProvider } from './device';
import { LiveProvider } from './live';
import './styles.css';

const client = new QueryClient({ defaultOptions: { queries: { retry: 1, staleTime: 10_000, refetchOnWindowFocus: false } } });

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={client}>
      <BrowserRouter>
        <DeviceProvider>
          <LiveProvider>
            <App />
          </LiveProvider>
        </DeviceProvider>
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
);
