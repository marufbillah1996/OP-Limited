import '@fontsource-variable/inter'
// Inter has no taka sign; this font supplies it (the browser only downloads it for Bengali characters).
import '@fontsource-variable/noto-sans-bengali'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import App from './App.tsx'
import './index.css'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
