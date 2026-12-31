'use client';

import { Suspense, useCallback, useState } from 'react';
import { usePathname, useSearchParams } from 'next/navigation';
import { CorpGuide } from '@/components/corp/CorpGuide';
import { PageTrail, useCorpHydrated, useMotionPage, useQuietMotion } from './motion/Motion';
import { PartnershipStoryHero } from './PartnershipStoryHero';
import PartnershipGddooniBoard from './PartnershipGddooniBoard';
import { Page, PageInner, SkipLink } from './PartnershipHubExperience.styles';
import { PartnershipTicket } from './PartnershipTicket';
import ticketStyles from './PartnershipTicket.module.css';
import { PARTNER_WANTED, type PartnerTopic } from './partnershipGddooni';
import { findProductById } from './productCatalogData';

export type PartnershipChapterId = 'business' | 'advertising' | 'investment' | 'sponsorship';

const CHAPTER_IDS: readonly PartnershipChapterId[] = ['business', 'advertising', 'investment', 'sponsorship'];

interface PartnershipHubExperienceProps {
  initialChapter?: PartnershipChapterId;
}

/** 제휴하기: 그뚠이 제휴 스토리와 제휴 구함 게시판. */
export function PartnershipHubExperience({ initialChapter = 'business' }: PartnershipHubExperienceProps) {
  return (
    <Suspense fallback={<PartnershipPage chapter={initialChapter} pending />}>
      <PartnershipRoute initialChapter={initialChapter} />
    </Suspense>
  );
}

function PartnershipRoute({ initialChapter }: { initialChapter: PartnershipChapterId }) {
  const path = usePathname()?.split('/').filter(Boolean).at(-1);
  const params = useSearchParams();
  const products = params?.getAll('product');
  const chapter = path && isPartnershipChapterId(path) ? path : initialChapter;
  return <PartnershipPage chapter={chapter} unsure={params?.get('topic') === 'unsure'} productId={products?.length === 1 ? products[0] : undefined} />;
}

function PartnershipPage({ chapter, productId, pending = false, unsure = false }: { chapter: PartnershipChapterId; productId?: string; pending?: boolean; unsure?: boolean }) {
  const hydrated = useCorpHydrated();
  const busy = pending || !hydrated;
  const product = findProductById(productId ?? '');
  const partner = PARTNER_WANTED.find((item) => item.id === chapter) ?? PARTNER_WANTED[0]!;
  const page = useMotionPage();
  const reduced = useQuietMotion();
  const [paused, setPaused] = useState(false);
  const [textOnly, setTextOnly] = useState(false);
  const quiet = reduced || paused || textOnly;

  const selectChapter = (next: PartnerTopic) => {
    if ((unsure ? 'unsure' : chapter) === next) return;
    const url = new URL(window.location.href);
    if (next === 'unsure') url.searchParams.set('topic', 'unsure');
    else {
      if (unsure) url.searchParams.delete('topic');
      url.pathname = '/corp/partnership/' + next;
    }
    if (url.hash === '#sponsor-ending' && next !== 'sponsorship') url.hash = '';
    window.history.replaceState(null, '', url);
  };

  const scrollToBoard = useCallback(() => {
    const target = document.getElementById('partnership-board');
    if (!target) return;

    target.focus({ preventScroll: true });
    target.scrollIntoView({ behavior: quiet ? 'instant' : 'smooth', block: 'start' });
  }, [quiet]);

  return (
    <Page ref={page} id="content-area" aria-labelledby="partnership-hub-title" data-partnership-hub inert={busy} aria-busy={busy}>
      <SkipLink href="#partnership-board" onClick={(event) => { event.preventDefault(); scrollToBoard(); }}>
        제휴 구함 게시판으로 건너뛰기
      </SkipLink>
      <PageTrail cast="partnership" quiet={paused || textOnly} />
      <PageInner className={ticketStyles.page} data-ticket-quiet={quiet || undefined}>
        <PartnershipTicket
          key={product?.id}
          partner={unsure ? undefined : partner}
          product={product}
          onChoose={selectChapter}
          onBoard={scrollToBoard}
          textOnly={textOnly} onTextChange={() => setTextOnly(value => !value)}
          paused={paused} onPauseChange={() => setPaused(value => !value)} reduced={reduced}
        />
        <PartnershipStoryHero
          onChapterChange={selectChapter}
          onInquiry={scrollToBoard}
          partner={partner}
          quiet={quiet}
        />
        <PartnershipGddooniBoard
          active={partner}
          product={product}
          onChapterChange={selectChapter}
        />
        <CorpGuide page="partnership" />
      </PageInner>
    </Page>
  );
}

export function isPartnershipChapterId(value: string): value is PartnershipChapterId {
  return (CHAPTER_IDS as readonly string[]).includes(value);
}
