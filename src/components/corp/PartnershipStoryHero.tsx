'use client';

import { useState } from 'react';
import { ArrowDownRight, Clapperboard } from 'lucide-react';
import type { PartnershipChapterId } from './PartnershipHubExperience';
import type { InquiryProduct, PartnerWanted } from './partnershipGddooni';
import { PARTNERSHIP_STORY } from './partnershipStory';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import PartnershipBrief from './PartnershipBrief';
import { PartnershipFilm } from './PartnershipFilm';
import styles from './PartnershipStoryHero.module.css';

export function PartnershipStoryHero({ partner, product, onChapterChange, onInquiry }: {
  partner: PartnerWanted;
  product?: InquiryProduct;
  onChapterChange: (id: PartnershipChapterId) => void;
  onInquiry: () => void;
}) {
  const chapter = PARTNERSHIP_STORY.find(item => item.id === partner.id)!;
  const [take, setTake] = useState(0);

  return (
    <section className={styles.hero} aria-labelledby="partnership-hub-title" data-story-chapter={chapter.id}>
      <header className={styles.header}>
        <div>
          <p className={styles.kicker}><Clapperboard size={18} aria-hidden /> {SITE_MODE_NAMES.corp} 제휴극장</p>
          <h1 id="partnership-hub-title">같이 해볼까요? <em>망해도 웃으면서.</em></h1>
        </div>
        <div className={styles.chapters} role="group" aria-label="제휴 분야">
          {PARTNERSHIP_STORY.map(item => (
            <button key={item.id} type="button" aria-pressed={item.id === partner.id}
              aria-controls="partnership-brief partnership-ledger"
              onClick={() => {
                if (item.id === partner.id) {
                  if (location.hash === '#sponsor-ending') history.replaceState(null, '', location.pathname + location.search);
                  setTake(n => n + 1);
                } else onChapterChange(item.id);
              }}>
              <span>{item.number}</span>{item.label}
            </button>
          ))}
        </div>
      </header>
      <PartnershipFilm key={chapter.id + take} chapter={chapter} />
      <div className={styles.inquiry}>
        <PartnershipBrief partner={partner} product={product} />
        <button type="button" onClick={onInquiry}>
          제휴 구함 게시판 보기 <ArrowDownRight size={20} aria-hidden />
        </button>
      </div>
    </section>
  );
}
