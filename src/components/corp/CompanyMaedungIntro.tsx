'use client';

import Image from 'next/image';
import { useRef, useState, type CSSProperties } from 'react';
import CompanyWhyGeuttun, { preloadWhyGeuttun } from './CompanyWhyGeuttun';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import styles from './CompanyMaedungIntro.module.css';

const marqueeWords = ['현장 ERP', '인력 연결', '대시보드 위젯', '창업 웹툰', '업무 자동화', '웃음 한 스푼'];

const confetti = Array.from({ length: 22 }, (_, index) => {
  const angle = (index / 22) * Math.PI * 2;
  const reach = 14 + (index % 4) * 4;
  return {
    x: Math.cos(angle) * reach,
    y: Math.sin(angle) * reach * 0.75 - 6,
    turn: (index % 2 ? 1 : -1) * (180 + index * 23),
    delay: 900 + (index % 5) * 40,
    hue: ['#ffd36e', '#ff8fb8', '#7fe3ff', '#b5ffb9', '#d3b1ff'][index % 5],
  };
});

export default function CompanyMaedungIntro({ logoUrl, onShowMap, onStart }: {
  logoUrl?: string; onShowMap: () => void; onStart: () => void;
}) {
  const [take, setTake] = useState(0);
  const [why, setWhy] = useState(false);
  const startRef = useRef<HTMLButtonElement>(null);
  const closeWhy = () => {
    setWhy(false);
    requestAnimationFrame(() => startRef.current?.focus({ preventScroll: true }));
  };
  const name = Array.from(SITE_MODE_NAMES.corp);
  const tagline = 'Maedung Entertainer';

  return (
    <div key={take} className={styles.reel} data-company-reel>
      <div className={styles.stage} aria-hidden="true">
        <span className={styles.beam} data-side="left" />
        <span className={styles.beam} data-side="right" />
        <span className={styles.floor} />
      </div>

      <div className={styles.logoArea}>
        <span className={styles.rays} aria-hidden="true" />
        <span className={styles.halo} aria-hidden="true" />
        <div className={styles.logo}>
          {logoUrl ? (
            <img src={logoUrl} alt={`${SITE_MODE_NAMES.corp} 로고`} />
          ) : (
            <Image src="/images/corp/global-intro/orbit.webp" alt="그뚠 캐릭터 그뚠이" width={760} height={695} />
          )}
        </div>
        <div className={styles.confetti} aria-hidden="true">
          {confetti.map(piece => (
            <span
              key={piece.delay + piece.turn}
              style={{ '--x': `${piece.x}cqw`, '--y': `${piece.y}cqw`, '--turn': `${piece.turn}deg`, '--delay': `${piece.delay}ms`, '--hue': piece.hue } as CSSProperties}
            />
          ))}
        </div>
      </div>

      <div className={styles.copy}>
        <p className={styles.kicker}>Company Intro</p>
        <h3 className={styles.name} aria-label={SITE_MODE_NAMES.corp}>
          {name.map((letter, index) => (
            <span key={letter + index} style={{ '--i': index } as CSSProperties} aria-hidden="true">{letter}</span>
          ))}
        </h3>
        <p className={styles.title}>
          <span>{tagline}</span>
        </p>
        <p className={styles.tagline}>방구석에서 만든 도구와 이야기로, 일하는 하루를 조금 더 재미있게.</p>
        <button
          ref={startRef}
          type="button"
          className={styles.start}
          aria-expanded={why}
          onPointerEnter={preloadWhyGeuttun}
          onFocus={preloadWhyGeuttun}
          onClick={() => { onStart(); setWhy(true); }}
        >
          <span className={styles.startIcon} aria-hidden="true">▶</span>
          <span className={styles.startText}>
            <b>START</b>
            <small>왜 {SITE_MODE_NAMES.corp}를 선택해야 할까요?</small>
          </span>
        </button>
      </div>

      <div className={styles.marquee} aria-hidden="true">
        <div>
          {[...marqueeWords, ...marqueeWords].map((word, index) => (
            <span key={`${word}-${index}`}>{word}</span>
          ))}
        </div>
      </div>

      <div className={styles.curtain} data-side="left" aria-hidden="true" />
      <div className={styles.curtain} data-side="right" aria-hidden="true" />
      <div className={styles.valance} aria-hidden="true" />

      <div className={styles.actions}>
        <button type="button" onClick={() => { setWhy(false); setTake(value => value + 1); }}>
          <span aria-hidden="true">↺</span> 다시 보기
        </button>
        <button type="button" onClick={onShowMap}>지도 보기</button>
      </div>

      {why ? <CompanyWhyGeuttun onClose={closeWhy} /> : null}
    </div>
  );
}
