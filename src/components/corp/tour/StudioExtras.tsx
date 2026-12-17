'use client';

import { TourCue, useArrival } from './Tour';
import styles from './StudioExtras.module.css';

export function MapCompass() {
  return (
    <TourCue plain egg="02A" label="국자 바늘 살펴보기" className={styles.compass}>
      <svg width="67" height="58" viewBox="0 0 76 66" fill="none" aria-hidden="true">
        <circle cx="32" cy="33" r="28" fill="#142c47" stroke="#ffda76" strokeWidth="3" />
        <path d="M32 12 37 33 32 55 27 33Z" fill="#ffe6a1" stroke="#081b31" strokeWidth="2" />
        <path d="M32 12 37 33H27Z" fill="#ff796b" />
        <path d="M8 33h7M49 33h7M16 18l4 4m24 22 4 4" stroke="#b2cbde" strokeWidth="3" />
        <circle cx="32" cy="33" r="5" fill="#ffda76" stroke="#081b31" strokeWidth="2" />
        <g className={styles.ladle}>
          <path d="M15 50 54 15" stroke="#071531" strokeWidth="9" strokeLinecap="round" />
          <path d="M15 50 54 15" stroke="#fff5da" strokeWidth="5" strokeLinecap="round" />
          <path d="M46 15Q56 35 68 26Q77 19 65 6Z" fill="#ec903d" stroke="#081b31" strokeWidth="2.5" />
          <ellipse cx="55" cy="10" rx="11" ry="5" transform="rotate(-26 55 10)" fill="#ffd778" stroke="#081b31" strokeWidth="2.5" />
          <path d="M49 11 61 6" stroke="#bd421d" strokeWidth="3" strokeLinecap="round" />
        </g>
      </svg>
    </TourCue>
  );
}

export function CardClip({ visits, complete }: { visits: number; complete: boolean }) {
  return (
    <div className={styles.collection}>
      <small>{complete ? '명함 네 장' : `모은 명함 ${visits}/4`}</small>
      {complete ? (
        <TourCue plain egg="02B" label="명함 클립 살펴보기" className={styles.clip}>
          <svg width="86" height="53" viewBox="0 0 96 60" aria-hidden="true">
            {['#116749', '#9d410d', '#5842a5', '#ac335f'].map((ink, i) =>
              <g key={ink} transform={`rotate(${(i - 1.5) * 20} 47 54)`} stroke="#112a3e" strokeWidth="2">
                <rect x="28" y="8" width="38" height="45" rx="4" fill="#fff9e8" />
                <rect x="28" y="8" width="38" height="11" rx="3" fill={ink} />
                <path d="M33 25H60M33 31H53" stroke={ink} strokeWidth="2.5" />
              </g>
            )}
            <g fill="none" strokeLinecap="round" strokeWidth="7" stroke="#0f233e">
              <path d="M58 32V43A10 10 0 0 1 38 43V25A7 7 0 0 1 52 25V41A4 4 0 0 1 44 41V31" />
              <path d="M58 32V43A10 10 0 0 1 38 43V25A7 7 0 0 1 52 25V41A4 4 0 0 1 44 41V31" stroke="#ffd768" strokeWidth="3" />
            </g>
          </svg>
        </TourCue>
      ) : (
        <span className={styles.indices} aria-hidden="true">
          {[0, 1, 2, 3].map(i => <i key={i} data-held={visits > i || undefined} />)}
        </span>
      )}
    </div>
  );
}

export function Ticket({ staff = false }: { staff?: boolean }) {
  return <span className={styles.ticket} aria-hidden="true">
    <b>{staff ? '2F' : '3F'}</b>
    <i>{staff ? '출근' : '제품'}</i>
  </span>;
}

export function StaffTicket() {
  const arrived = useArrival('staff');
  return <span className={styles.arrival} data-motion-scene data-arrival={arrived || undefined}>
    <Ticket staff />
  </span>;
}
