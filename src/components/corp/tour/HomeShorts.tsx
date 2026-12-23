import { Panel, type SceneProps } from './Stage';
import { Cat, Paw } from './StudioArt';
import s from './HomeShorts.module.css';

const image = (pose: string) => '/images/corp/story/emoticons/thumb/' + pose + '.webp';

function Switchboard({ beat }: Pick<SceneProps, 'beat'>) {
  const extension = Math.min(beat, 2);
  const titles = ['안내', '개발', '상담'];
  return (
    <Panel lines={['그뚠엔터 안내입니다!', '개발팀이요? 잠시만요.', '상담 담당자로 돌려드릴게요.', '돌려드릴 내선이 저밖에 없네요.']} beat={beat}>
      <div data-line={beat} className={s.foyer}>
        <svg className={s.room} viewBox="0 0 600 338" fill="#394c67" stroke="#132540" strokeWidth="5">
          <path d="M-4 38H613V270H-4Z" fill="#8caaba" />
          <path d="M-4 -3H608V41H-4ZM-4 222H603V340H-4Z" fill="#dc9461" />
          <path d="M20 56H565V205H20Z" fill="#f8d89d" />
          {[115,228,340,452].map(x => <path key={x} d={`M${x} 58v145`} stroke="#b88058" strokeWidth="3" />)}
          <path d="M80 0V40M510 0V40" />
          {[80,510].map(x => <g key={x} transform={`translate(${x} 35)`}>
            <path d="M-54 19Q-32 -26 0 -19Q35 -25 54 19Z" fill="#223858" />
            <path d="M-18 19Q0 49 18 19" fill="#ffed81" />
          </g>)}
          <rect x="33" y="85" width="126" height="135" rx="13" fill="#14263d" />
          {titles.map((title, i) => <g key={title} transform={`translate(52 ${112 + i * 39})`}>
            <circle r="9" fill={i === extension ? '#a4ffd6' : '#66798b'} strokeWidth="3" stroke="#060f26" />
            <text x="21" y="7" fontSize="23" fill={i === extension ? '#fff4a2' : '#bed5e8'} fontWeight="900" stroke="none">{title}</text>
          </g>)}
          <path key={extension} className={s.cord} d={`M52 ${112 + extension * 39} q-42 7 -25 92t118 55q40 -12 59 -81`} strokeWidth="7" stroke="#4a2437" fill="none" />
        </svg>
        <div className={s.actor}>
          {['hello','work','phone','think','bow'].map((pose, i) =>
            <img key={pose} alt="" className={i === beat ? s.onDuty : i === 4 ? s.bow : undefined} src={image(pose)} />)}
        </div>
        <div className={s.counter}>
          <div className={s.badge} key={extension}><small>그뚠이</small>{titles[extension]}</div>
        </div>
        <svg className={s.handset} viewBox="0 0 110 120" fill="#f86b56" stroke="#341d32" strokeWidth="4">
          <path d="M7 113L20 72Q25 66 84 72L104 113Z" />
          <ellipse cx="54" cy="90" rx="23" ry="15" fill="#ffe7b8" />
          <ellipse cx="54" cy="90" rx="10" ry="7" />
          <path key={extension} className={s.receiver} d="M6 67Q3 34 56 33Q106 34 102 67L72 67L69 55H38L35 67Z" />
        </svg>
        <div className={s.signs}>
          <b data-lit={beat === 1 || beat === 3}>제품 목록</b>
          <b data-lit={beat >= 2}>제휴 문의</b>
        </div>
      </div>
    </Panel>
  );
}

function VacantChair({ beat }: Pick<SceneProps, 'beat'>) {
  return (
    <Panel lines={['방금 여기, 누가 앉아 있었는데…', '조금 전까진 분명 비어 있었어요.', '따뜻한 방석에 발자국, 그리고 렌즈 뚜껑?', '저 자리는 분명 공석인데…']} beat={beat}>
      <div className={s.office} data-turn={beat}>
        <div className={s.glass} />
        <img src={image(['think','hello','shock','think'][beat])} className={s.manager} alt="" />
        <div className={s.shadow} />
        {beat === 0 && <div className={s.tail}><Cat pose="tail" /></div>}
        <svg className={s.stand} viewBox="0 0 180 68" fill="#223354" stroke="#1e2237" strokeWidth="4">
          <path fill="#988c87" d="M81 -4V33L17 48V55H160V48L99 33V-4Z" />
          <circle cx="22" cy="55" r="10" /><circle cx="90" cy="58" r="10" /><circle cx="155" cy="55" r="10" />
        </svg>
        <div className={s.swivel}>
          <div className={s.back}>{!beat && <b>공석</b>}</div>
          {beat > 0 && <div className={s.seat}>
            {beat >= 2 && <>
              <svg viewBox="30 20 140 124"><Paw /></svg>
              <div className={s.cap}><i /></div>
              <span className={s.steam}><i /><i /><i /></span>
            </>}
          </div>}
        </div>
        {beat === 3 && <span className={s.focus}>?</span>}
      </div>
    </Panel>
  );
}

export default function HomeShorts({ id, beat }: SceneProps) {
  return id === '01A' ? <Switchboard beat={beat} /> : <VacantChair beat={beat} />;
}
