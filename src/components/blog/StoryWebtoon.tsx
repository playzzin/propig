'use client';

import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, PencilLine } from 'lucide-react';
import dynamic from 'next/dynamic';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import FounderStory from '@/components/corp/FounderStory';
import { Emo } from '@/components/corp/GeuttunStoryMotion';
import { useScene } from '@/components/corp/motion/Motion';
import { useAdminAccess } from '@/hooks/useAdminAccess';
import { fetchWebtoonCatalog, fetchWebtoonEpisode } from '@/services/webtoonService';
import { MoreStories, StoryHero, StoryPage } from './StoryShell';
import { TOON_EPISODES } from './storyData';
import { closeHash, openHash, replaceHash, useHash } from './webtoon/screen';
import { Shelf } from './webtoon/Shelf';
import { WebtoonViewer } from './webtoon/Viewer';
import { buildShelf, episodesOf, toReaderEpisode, type ReaderEpisode, type ReaderSeries, type WebtoonCatalog } from './webtoon/webtoonModel';
import base from './Story.module.css';
import styles from './StoryPages.module.css';

/** 작업실은 관리자가 열 때만 받는다 */
const WebtoonStudio = dynamic(() => import('./webtoon/studio/Studio').then((module) => module.WebtoonStudio), { ssr: false });

const MINUTE = 60_000;
type Manager = ReturnType<typeof useAdminAccess>['currentUser'];

/** 올린 웹툰은 컷을 받아 온 뒤에, 기본 작품은 바로 펼친다. */
function OpenEpisode({ episode, series, siblings, manager }: { episode: ReaderEpisode; series: ReaderSeries; siblings: readonly ReaderEpisode[]; manager: Manager }) {
  const query = useQuery({
    queryKey: ['webtoon', 'episode', episode.id, manager?.uid ?? ''], queryFn: () => fetchWebtoonEpisode(episode.id, manager),
    enabled: !episode.cuts, staleTime: 5 * MINUTE, retry: 1,
  });
  const full = useMemo(() => (query.data ? toReaderEpisode(query.data, series) : episode), [episode, query.data, series]);
  return (
    <WebtoonViewer
      series={series} episode={full} siblings={siblings} error={query.isError && !query.isFetching ? query.error.message : null} onRetry={() => void query.refetch()}
      onOpen={(id) => openHash(`read/${id}`, true)} onClose={() => closeHash(`series/${series.id}`)}
    />
  );
}

