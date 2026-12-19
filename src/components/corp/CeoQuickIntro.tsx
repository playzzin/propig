'use client';

import { useState } from 'react';
import { GddooniReaction } from './CorpGuide';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import styles from './CeoQuickIntro.module.css';

const sides = [
  { label: '강점', list: '현장 경험 · 직접 개발 · 끝까지 수습', pose: 'fighting', item: 'flame' },
  { label: '약점', list: '얇은 지갑 · 약한 아침 · 야식 유혹', pose: 'wallet', item: 'moth' },
] as const;

export default function CeoQuickIntro() {
  const [face, setFace] = useState<number | null>(null);
  const mood = face === null ? null : sides[face];
  return (
    <header data-motion-scene="" className={styles.profile}>
      <div className={styles.id}>
        <GddooniReaction pose={mood?.pose ?? 'hello'} item={mood?.item ?? 'star'} size={92} />
        <div>
          <p>SIMPLYPIG · 대표소개서</p>
          <h1 id="ceo-document-title">{SITE_MODE_NAMES.corp} 대표</h1>
          <p>건설 현장에서 배운 일을 ERP와 앱으로 만듭니다. 개발도, 설치도, 전화 받는 일도 제 몫입니다.</p>
        </div>
      </div>
      <div className={styles.traits}>
        {sides.map(({label, list}, i) => (
          <button type="button" key={label} aria-pressed={face === i}
            onClick={() => setFace(face === i ? null : i)}>
            <strong>{label} 3</strong>{list}
          </button>
        ))}
      </div>
      <p className={styles.line}>“거창한 약속 대신, 오늘 맡은 일 하나를 제대로 끝내는 것부터 하겠습니다.”</p>
    </header>
  );
}
