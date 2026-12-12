import '@mantine/core/styles.css'
import '@mantine/notifications/styles.css'
import './zeroui/core/theme/theme.css'
import './index.css'
import { MantineProvider, createTheme } from '@mantine/core'
import { Notifications } from '@mantine/notifications'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import App from './App.tsx'

document.documentElement.dataset.theme = 'light'
const theme = createTheme({ primaryColor: 'blue', defaultRadius: 'sm', fontFamily: 'Segoe UI, Arial, sans-serif', headings: { fontFamily: 'Segoe UI, Arial, sans-serif' } })
const queryClient = new QueryClient({
  defaultOptions: { queries: { staleTime: 5 * 60_000, gcTime: 30 * 60_000, retry: false, refetchOnWindowFocus: false } },
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <MantineProvider theme={theme}>
      <QueryClientProvider client={queryClient}>
        <Notifications position="top-right" />
        <BrowserRouter>
          <App />
        </BrowserRouter>
      </QueryClientProvider>
    </MantineProvider>
  </StrictMode>,
)
