'use client';

import Image from 'next/image';
import { useState, type CSSProperties } from 'react';
import styles from './CompanyMaedungIntro.module.css';

const brandChips = [
  { id: 'cyeng', label: '청연 ERP' },
  { id: 'jeonguk', label: '전국시스템인력' },
  { id: 'geuttun', label: '그뚠' },
  { id: 'geuttun-story', label: '그뚠스토리' },
] as const;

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

export default function CompanyMaedungIntro({ logoUrl, onShowMap }: { logoUrl?: string; onShowMap: () => void }) {
  const [take, setTake] = useState(0);
  const name = Array.from('그냥돼지');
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
            <img src={logoUrl} alt="그냥돼지 로고" />
          ) : (
            <Image src="/images/corp/global-intro/orbit.webp" alt="그냥돼지 캐릭터 그뚠이" width={760} height={695} />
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
        <h3 className={styles.name} aria-label="그냥돼지">
          {name.map((letter, index) => (
            <span key={letter + index} style={{ '--i': index } as CSSProperties} aria-hidden="true">{letter}</span>
          ))}
        </h3>
        <p className={styles.title}>
          <span>{tagline}</span>
        </p>
        <p className={styles.tagline}>방구석에서 만든 도구와 이야기로, 일하는 하루를 조금 더 재미있게.</p>
        <ul className={styles.brands} aria-label="그냥돼지의 브랜드">
          {brandChips.map((brand, index) => (
            <li key={brand.id} style={{ '--i': index } as CSSProperties}>
              <Image src={`/images/corp/introduction-day/${brand.id}.webp`} alt="" width={64} height={64} />
              <span>{brand.label}</span>
            </li>
          ))}
        </ul>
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
        <button type="button" onClick={() => setTake(value => value + 1)}>
          <span aria-hidden="true">↺</span> 다시 보기
        </button>
        <button type="button" onClick={onShowMap}>지도 보기</button>
      </div>
    </div>
  );
}
