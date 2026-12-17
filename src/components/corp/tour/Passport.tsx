'use client';

import { useState } from 'react';
import { usePathname } from 'next/navigation';
import Link from 'next/link';
import { ArrowUpRight, Camera, Check, Play, Search } from 'lucide-react';
import { Seal } from './Seal';
import { useTour } from './Tour';
import { stamps, stops, titles, type EggId } from './tourData';
import { closeTour, requestReplay, resetTour, showTour, startShort } from './tourState';
import s from './Tour.module.css';


export default function Passport() {
  const { found } = useTour();
  const here = (usePathname() ?? '').replace(/\/$/, '');
  const [confirm, setConfirm] = useState(false);
  const [hint, setHint] = useState<EggId | null>(null);
  const count = stamps(found);
  return (
    <section className={s.book} data-tour-passport="">
      <header>
        <small>그뚠엔터 · 사옥 견학</small>
        <h2 id="tour-title">단체사진은 누가 찍었지?</h2>
        <div className={s.score}>
          <b data-tour-visits={count}>방문 도장 {count}/11</b>
          <b data-tour-scenes={found.length}>비밀 장면 {found.length}/22</b>
        </div>
        <p>한 곳에 도장 하나, 두 번째 장면엔 별 하나. 제목을 누르면 그곳에서 다시 볼 수 있어요.</p>
        <button type="button" className={s.roofLink} onClick={() => showTour('roof')} data-tour-to-roof="">
          <Camera size={20} /> 옥상 사진 보기
        </button>
      </header>
      <ol>
        {stops.map(({ key, floor, name, path, hints }, index) => {
          const ids: EggId[] = [`${key}A`, `${key}B`];
          const total = ids.filter(id => found.includes(id)).length;
          return (
            <li key={key} data-imprint={total}>
              <h3>
                <Seal index={index} total={total} />
                <small>{floor}</small>{name}
              </h3>
              {ids.map((id, i) => found.includes(id) ? (
                here === path ?
                  <button key={id} data-replay={id} type="button" onClick={() => {
                    // Reuse only the currently displayed public job or product summary.
                    const cue = document.querySelector<HTMLElement>(`main [data-tour-egg="${id}"]`);
                    startShort(id, cue?.dataset.tourDetail);
                  }}><Play size={14} />{titles[id]}</button>
                  : <Link key={id} data-replay={id} href={path} prefetch={false} onNavigate={() => requestReplay(id)}><Play size={14} />{titles[id]}</Link>
              ) : (
                <div key={id}>
                  <button type="button" data-hint={id} aria-expanded={hint === id} onClick={() => setHint(hint === id ? null : id)}>
                    <Search size={15} />{i === 0 ? '첫' : '두 번째'} 단서 {hint === id ? '접기' : '보기'}
                  </button>
                  {hint === id && <div className={s.hint}>
                    <p>{hints[i]}</p>
                    {here === path ? <button type="button" onClick={closeTour}><Check size={15} />이곳에서 찾아보기</button>
                      : <Link href={path} prefetch={false}><ArrowUpRight size={16} />{name} 가기</Link>}
                  </div>}
                </div>
              ))}
            </li>
          );
        })}
      </ol>
      <footer>
        <p>이 탭에서만 간직하는 기념 도장이에요. 저장을 차단한 경우 새로고침하면 사라질 수 있어요.</p>
        {confirm ? <div role="group" aria-label="수첩 초기화 확인">
          <p>도장과 별, 단서와 커피 장난 기록을 모두 지울까요?</p>
          <button type="button" onClick={() => setConfirm(false)}>취소</button>
          <button type="button" className={s.erase} onClick={resetTour}>견학 기록만 지우기</button>
        </div> : <button type="button" onClick={() => setConfirm(true)}>수첩 초기화</button>}
      </footer>
    </section>
  );
}
