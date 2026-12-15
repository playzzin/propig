'use client';

import { Suspense, useCallback, useState } from 'react';
import { usePathname, useSearchParams } from 'next/navigation';
import { CorpGuide } from '@/components/corp/CorpGuide';
import { useCorpHydrated, useMotionPage } from './motion/Motion';
import { PartnershipLedger } from './PartnershipLedger';
import { PartnershipStoryHero } from './PartnershipStoryHero';
import PartnershipGddooniBoard from './PartnershipGddooniBoard';
import { Page, PageInner, SkipLink } from './PartnershipHubExperience.styles';
import { PARTNER_WANTED } from './partnershipGddooni';
import { findProductById } from './productCatalogData';

export type PartnershipChapterId = 'business' | 'advertising' | 'investment' | 'sponsorship';

const CHAPTER_IDS: readonly PartnershipChapterId[] = ['business', 'advertising', 'investment', 'sponsorship'];

interface PartnershipHubExperienceProps {
  initialChapter?: PartnershipChapterId;
}

/** 제휴하기: 그뚠이 제휴 스토리와 그뚠상사 제휴 구함 게시판. */
export function PartnershipHubExperience({ initialChapter = 'business' }: PartnershipHubExperienceProps) {
  return (
    <Suspense fallback={<PartnershipPage chapter={initialChapter} pending />}>
      <PartnershipRoute initialChapter={initialChapter} />
    </Suspense>
  );
}

function PartnershipRoute({ initialChapter }: { initialChapter: PartnershipChapterId }) {
  const path = usePathname()?.split('/').filter(Boolean).at(-1);
  const products = useSearchParams()?.getAll('product');
  const chapter = path && isPartnershipChapterId(path) ? path : initialChapter;
  return <PartnershipPage chapter={chapter} productId={products?.length === 1 ? products[0] : undefined} />;
}

function PartnershipPage({ chapter, productId, pending = false }: { chapter: PartnershipChapterId; productId?: string; pending?: boolean }) {
  const hydrated = useCorpHydrated();
  const busy = pending || !hydrated;
  const product = findProductById(productId ?? '');
  const partner = PARTNER_WANTED.find((item) => item.id === chapter) ?? PARTNER_WANTED[0]!;
  const [storyStart, setStoryStart] = useState(chapter);
  const page = useMotionPage();

  const selectChapter = (next: PartnershipChapterId) => {
    if (chapter === next) return;
    const url = new URL(window.location.href);
    url.pathname = '/corp/partnership/' + next;
    window.history.replaceState(null, '', url);
  };

  const scrollToBoard = useCallback(() => {
    const target = document.getElementById('partnership-board');
    if (!target) return;
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    target.focus({ preventScroll: true });
    target.scrollIntoView({ behavior: reducedMotion ? 'auto' : 'smooth', block: 'start' });
  }, []);

  return (
    <Page ref={page} id="content-area" aria-labelledby="partnership-hub-title" data-partnership-hub inert={busy} aria-busy={busy}>
      <SkipLink href="#partnership-board" onClick={(event) => { event.preventDefault(); scrollToBoard(); }}>
        제휴 구함 게시판으로 건너뛰기
      </SkipLink>
      <PageInner>
        <PartnershipStoryHero
          key={storyStart}
          initialChapter={storyStart}
          onChapterChange={selectChapter}
          onInquiry={scrollToBoard}
          partner={partner}
          product={product}
        />
        <PartnershipLedger key={`ledger-${chapter}`} partner={partner} />
        <PartnershipGddooniBoard
          active={partner}
          product={product}
          onChapterChange={next => {
            selectChapter(next);
            setStoryStart(next);
          }}
        />
        <CorpGuide page="partnership" />
      </PageInner>
    </Page>
  );
}

export function isPartnershipChapterId(value: string): value is PartnershipChapterId {
  return (CHAPTER_IDS as readonly string[]).includes(value);
}
