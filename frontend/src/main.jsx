import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
// index.css is the leftover template base; import it first so the design
// tokens below win the cascade (e.g. --bg, body background/color) and the
// template's light/dark overrides don't reintroduce a dark background.
import './index.css'
import './styles/tokens.css'
import './components/ui/ui.css'
// styles.css holds global resets (box-sizing, heading margins, fonts) that every
// portal relied on while it was bundled into the single CSS file. AdminPortal is
// now lazy-loaded, so it is imported here to keep it global and in the same
// cascade position (right after ui.css).
import './styles.css'
import './components/ui/select.css'
import App from './App.jsx'

createRoot(document.getElementById('root')).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
