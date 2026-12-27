'use client';

import { BookOpen, Check, EyeOff, PencilLine, Play, RotateCcw } from 'lucide-react';
import { useMemo, useState, type CSSProperties } from 'react';
import { Emo } from '@/components/corp/GeuttunStoryMotion';
import { useScene } from '@/components/corp/motion/Motion';
import { SectionHead } from '../StoryShell';
import base from '../Story.module.css';
import { useReading } from './readingStore';
import { episodesOf, STATUS_LABEL, type ReaderEpisode, type ReaderSeries, type Shelf as ShelfData } from './webtoonModel';
import styles from './Shelf.module.css';

const DAY = 86_400_000;
const dateText = (at: number) => new Intl.DateTimeFormat('ko-KR', { year: 'numeric', month: 'long', day: 'numeric' }).format(at);
const hasRead = (p: number | undefined) => (p ?? 0) >= 0.97;

function SeriesCard({ series, episodes, selected, fresh, onSelect }: {
  series: ReaderSeries; episodes: readonly ReaderEpisode[]; selected: boolean; fresh: boolean; onSelect: () => void;
}) {
  return (
    <li>
      <button type="button" className={styles.card} aria-pressed={selected} onClick={onSelect} style={{ '--series': series.color } as CSSProperties}>
        <span className={styles.cover}>
          {series.cover ? <img src={series.cover} alt="" loading="lazy" decoding="async" /> : <Emo id={series.mascot} play={false} className={styles.coverEmo} />}
          <span className={styles.badges}>
            {series.hidden ? <i data-tone="hidden"><EyeOff size={12} aria-hidden="true" />비공개</i> : <i data-tone={series.status}>{STATUS_LABEL[series.status]}</i>}
            {fresh ? <i data-tone="new">새 화</i> : null}
          </span>
        </span>
        <span className={styles.cardText}>
          <b>{series.title}</b>
          <small>{[series.genre, episodes.length ? `${episodes.length}화` : '준비 중'].filter(Boolean).join(' · ')}</small>
        </span>
        <span className={styles.peek} aria-hidden="true"><Emo id={series.mascot} play={selected} /></span>
      </button>
    </li>
  );
}

function SeriesRoom({ series, episodes, now, onOpen, onEdit }: {
  series: ReaderSeries; episodes: readonly ReaderEpisode[]; now: number; onOpen: (id: string) => void; onEdit?: (episodeId: string) => void;
}) {
  const { read } = useReading();
  const { ref, visible } = useScene<HTMLDivElement>();
  const visited = episodes.filter((episode) => read[episode.id]).sort((a, b) => (read[b.id]?.at ?? 0) - (read[a.id]?.at ?? 0))[0];
  const after = visited && hasRead(read[visited.id]?.p) ? episodes[episodes.indexOf(visited) + 1] : visited;
  const first = episodes[0];
  return (
    <div ref={ref} className={styles.room} style={{ '--series': series.color } as CSSProperties}>
      <header className={styles.roomHead}>
        <div>
          <p>{[series.genre, STATUS_LABEL[series.status]].filter(Boolean).join(' · ')}</p>
          <h3>{series.title}</h3>
          {series.summary ? <span>{series.summary}</span> : null}
          <div className={base.actions}>
            {after ? <button type="button" className={base.primary} onClick={() => onOpen(after.id)}><Play size={18} aria-hidden="true" />{after.number}화 이어 보기</button> : null}
            {first && first !== after ? (
              <button type="button" className={after ? base.ghost : base.primary} onClick={() => onOpen(first.id)}><BookOpen size={18} aria-hidden="true" />첫 화부터</button>
            ) : null}
          </div>
        </div>
        <div className={styles.host} aria-hidden="true"><Emo id={episodes.length ? series.mascot : 'work'} play={visible} fx className={base.emoticon} /></div>
      </header>
      {episodes.length ? (
        <ol className={styles.episodes}>
          {episodes.map((episode, index) => {
            const p = read[episode.id]?.p;
            const done = hasRead(p);
            return (
              <li key={episode.id} style={{ '--i': Math.min(index, 10) } as CSSProperties}>
                <button type="button" className={styles.episode} onClick={() => onOpen(episode.id)} data-done={done || undefined}>
                  <span className={styles.thumb}>
                    {episode.thumb ? <img src={episode.thumb} alt="" loading="lazy" decoding="async" /> : null}
                    {p && !done ? <i style={{ width: `${Math.round(p * 100)}%` }} /> : null}
                  </span>
                  <span className={styles.episodeText}>
                    <small>
                      {episode.number}화
                      {episode.publishedAt && now - episode.publishedAt < 7 * DAY ? <em>새 화</em> : null}
                      {episode.hidden ? <em data-tone="hidden">비공개</em> : null}
                    </small>
                    <b>{episode.title}</b>
                    <span>{[`${episode.cutCount}${episode.mode === 'flip' ? '장 · 책넘김' : '컷 · 스크롤'}`, episode.publishedAt ? dateText(episode.publishedAt) : ''].filter(Boolean).join(' · ')}</span>
                  </span>
                  {done ? <span className={styles.done}><Check size={15} aria-hidden="true" />읽음</span> : null}
                </button>
                {onEdit ? <button type="button" className={styles.edit} onClick={() => onEdit(episode.id)} aria-label={`${episode.number}화 ${episode.title} 고치기`}><PencilLine size={18} aria-hidden="true" /></button> : null}
              </li>
            );
          })}
        </ol>
      ) : <p className={styles.empty}>첫 화를 그리는 중입니다. 완성되면 여기에 올라옵니다.</p>}
    </div>
  );
}

