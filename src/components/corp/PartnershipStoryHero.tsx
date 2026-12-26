'use client';

import { useState } from 'react';
import { ArrowDownRight, Clapperboard } from 'lucide-react';
import type { PartnershipChapterId } from './PartnershipHubExperience';
import type { PartnerWanted } from './partnershipGddooni';
import { PARTNERSHIP_STORY } from './partnershipStory';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import { PartnershipFilm } from './PartnershipFilm';
import styles from './PartnershipStoryHero.module.css';

export function PartnershipStoryHero({ partner, quiet, onChapterChange, onInquiry }: {
  partner: PartnerWanted;
  quiet: boolean;
  onChapterChange: (id: PartnershipChapterId) => void;
  onInquiry: () => void;
}) {
  const chapter = PARTNERSHIP_STORY.find(item => item.id === partner.id)!;
  const [take, setTake] = useState(0);

  return (
    <section className={styles.hero} aria-labelledby="partnership-film-title" id="partnership-theater" tabIndex={-1} data-story-chapter={chapter.id}>
      <header className={styles.header}>
        <div>
          <p className={styles.kicker}><Clapperboard size={18} aria-hidden /> {SITE_MODE_NAMES.corp} 제휴극장</p>
          <h2 id="partnership-film-title">같이 해볼까요? <em>망해도 웃으면서.</em></h2>
        </div>
        <div className={styles.chapters} role="group" aria-label="제휴 분야">
          {PARTNERSHIP_STORY.map(item => (
            <button key={item.id} type="button" aria-pressed={item.id === partner.id}
              aria-controls="partnership-ledger"
              onClick={() => {
                if (item.id === partner.id) {
                  if (location.hash === '#sponsor-ending') history.replaceState(null, '', location.pathname + location.search);
                  setTake(n => n + 1);
                }
                onChapterChange(item.id);
              }}>
              <span>{item.number}</span>{item.label}
            </button>
          ))}
        </div>
      </header>
      <PartnershipFilm key={chapter.id + take} chapter={chapter} quietMode={quiet} />
      <div className={styles.inquiry}>
        <button type="button" onClick={() => {
          const ticket = document.getElementById('partnership-brief');
          ticket?.focus({ preventScroll: true });
          ticket?.scrollIntoView({ block: 'start', behavior: quiet ? 'instant' : 'smooth' });
        }}>↑ 3컷 제안 티켓으로 돌아가기</button>
        <button type="button" onClick={onInquiry}>
          제휴 구함 게시판 보기 <ArrowDownRight size={20} aria-hidden />
        </button>
      </div>
    </section>
  );
}
