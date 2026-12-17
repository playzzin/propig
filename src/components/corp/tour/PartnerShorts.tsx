'use client';

import { Panel, type SceneProps } from './Stage';
import { Cat, Fish } from './StudioArt';
import { Cricket, Glass, Moth, NoodleCup, PaperClip, Soda } from './PartnerExtras';
import s from './PartnerShorts.module.css';

type Shot = Pick<SceneProps, 'beat' | 'bonus'>;
type Pose = 'base' | 'bow' | 'eat' | 'fighting' | 'hello' | 'lol' | 'no' | 'ok' | 'shock' | 'think' | 'work';

function Actor({ pose, className }: { pose: Pose; className: string }) {
  return (
    <div className={className}>
      <img className={s.actor} src={'/images/corp/story/emoticons/thumb/' + pose + '.webp'}
        alt="" width={192} height={192} decoding="async" />
    </div>
  );
}

function FirstOrder({ beat }: Pick<Shot, 'beat'>) {
  const lines = [
    '영업 종료 직전, 첫 손님이 빈 그릇을 내밉니다.',
    '메뉴가 마음에 안 드나 봐요. 전단을 뒤집더니…',
    '앞발로 그린 생선 한 마리. 그뚠이가 개발 노트를 펼칩니다.',
    '“요구사항이 이렇게 명확한 고객은 처음입니다.”',
  ];
  return (
    <Panel lines={lines} beat={beat}>
      <div className={s.shop} data-beat={beat}>
        <div className={s.awning} />
        <div className={s.serviceBell}>영업 중</div>
        <Actor className={s.owner} pose={(['base', 'think', 'work', 'ok'] as const)[beat]} />
        <div className={s.client}><Cat pose="sit" /></div>
        <div className={s.menu} data-flip={beat > 0}>
          <div className={s.print}>
            <span>첫 손님</span><b>모십니다</b>
          </div>
          <div className={s.blank}>
            {beat >= 2 && <div className={s.order}><Fish /></div>}
          </div>
        </div>
        {beat === 1 && <div className={s.sleeve}><Cat pose="paw" /></div>}
        {beat === 2 && <div className={s.foreleg} />}
        {beat === 2 && (
          <div className={s.crayon}>
            <svg viewBox="0 0 32 104" fill="#fd724b" stroke="#142535" strokeWidth="3" strokeLinejoin="round">
              <path d="M5 79V10Q5 5 10 5H22Q27 5 27 10V79L16 100Z" />
              <path d="M5 79L16 100 27 79Z" fill="#ffe29b" />
              <path d="M5 19H27V63H5Z" fill="#fdb844" />
              <path d="M5 31L27 23M5 59L27 51M11 90H21L16 100Z" />
            </svg>
            <div className={s.grip}><Cat pose="paw" /></div>
          </div>
        )}
        {beat >= 2 && (
          <div className={s.notebook}>
            <div className={s.notebookPage}>개발 노트<b>생선 × 1</b></div>
            <div className={s.notebookCover} />
          </div>
        )}
        <div className={s.saucer} />
      </div>
    </Panel>
  );
}

function Billboard({ beat }: Pick<Shot, 'beat'>) {
  const lines = [
    '모델도 광고판도 그뚠이. 세탁 라벨이 살랑입니다.',
    '라벨을 당기자 등 뒤에서 판이 한 장 더 돌아옵니다.',
    '“광고주 구함”… 그뚠이도 곁눈으로 읽어 봅니다.',
    '“양면인데 한쪽은 저희가 씁니다.”',
  ];
  return (
    <Panel lines={lines} beat={beat}>
      <div className={s.street} data-beat={beat}>
        <span className={s.skyline} />
        <span className={s.asphalt} />
        <Actor className={s.walker} pose={beat < 2 ? 'base' : 'no'} />
        <div className={s.straps} />
        <div className={s.sign} data-back={beat > 0}>
          <div className={s.billFront}>
            <Soda />
            <span>한 잔<br />할래요?</span>
          </div>
          <div className={s.billBack}><span>광고주</span><b>구함</b></div>
          <span className={s.fabric}>물세탁</span>
        </div>
        {beat < 2 ? (
          <svg className={s.wind} viewBox="0 0 128 90" fill="none" stroke="#fff9e7" strokeWidth="5" strokeLinecap="round">
            <path d="M9 37H98C142 37 115-7 96 15M48 56H92C115 56 105 88 89 81M3 56H27" />
          </svg>
        ) : (
          <svg className={s.glance} viewBox="0 0 174 128" stroke="#16273a" strokeWidth="5" fill="#ffba85" strokeLinejoin="round">
            <path d="M15 56Q15 4 92 5C187 7 194 101 94 112Q63 114 38 97L5 122 20 81Z" />
            <g fill="#fff9e9">
              <ellipse cx="66" cy="64" rx="26" ry="22" />
              <ellipse cx="117" cy="64" rx="25" ry="22" />
            </g>
            <g className={s.pupils} fill="#16273a">
              <circle cx="56" cy="66" r="9"/><circle cx="107" cy="66" r="9"/>
              <circle cx="54" cy="63" r="3" fill="white" stroke="none"/>
              <circle cx="105" cy="63" r="3" fill="white" stroke="none"/>
            </g>
            <path d="M34 30L76 36M109 37L136 26" strokeWidth="10" strokeLinecap="round" />
            <path d="M148 73Q166 98 150 99T148 73Z" fill="#70deee" strokeWidth="3" />
          </svg>
        )}
      </div>
    </Panel>
  );
}

