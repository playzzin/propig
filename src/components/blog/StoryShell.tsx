'use client';

import Link from 'next/link';
import { ArrowRight } from 'lucide-react';
import { useEffect, type CSSProperties, type ReactNode } from 'react';
import { PageTrail, useMotionPage, type TrailCast } from '@/components/corp/motion/Motion';
import { STORY_GUIDES, type StoryGuide } from './storyData';
import styles from './Story.module.css';

export type StoryStyle = CSSProperties & Record<`--${string}`, string | number>;

/** 그뚠스토리 화면의 공통 틀. 앱 셸에서 스크롤되는 main 하나를 그대로 맡고, 읽은 만큼 그뚠이가 위쪽 줄을 걸어간다. */
export function StoryPage({ trail, children }: { trail: TrailCast; children: ReactNode }) {
  const root = useMotionPage();

  // 주소에 #위치가 있는 링크로 바로 열면 브라우저가 앱 셸보다 먼저 위치를 찾다가 놓친다. 화면이 생긴 뒤 한 번 더 맞춘다.
  useEffect(() => {
    const id = window.location.hash.slice(1);
    if (!id) return undefined;
    const frame = window.requestAnimationFrame(() => document.getElementById(id)?.scrollIntoView({ behavior: 'instant', block: 'start' }));
    return () => window.cancelAnimationFrame(frame);
  }, []);

  return (
    <main ref={root} id="content-area" className={styles.page}>
      <PageTrail cast={trail} />
      <div className={styles.inner}>{children}</div>
    </main>
  );
}

export function SectionHead({ id, eyebrow, title, children }: { id: string; eyebrow: string; title: string; children?: ReactNode }) {
  return (
    <div className={styles.sectionHead}>
      <p className={styles.eyebrow}>{eyebrow}</p>
      <h2 id={id}>{title}</h2>
      {children ? <span>{children}</span> : null}
    </div>
  );
}

/** 하위 화면 첫머리. 왼쪽 글, 오른쪽 그림 */
export function StoryHero({ kicker, title, children, art }: { kicker: string; title: ReactNode; children: ReactNode; art: ReactNode }) {
  return (
    <section className={styles.hero} aria-labelledby="story-page-title">
      <div className={styles.heroCopy}>
        <p className={styles.kicker}><span className={styles.liveDot} aria-hidden="true" />{kicker}</p>
        <h1 id="story-page-title">{title}</h1>
        {children}
      </div>
      <div className={styles.heroArt}>{art}</div>
    </section>
  );
}

/** 화면 끝의 다른 이야기 안내 */
export function MoreStories({ current }: { current: StoryGuide['id'] }) {
  return (
    <nav className={styles.more} aria-label="다른 이야기">
      {STORY_GUIDES.filter((guide) => guide.id !== current).map((guide) => (
        <Link key={guide.id} href={guide.href} prefetch={false} style={{ '--accent': guide.accent } as StoryStyle}>
          <span><b>{guide.name}</b><small>{guide.line}</small></span>
          <ArrowRight size={20} aria-hidden="true" />
        </Link>
      ))}
    </nav>
  );
}
