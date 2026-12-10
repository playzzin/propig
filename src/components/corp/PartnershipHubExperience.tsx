'use client';

import { useCallback, useEffect, useState } from 'react';
import { PartnershipStoryHero } from './PartnershipStoryHero';
import PartnershipGddooniBoard from './PartnershipGddooniBoard';
import { Page, PageInner, SkipLink } from './PartnershipHubExperience.styles';
import { PARTNER_WANTED, getPartnerMailto } from './partnershipGddooni';
import { findProductById } from './productCatalogData';

export type PartnershipChapterId = 'business' | 'advertising' | 'investment' | 'sponsorship';

const CHAPTER_IDS: readonly PartnershipChapterId[] = ['business', 'advertising', 'investment', 'sponsorship'];

interface PartnershipHubExperienceProps {
  initialChapter?: PartnershipChapterId;
}

/** 제휴하기: 그뚠이 제휴 스토리와 그뚠상사 제휴 구함 게시판. */
export function PartnershipHubExperience({ initialChapter = 'business' }: PartnershipHubExperienceProps) {
  const [chapter, setChapter] = useState(initialChapter);
  const [productId, setProductId] = useState('');
  const productName = findProductById(productId)?.name;
  const partner = PARTNER_WANTED.find((item) => item.id === chapter);

  useEffect(() => {
    const readProduct = () => setProductId(new URLSearchParams(window.location.search).get('product') ?? '');
    const frame = window.requestAnimationFrame(readProduct);
    window.addEventListener('popstate', readProduct);
    return () => {
      window.cancelAnimationFrame(frame);
      window.removeEventListener('popstate', readProduct);
    };
  }, []);

  const selectChapter = (next: PartnershipChapterId) => {
    setChapter(next);
    const url = new URL(window.location.href);
    url.pathname = '/corp/partnership/' + next;
    window.history.replaceState(window.history.state, '', url);
  };

  const scrollToBoard = useCallback(() => {
    const target = document.getElementById('partnership-board');
    if (!target) return;
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    target.focus({ preventScroll: true });
    target.scrollIntoView({ behavior: reducedMotion ? 'auto' : 'smooth', block: 'start' });
  }, []);

  return (
    <Page id="content-area" aria-labelledby="partnership-hub-title" data-partnership-hub>
      <SkipLink href="#partnership-board" onClick={(event) => { event.preventDefault(); scrollToBoard(); }}>
        제휴 구함 게시판으로 건너뛰기
      </SkipLink>
      <PageInner>
        <PartnershipStoryHero
          initialChapter={initialChapter}
          onInquiry={scrollToBoard}
          mailHref={getPartnerMailto({ partner: productName ? partner : undefined, productName })}
          productName={productName}
        />
        <PartnershipGddooniBoard
          chapter={chapter}
          scrollOnLoad={initialChapter !== 'business'}
          productName={productName}
          onChapterChange={selectChapter}
        />
      </PageInner>
    </Page>
  );
}

export function isPartnershipChapterId(value: string): value is PartnershipChapterId {
  return (CHAPTER_IDS as readonly string[]).includes(value);
}