function Debut({ beat, bonus }: Shot) {
  const lines = [
    '아무도 안 보는데… 객석에서 “귀뚤”.',
    '소리 대신 화면에 또렷이 뜨는 자막, “귀뚤”.',
    '그뚠이가 살금살금 다가와 첫 성우 명찰을 달아 줍니다.',
    '“녹음실까지 걸어서 3초.”' + (bonus ? ' 자막 감수 · 용' : ''),
  ];
  return (
    <Panel lines={lines} beat={beat}>
      <div className={s.booth} data-beat={beat}>
        <span className={s.lamp}>무음 녹화</span>
        <div className={s.fan}><Cricket /></div>
        <svg className={s.microphone} viewBox="0 0 74 164" stroke="#112235" strokeWidth="5" strokeLinecap="round" strokeLinejoin="round">
          <path d="M37 66V151" strokeWidth="11" /><path d="M37 66V151" stroke="#7598b1" />
          <path d="M8 158Q10 142 37 142T66 158Z" fill="#566886" />
          <rect x="16" y="5" width="42" height="66" rx="20" fill="#ffca6e" />
          <path d="M7 41V53Q9 81 37 81T67 53V41M19 23H32M19 34H32M19 45H32M42 23H55M42 34H55M42 45H55" fill="none" />
        </svg>
        <Actor className={s.producer} pose={(['base', 'think', 'bow', 'ok'] as const)[beat]} />
        <div className={s.cueCard} data-subbed={beat > 0}>
          <span>귀뚤</span>
          {bonus && beat === 3 && (
            <b data-tour-bonus="07B">
              <svg viewBox="0 0 90 37" fill="none" stroke="#fb625e" strokeLinecap="round" strokeWidth="5">
                <path d="M3 22C40 28 98 11 75 6C61 3 64 29 81 31" />
              </svg>
              자막 감수 · 용
            </b>
          )}
        </div>
        {beat > 1 && (
          <div className={s.badge}>
            <svg viewBox="0 0 100 54" stroke="#1d2a40" fill="none" strokeLinejoin="round">
              <path d="M21 5L50 49 79 5" strokeWidth="13" />
              <path d="M21 5L50 49 79 5" stroke="#ff6e4f" strokeWidth="6" />
            </svg>
            첫 성우
          </div>
        )}
      </div>
    </Panel>
  );
}

const days = ['월', '화', '수', '목', '금', '토', '일'];

function Spreadsheet({ beat }: Pick<Shot, 'beat'>) {
  const lines = [
    '계획서 백 장. 매출 탭 옆에 종이 한 장이 삐져나왔어요.',
    '새 탭의 이름은… 매일 출근.',
    '월화수목금토일. 출근하는 얼굴은 한결같습니다.',
    '“장표는 줄이고 질문을 받겠습니다.”',
  ];
  return (
    <Panel lines={lines} beat={beat}>
      <div className={s.office} data-beat={beat}>
        <div className={s.sheetTabs}>
          <span>매출</span>
          <b>{beat > 0 && '매일 출근'}</b>
        </div>
        <div className={s.grid}>
          {beat > 0 && days.map((day, index) => (
            <div className={s.day} key={day}>
              <span>{day}</span>
              {beat >= 2 && (
                <div className={s.photo} style={{ animationDelay: (index * 126) + 'ms' }}>
                  <img src="/images/corp/story/emoticons/thumb/base.webp" alt="" width={192} height={192} />
                </div>
              )}
            </div>
          ))}
          {beat < 2 && <span className={s.cell} />}
          {beat === 3 && <span className={s.overtime}>개근!</span>}
        </div>
        <Actor className={s.employee} pose={(['work', 'think', 'shock', 'lol'] as const)[beat]} />
      </div>
    </Panel>
  );
}

function Inspection({ beat }: Pick<Shot, 'beat'>) {
  const lines = [
    '저금통에서 나온 회계 담당 나방, 빈칸을 발견했습니다.',
    '돋보기로 열심히 들여다봐도 여전히 빈칸.',
    '실사 완료. 빈칸에 ‘아직 모름’ 메모를 붙입니다.',
    '“이 칸은 아직 모른다고 써 주세요.” ‘바라는 것’의 질문부터 정리해요.',
  ];
  return (
    <Panel lines={lines} beat={beat}>
      <div className={s.audit} data-beat={beat}>
        <Actor className={s.chair} pose={(['base', 'think', 'shock', 'hello'] as const)[beat]} />
        <div className={s.clipboard}>
          <span>관심 분야</span>
          <span>확인할 질문</span>
          {beat >= 2 && <b>아직 모름</b>}
        </div>
        <div className={s.auditor}>
          <div className={s.wings}><Moth /></div>
          <div className={s.inspect}><Glass /></div>
        </div>
        {beat === 1 && <span className={s.unknown}>?</span>}
      </div>
    </Panel>
  );
}

