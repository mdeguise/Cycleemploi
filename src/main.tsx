import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import App from './App.tsx'
import { configurerSignalements } from './signalements'

// « Signaler un problème » (module Signalements, src/signalements) : l'API de l'application et son nom.
configurerSignalements({ apiBase: import.meta.env.VITE_API_BASE_URL ?? '', appLabel: 'Cycle Emploi', depot: 'PowerApp' })

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