/** 시리즈를 고르고 회차를 펼치는 책장 */
export function Shelf({ shelf, selected, now, failed, onRetry, onSelect, onOpen, onStudio, onEdit }: {
  shelf: ShelfData; selected: string | null; now: number; failed: string | null; onRetry: () => void;
  onSelect: (id: string) => void; onOpen: (id: string) => void; onStudio?: () => void; onEdit?: (episodeId: string) => void;
}) {
  const [genre, setGenre] = useState('');
  const genres = useMemo(() => [...new Set(shelf.series.map((series) => series.genre).filter(Boolean))], [shelf.series]);
  const filter = genres.includes(genre) ? genre : '';
  const list = filter ? shelf.series.filter((series) => series.genre === filter) : shelf.series;
  const current = list.find((series) => series.id === selected) ?? list[0];

  return (
    <section id="series" className={styles.shelf} aria-labelledby="series-title">
      <div className={styles.head}>
        <SectionHead id="series-title" eyebrow="SERIES" title="무슨 이야기부터 볼래?">시리즈를 고르고 한 화를 누르면 바로 펼쳐집니다. 스크롤과 책넘김은 읽는 중에도 바꿀 수 있습니다.</SectionHead>
        {onStudio ? <button type="button" className={base.ghost} onClick={onStudio}><PencilLine size={18} aria-hidden="true" />웹툰 작업실</button> : null}
      </div>
      {shelf.series.length > 3 && genres.length > 1 ? (
        <div className={styles.genres} role="group" aria-label="장르">
          {['', ...genres].map((name) => <button key={name} type="button" aria-pressed={filter === name} onClick={() => setGenre(name)}>{name || '전체'}</button>)}
        </div>
      ) : null}
      {failed ? (
        <p className={styles.notice} role="alert">{failed}<button type="button" onClick={onRetry}><RotateCcw size={16} aria-hidden="true" />다시 불러오기</button></p>
      ) : null}
      <ul className={styles.cards}>
        {list.map((series) => {
          const episodes = episodesOf(shelf, series.id);
          return (
            <SeriesCard
              key={series.id} series={series} episodes={episodes} selected={series === current} onSelect={() => onSelect(series.id)}
              fresh={episodes.some((episode) => episode.publishedAt > 0 && now - episode.publishedAt < 7 * DAY)}
            />
          );
        })}
      </ul>
      {current ? <SeriesRoom key={current.id} series={current} episodes={episodesOf(shelf, current.id)} now={now} onOpen={onOpen} onEdit={current.builtin ? undefined : onEdit} /> : null}
    </section>
  );
}
