/*
 * BannerScene — animated harbour scene for dashboard banners.
 *
 * Layout (position:absolute, inset:0, behind banner text):
 *   Sea band  : full-width CSS-animated wave layers (SeaWaves / wave.svg)
 *   Stage SVG : ship + dock anchored bottom-right; ship makes voyage.
 *
 * Ship art, dock art, and wave art all come from src/assets/svg/ via the
 * shared scene components. Wake trails remain inline — they are a small
 * layout effect, not artwork.
 *
 * All motion is CSS, in scene.css. The ship and the crane share one cycle
 * (--crane-cycle) and one pause switch (.scene-paused, when off-screen or when
 * the tab is hidden), so they cannot drift apart. prefers-reduced-motion is
 * handled there too: ship docked, crane empty.
 */
import { useEffect, useRef, useState } from 'react';
import Ship from '../scene/Ship';
import Dock from '../scene/Dock';
import { WaveBack, WaveMid, WaveFore } from '../scene/SeaWaves';
import '../scene/scene.css';

const CYCLE = 50; // seconds
const SHIP_TX = 340;
const SHIP_TY = 122;

export default function BannerScene() {
  const ref = useRef(null);
  const [mode, setMode] = useState('full');
  const [inView, setInView] = useState(true);
  const [tabVisible, setTabVisible] = useState(true);

  useEffect(() => {
    const banner = ref.current?.closest('.dash-banner');
    if (!banner) return undefined;
    const ro = new ResizeObserver(([entry]) => {
      const w = entry.contentRect.width;
      setMode(w < 640 ? 'sea' : w < 1000 ? 'compact' : 'full');
    });
    ro.observe(banner);
    return () => ro.disconnect();
  }, []);

  useEffect(() => {
    const el = ref.current;
    if (!el) return undefined;
    const io = new IntersectionObserver(
      ([entry]) => setInView(entry.isIntersecting),
      { threshold: 0 },
    );
    io.observe(el);
    const onVis = () => setTabVisible(!document.hidden);
    document.addEventListener('visibilitychange', onVis);
    return () => { io.disconnect(); document.removeEventListener('visibilitychange', onVis); };
  }, []);

  const playing = inView && tabVisible;
  const full = mode === 'full';

  return (
    <div
      className={`dash-banner__scene${playing ? '' : ' scene-paused'}`}
      style={{ '--crane-cycle': `${CYCLE}s` }}
      ref={ref}
      aria-hidden="true"
    >
      {/* Full-width sea band with three CSS-animated wave layers from wave.svg */}
      <svg
        className="dash-banner__sea"
        viewBox="0 0 1080 60"
        preserveAspectRatio="none"
        focusable="false"
      >
        {/* Background rect — lightest sea colour */}
        <rect width="1080" height="60" fill="#D3E7EE" />
        {/* Three wave layers; y positions create visible wave crests */}
        <WaveBack y={15} />
        <WaveMid  y={30} />
        <WaveFore y={45} />
      </svg>

      {/* Stage: ship + dock, anchored bottom-right. The key rebuilds it when the dock comes or
          goes, so the ship and the crane always start a new cycle together. */}
      {mode !== 'sea' && (
        <svg
          key={mode}
          className={`dash-banner__stage${full ? '' : ' scene-paused'}`}
          viewBox="0 0 900 260"
          preserveAspectRatio="xMaxYMax meet"
          focusable="false"
        >
          {/* Dock — anchored at right; grounded on its own jetty from dock.svg */}
          {full && (
            <g transform="translate(570 60) scale(0.5)">
              <Dock />
            </g>
          )}

          {/* Ship voyage + bob + wake trails. Without the classes (compact) the ship stays docked. */}
          <g className={full ? 'cd-ship' : undefined}>
            {/* Wake trails — layout wrappers, not artwork from files */}
            {full && (
              <g className="cd-wake">
                <g className="cd-wake-drift" stroke="#FFFFFF" strokeLinecap="round" fill="none">
                  <path d="M20 300 H-70" strokeWidth="6" opacity="0.85" />
                  <path d="M30 312 H-50" strokeWidth="5" opacity="0.6" />
                  <path d="M18 322 H-74" strokeWidth="5" opacity="0.45" />
                </g>
              </g>
            )}

            <g className={full ? 'cd-bob' : undefined}>
              {/*
               * Ship art from ship.svg via Ship.jsx.
               * ship.svg space is 860×340. Scale 0.3 placed at (340, 122).
               */}
              <g transform={`translate(${SHIP_TX} ${SHIP_TY}) scale(0.3)`}>
                <Ship />
              </g>
            </g>
          </g>
        </svg>
      )}
    </div>
  );
}