function Rations({ beat, bonus }: Shot) {
  const lines = [
    '금고 속에서 비상 라면 한 컵을 꺼냈습니다.',
    '큰 컵 속에 내일 먹을 작은 컵.',
    '그 안에 모레 먹을 더 작은 컵. 맨 안쪽에는 포크 하나!',
    '“이건 내일의 제가 숨겨 놨네요.”' + (bonus ? ' 생선 쪽지엔 “감독님 식대는 따로요.”' : ''),
  ];
  return (
    <Panel lines={lines} beat={beat}>
      <div className={s.vault}>
        <span className={s.caution}>비상식량</span>
        <Actor className={s.hungry} pose={(['eat', 'shock', 'think', 'eat'] as const)[beat]} />
        {beat >= 2 && (
          <>
            <svg className={s.fork} viewBox="0 0 44 154" fill="#f3fbfe" stroke="#16273a" strokeWidth="4" strokeLinejoin="round">
              <path d="M4 5H11L13 46H18L19 5H25L26 46H31L33 5H40V53L28 68 31 143Q22 159 13 143L16 68 4 53Z" />
            </svg>
            <span className={s.tinyCup}><NoodleCup /></span>
            {bonus && <span className={s.memo} data-tour-bonus="09A"><Fish /></span>}
          </>
        )}
        {beat >= 1 && <span className={s.smallCup}><NoodleCup /></span>}
        <span className={s.bigCup}><NoodleCup /></span>
        <span className={s.peel} />
      </div>
    </Panel>
  );
}

function Paperwork({ beat }: Pick<Shot, 'beat'>) {
  const lines = [
    '영수증 보관함을 여는 순간…',
    '보관함도 자기 영수증을 한 장 뽑습니다.',
    '그뚠이가 도로 넣으려는데, 클립이 폴짝 뛰어 뚜껑을 닫습니다.',
    '“무한 경비 처리 직전에 멈췄습니다.”',
  ];
  return (
    <Panel lines={lines} beat={beat}>
      <div className={s.archive} data-beat={beat}>
        <Actor className={s.clerk} pose={(['work', 'think', 'bow', 'shock'] as const)[beat]} />
        <div className={s.binBack} />
        <div className={s.lid} />
        {beat >= 1 && (
          <div className={s.slip}>
            <svg viewBox="0 0 90 90" stroke="#16273a" strokeWidth="5" strokeLinejoin="round">
              <path d="M10 28H80V79H10Z" fill="#58b69b" />
              <path d="M5 14H85V32H5Z" fill="#317e79" />
              <path d="M33 48H57V61H33Z" fill="white" />
            </svg>
            <i /><i /><i />
          </div>
        )}
        <div className={s.bin}><span>보관함</span></div>
        <div className={s.clip}>
          <PaperClip />
          <span />
          <svg viewBox="0 0 85 24" stroke="#16273a" strokeWidth="6" strokeLinecap="round" strokeLinejoin="round" fill="none">
            <path d="M34 3L32 18H11M51 3L53 18H74" />
          </svg>
        </div>
        {beat >= 2 && <span className={s.snap}>딱!</span>}
      </div>
    </Panel>
  );
}

function Minutes({ beat }: Pick<Shot, 'beat'>) {
  const lines = [
    '“시너지”만 세 번. 회의록에 할 일이 하나도 없어요.',
    '그뚠이가 종이를 반으로 접어 나눕니다.',
    '우리는 시험할 기능을 만들고, 함께할 분은 고객 사례를 나눕니다.',
    '“드디어 회의록에 동사가 생겼다.”',
  ];
  return (
    <Panel lines={lines} beat={beat}>
      <div className={s.meeting} data-beat={beat}>
        <Actor className={s.secretary} pose={(['base', 'think', 'ok', 'fighting'] as const)[beat]} />
        <div className={s.desk} />
        <div className={s.spread} data-split={beat > 1}>
          <div className={s.ours}><span>우리가 할 일</span><b>시험할 기능 만들기</b></div>
          <div className={s.theirs}><span>함께할 분이 할 일</span><b>고객 사례 나누기</b></div>
        </div>
        {beat < 2 && (
          <div className={s.proof}>
            <i>시너지</i><i>시너지</i><i>시너지</i><b />
          </div>
        )}
      </div>
    </Panel>
  );
}

export default function PartnerShorts({ id, beat, bonus }: SceneProps) {
  switch (id) {
    case '06A': return <FirstOrder beat={beat} />;
    case '06B': return <Minutes beat={beat} />;
    case '07A': return <Billboard beat={beat} />;
    case '07B': return <Debut beat={beat} bonus={bonus} />;
    case '08A': return <Spreadsheet beat={beat} />;
    case '08B': return <Inspection beat={beat} />;
    case '09A': return <Rations beat={beat} bonus={bonus} />;
    case '09B': return <Paperwork beat={beat} />;
    default: return null;
  }
}
