'use client';

import { ArrowUpRight } from 'lucide-react';
import Link from 'next/link';
import { useEffect, useState } from 'react';
import { useQuietMotion, useScene } from './motion/Motion';
import styles from './CorpGuide.module.css';

const routes = {
  company: ['company/introduction', '회사소개', '네 브랜드 중 누가 서버비를 낼까요?', 'think', 'bulb'],
  ceo: ['company/ceo-intro', '대표소개', '면접 전에 사장부터 검증하세요.', 'bow', 'star'],
  staff: ['company/staff-intro', '직원소개', '101명 중 점심 먹는 사람을 찾으세요.', 'eat', 'question'],
  product: ['company/product-introduction', '제품소개', '사장이 밤새 만든 걸 낮에 구경하세요.', 'work', 'flame'],
  partnership: ['partnership/business', '제휴하기', '좋은 아이디어라면 커피는 제가 쏩니다.', 'coffee', 'note'],
  jobs: ['careers/jobs', '채용정보', '회식 인원 두 명에 도전합니다.', 'fighting', 'star'],
  apply: ['careers/apply', '지원하기', '지원서가 오면 사장이 벌떡 일어납니다.', 'shock', 'bang'],
} as const;

type Page = keyof typeof routes;
const next: Record<Page, Page[]> = {
  company: ['ceo', 'product', 'partnership'],
  ceo: ['staff', 'product', 'partnership'],
  staff: ['jobs', 'apply', 'ceo'],
  product: ['partnership', 'company', 'staff'],
  partnership: ['product', 'ceo', 'jobs'],
  jobs: ['apply', 'staff', 'ceo'],
  apply: ['jobs', 'staff', 'company'],
};

type ReactionProps = { pose: string; item?: string; size?: number; className?: string };

export function GddooniReaction({ pose, item, size = 64, className = '' }: ReactionProps) {
  const { ref, visible, seen } = useScene<HTMLSpanElement>();
  const quiet = useQuietMotion();
  const [ready, setReady] = useState('');
  useEffect(() => {
    const node = ref.current;
    if (!node || quiet || !visible) return;
    const host = node.closest<HTMLElement>('button, a, article, li') ?? node;
    let hop: Animation | undefined;
    const react = () => {
      hop?.cancel();
      hop = node.animate([
        { transform: 'none' }, { transform: 'translateY(-8%) rotate(-9deg)', offset: .38 },
        { transform: 'rotate(5deg)', offset: .7 }, { transform: 'none' },
      ], { duration: 640, easing: 'cubic-bezier(.2,.8,.2,1)' });
    };
    host.addEventListener('pointerenter', react);
    host.addEventListener('focus', react);
    host.addEventListener('click', react);
    return () => {
      hop?.cancel();
      host.removeEventListener('pointerenter', react);
      host.removeEventListener('focus', react);
      host.removeEventListener('click', react);
    };
  }, [ref, quiet, visible]);

  return (
    <span ref={ref} data-motion-scene="" aria-hidden="true" data-active={visible && !quiet}
      className={styles.reaction + ' ' + className} style={{ width: size, height: size }}>
      <span className={styles.window}>
        <img className={styles.thumb} src={'/images/corp/story/emoticons/thumb/' + pose + '.webp'}
          alt="" loading="lazy" width="192" height="192" />
        {seen && !quiet && <img key={pose} className={styles.strip} data-ready={ready === pose}
          src={'/images/corp/story/emoticons/' + pose + '.webp'} alt="" decoding="async"
          onLoad={event => { const image = event.currentTarget;
            void image.decode().then(() => { if (image.isConnected) setReady(pose); }).catch(() => {});
          }} />}
      </span>
      {item && <img className={styles.item} alt="" loading="lazy" width="24" height="24"
        src={'/images/corp/story/items/' + item + '.webp'} />}
    </span>
  );
}

export function CorpGuide({ page }: { page: Page }) {
  return (
    <section id="corp-guide" aria-label="그뚠이 길잡이" className={styles.guide}>
      <h2>그뚠이 길잡이</h2>
      <div className={styles.links}>
        {next[page].map(id => {
          const [path, label, line, pose, item] = routes[id];
          return (
            <Link key={id} href={'/corp/' + path} prefetch={false} className={styles.card}>
              <GddooniReaction pose={pose} item={item} />
              <span className={styles.copy}><strong>{label}</strong>{line}</span>
              <ArrowUpRight size={19} aria-hidden="true" />
            </Link>
          );
        })}
      </div>
    </section>
  );
}