export function StoryWebtoon() {
  const hash = useHash();
  const { currentUser, isAdmin, isCheckingAdmin } = useAdminAccess();
  const manager = isAdmin ? currentUser : null;
  const client = useQueryClient();
  const catalogKey = ['webtoon', 'catalog', manager?.uid ?? ''] as const;
  const catalog = useQuery<WebtoonCatalog, Error>({
    queryKey: catalogKey, queryFn: () => fetchWebtoonCatalog(manager), staleTime: MINUTE, retry: 1,
    placeholderData: (previous) => previous,
  });
  const shelf = useMemo(() => buildShelf(catalog.data), [catalog.data]);
  const [picked, setPicked] = useState<string | null>(null);
  const [now] = useState(() => Date.now());
  const { ref, visible } = useScene<HTMLElement>();

  // #read/화, #series/시리즈, #studio, 그리고 예전부터 쓰던 #화-id 와 #dev-survival
  const [route, ...rest] = hash.split('/');
  const target = rest.join('/');
  const readId = route === 'read' ? target : shelf.episodes.some((item) => item.id === hash) ? hash : '';
  const reading = readId ? shelf.episodes.find((item) => item.id === readId) : undefined;
  const readingSeries = reading && shelf.series.find((series) => series.id === reading.seriesId);
  const linked = readingSeries?.id ?? (route === 'series' ? target : hash === 'dev-survival' ? hash : '');
  const selected = [linked, picked].find((id) => id && shelf.series.some((series) => series.id === id)) ?? null;
  const settled = !catalog.isPending && !isCheckingAdmin;
  const lost = settled && Boolean(readId) && !reading;

  useEffect(() => {
    if (!linked) return undefined;
    // 창을 닫은 뒤에도 보던 시리즈가 펼쳐져 있게 하고, 시리즈 링크로 들어왔으면 책장으로 내려간다.
    const frame = window.requestAnimationFrame(() => {
      setPicked(linked);
      if (!readId) document.getElementById('series')?.scrollIntoView({ behavior: 'instant', block: 'start' });
    });
    return () => window.cancelAnimationFrame(frame);
  }, [linked, readId]);

  const select = (id: string) => {
    setPicked(id);
    if (route === 'series' || hash === 'dev-survival') replaceHash(`series/${id}`);
  };
  const open = (id: string) => openHash(`read/${id}`);
  const refresh = useCallback(() => client.invalidateQueries({ queryKey: ['webtoon'] }), [client]);
  const uploaded = catalog.data?.series.length ?? 0;
  const works = shelf.series.slice(0, 3);

  return (
    <StoryPage trail="storyWebtoon">
      <StoryHero
        kicker={`${SITE_MODE_NAMES.blog} · 그뚠웹툰`}
        title={<>웃기지? <em>난 안 웃겼어.</em></>}
        art={(
          <div className={styles.toonArt} aria-hidden="true">
            <img src="/images/corp/founder-story/book/episode-1.webp" width={1024} height={1536} alt="" />
            <img src={TOON_EPISODES[0].panels[3].image} width={1536} height={1024} alt="" />
          </div>
        )}
      >
        <p>창업하다 생긴 일을 만화로 옮겼습니다. 스크롤로 쭉 내려 읽거나 책장처럼 넘겨 읽을 수 있고, 모두 무료입니다.</p>
        <div className={styles.works}>
          {works.map((series) => (
            <a key={series.id} href={`#series/${series.id}`} onClick={(event) => {
              event.preventDefault();
              setPicked(series.id);
              const calm = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
              document.getElementById('series')?.scrollIntoView({ behavior: calm ? 'instant' : 'smooth', block: 'start' });
            }}>
              <b>{series.title}</b><small>{[series.genre, `${episodesOf(shelf, series.id).length}화`].filter(Boolean).join(' · ')}</small><ArrowDown size={18} aria-hidden="true" />
            </a>
          ))}
        </div>
        {manager ? <div className={base.actions}><button type="button" className={base.primary} onClick={() => openHash('studio')}><PencilLine size={20} aria-hidden="true" />웹툰 작업실</button></div> : null}
      </StoryHero>

      <Shelf
        shelf={shelf} selected={selected} now={now} onSelect={select} onOpen={open}
        failed={lost ? '찾는 웹툰이 없습니다. 지웠거나 아직 공개하지 않은 화일 수 있습니다.' : catalog.isError ? '새로 올라온 웹툰을 불러오지 못했습니다. 아래 작품은 그대로 볼 수 있습니다.' : null}
        onRetry={() => void catalog.refetch()} onStudio={manager ? () => openHash('studio') : undefined} onEdit={manager ? (id) => openHash(`studio/${id}`) : undefined}
      />

      {/* 창업배경 책은 밝은 바탕을 전제로 만든 화면이라 종이 위에 올린다 */}
      <div className={styles.paper}><FounderStory /></div>

      {settled && !uploaded ? (
        <section ref={ref} className={base.soon} aria-labelledby="toon-soon-title">
          <div className={base.soonArt}><Emo id="think" play={visible} fx className={base.emoticon} /></div>
          <div>
            <h2 id="toon-soon-title">새 연재는 준비 중입니다</h2>
            <p>아직 공개 날짜가 정해지지 않았습니다. 새 작품이 완성되면 이 화면에 올립니다.</p>
          </div>
        </section>
      ) : null}

      <MoreStories current="webtoon" />

      {reading && readingSeries ? <OpenEpisode key={reading.id} episode={reading} series={readingSeries} siblings={episodesOf(shelf, readingSeries.id)} manager={manager} /> : null}
      {manager && route === 'studio' && catalog.data && !catalog.isPlaceholderData ? (
        <WebtoonStudio manager={manager} catalog={catalog.data} firstEpisode={target || null} refresh={refresh} onClose={() => closeHash('series')} />
      ) : null}
    </StoryPage>
  );
}
