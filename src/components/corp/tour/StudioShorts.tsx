'use client';

import Image from 'next/image';
import { useId, type CSSProperties } from 'react';
import { Panel, type SceneProps } from './Stage';
import { Cat } from './StudioArt';
import styles from './StudioShorts.module.css';

type Cut = Pick<SceneProps, 'beat'>;
type Pose = 'hello' | 'ok' | 'think' | 'work' | 'run' | 'shock' | 'bow' | 'heart' | 'eat' | 'dance' | 'fighting' | 'lol' | 'phone' | 'coffee' | 'base';
type Exposure = [Pose, Pose, Pose, Pose];

function Actor({ beat, poses, className }: Cut & { poses: Exposure; className: string }) {
  // Decode the next poses while the opening cut plays. There is no new image request at the punchline.
  return (
    <span className={className}>
      {[...new Set(poses)].map(pose => (
        <Image key={pose} unoptimized alt="" src={`/images/corp/story/emoticons/thumb/${pose}.webp`}
          width={192} height={192} loading="eager" className={styles.actor} data-on={poses[beat] === pose} />
      ))}
    </span>
  );
}

function Flight({ beat }: Cut) {
  const world = useId();
  const captions = [
    '김이 식기 전에 지구를 한 바퀴!',
    '어라, 반대편에서 돌아오는데?',
    '착륙 허가합니다. 단, 뚜껑은 닫아 주세요.',
    '세계 일주 완료. 면은 아직 덜 익었습니다.',
  ];
  return (
    <Panel lines={captions} beat={beat}>
      <div className={styles.flight} data-beat={beat}>
        <svg className={styles.set} viewBox="0 0 800 450">
          <defs>
            <clipPath id={world}><circle cx="390" cy="193" r="156" /></clipPath>
          </defs>
          <path fill="#cef2f6" d="M0 0H800V450H0Z" />
          <g fill="#fff">
            <path d="M-10 115Q-7 60 32 67Q61 9 105 65Q163 58 159 113Z" />
            <path d="M807 140H621Q619 98 660 102Q677 42 727 79Q742 38 778 64L808 68Z" />
          </g>
          <g clipPath={`url(#${world})`}>
            <circle cx="390" cy="193" r="156" fill="#4fb2ce" />
            <g className={styles.atlas} fill="#bcdb73" stroke="#358868" strokeWidth="4" strokeLinejoin="round">
              {[0, 341].map(dx => (
                <path key={dx} transform={`translate(${dx})`}
                  d="M224 60 266 57 294 88 315 72 341 97 310 118 271 149 291 180 316 188 345 214 328 255 310 268 288 312 277 271 288 215 271 184 250 173 230 134ZM343 26 383 32 382 69 358 89 338 67ZM387 109 400 70 461 32 542 64 562 125 528 113 504 141 511 169 482 205 464 169 437 174 449 212 417 265 394 254 387 209 351 193 345 162 371 129 410 133 422 158 430 142 409 111 381 127ZM487 264 515 235 550 247 543 282 519 291 486 284Z" />
              ))}
            </g>
            <g fill="none" stroke="#fff" opacity=".43" strokeWidth="2.5">
              <ellipse cx="390" cy="193" rx="79" ry="155" />
              <path d="M219 193H557M254 114Q391 147 526 114M254 270Q390 239 526 270M390 23V357" />
            </g>
          </g>
          <circle cx="390" cy="193" r="156" fill="none" stroke="#1e4869" strokeWidth="6" />
          <path className={styles.flightPath} stroke="#226a82" strokeWidth="5" strokeDasharray="11 10"
            fill="none" d="M22 157Q126 12 243 85T477 113T798 96M45 154Q145 90 286 135T530 170Q581 173 630 236" />
          <path fill="#75412d" d="M0 347H800V450H0Z" />
          <path fill="#ffc375" d="M0 349H800V430H0Z" />
          <ellipse cx="164" cy="387" rx="121" ry="23" fill="#df9059" />
          <ellipse cx="626" cy="401" rx="126" ry="23" fill="#df9059" />
          <path className={styles.steam} stroke="#fff7de" strokeLinecap="round" strokeWidth="14" fill="none"
            d="M579 210q22-22 1-39q-20-15 2-36M626 193q18-20 0-45q-18-15 8-34M676 203q22-20 0-39q-17-19 4-32" />
          <g stroke="#56291d" strokeLinejoin="round" strokeWidth="6">
            <path fill="#fff8e6" d="M517 253H740L707 393Q634 423 552 393Z" />
            <path fill="#dc4635" stroke="none" d="M529 286Q626 315 728 286L712 359Q631 389 546 359Z" />
            <ellipse cx="629" cy="248" rx="117" ry="31" fill="#fff8e6" />
            <ellipse cx="629" cy="250" rx="101" ry="19" fill="#ec8c2d" strokeWidth="3" />
            <path stroke="#ffdb64" strokeLinecap="round" d="M554 247q15 16 23 0t23 0 23 0 23 0 23 0 23 0M570 258h114" fill="none" />
          </g>
          <text x="627" y="349" textAnchor="middle" fill="#fff6df" fontSize="43" fontWeight="950">3분</text>
        </svg>
        <Actor beat={beat} className={styles.traveler} poses={['hello', 'think', 'shock', 'base']} />
        <svg className={styles.plane} viewBox="0 0 190 108">
          <g stroke="#213855" strokeWidth="4.5" strokeLinejoin="round">
            <path fill="#fff" d="M4 10 185 30 31 67Z" />
            <path fill="#9dbddf" d="M44 56 185 30 53 104Z" />
            <path fill="#fff5d7" d="M59 62 185 30 97 97Z" />
            <path fill="#5f82b0" d="M59 62 53 104 78 80Z" />
            <path fill="#eb5e39" stroke="none" d="M77 70 151 44 87 79Z" />
          </g>
        </svg>
        {beat === 2 && (
          <svg className={styles.splash} viewBox="0 0 300 140" fill="#ffaf30" stroke="#9c5422" strokeWidth="4">
            <path d="M51 93C-3 101 4 55 51 93ZM84 74C-14-17 80-5 84 74ZM205 66C204-8 270-27 205 66ZM239 85C320 2 312 90 239 85Z" />
          </svg>
        )}
        {beat === 3 && <b className={styles.turnaround}>왕복 2초</b>}
      </div>
    </Panel>
  );
}

const businessCards = [
  { brand: '청연 ERP', role: '현장 정산', job: '정산 담당', color: '#116749' },
  { brand: '전국시스템', role: '견적 연결 구상', job: '플랫폼 기획', color: '#9d410d' },
  { brand: '그뚠앱', role: 'PC 위젯', job: '위젯 개발', color: '#5842a5' },
  { brand: '그뚠스토리', role: '웹툰 · 이모티콘', job: '웹툰 작가', color: '#ac335f' },
];

function CardTrick({ beat }: Cut) {
  const captions = [
    '네 분을 한자리에 모셨습니다.',
    '직함은 네 개. 증명사진은 한 장?',
    '“담당자끼리 얘기해 보겠습니다.”',
    '회의 끝! 청연 ERP는 현장 정산, 전국시스템은 견적 연결 구상, 그뚠앱은 PC 위젯, 그뚠스토리는 웹툰과 이모티콘을 맡아요.',
  ];
  return (
    <Panel lines={captions} beat={beat}>
      <div className={styles.cards} data-beat={beat}>
        <svg className={styles.set} viewBox="0 0 800 450">
          <path d="M0 0H800V450H0Z" fill="#addad1" />
          <path d="M82 35H730Q767 35 767 72V378Q767 414 730 414H74Q36 414 36 378V72Q36 35 82 35Z" fill="#1e655f" />
          <rect x="48" y="46" width="707" height="356" rx="21" stroke="#8fd2bc" strokeWidth="3" strokeDasharray="9 6" fill="none" />
          <g fill="none" stroke="#26443f" strokeWidth="6" strokeLinecap="round">
            <path d="M32 49 106 111Q118 125 131 111Q142 98 131 89L89 54Q82 47 74 54Q66 60 74 67L107 95" />
            <path d="M726 357 786 293Q795 281 780 268Q770 261 761 269L722 310Q716 318 725 324T739 321L766 291" />
          </g>
        </svg>
        <div className={styles.deck}>
          {businessCards.map(({ brand, job, color }, index) => (
            <div className={styles.card} key={brand} style={{ '--slot': index, '--ink': color } as CSSProperties}>
              <b>{brand}</b>
              <span className={styles.headshot}>
                <Actor beat={beat} poses={['hello', 'hello', 'think', 'ok']} className={styles.badgePose} />
              </span>
              <strong>{job}</strong>
            </div>
          ))}
        </div>
        <span className={styles.mirror} hidden={beat !== 2}>
          <span className={styles.reflection}>
            <Image unoptimized src="/images/corp/story/emoticons/think.webp" alt="" loading="eager" width={1536} height={384} />
          </span>
        </span>
        {beat === 3 && (
          <div className={styles.minutes}>
            {businessCards.map(({ brand, role, color }) =>
              <span key={brand} style={{ '--ink': color } as CSSProperties}>
                <b>{brand}</b>
                <span>{role}</span>
              </span>
            )}
          </div>
        )}
      </div>
    </Panel>
  );
}

function Encore({ beat }: Cut) {
  const captions = [
    '오늘 공연은 여기까지입니다!',
    '짝짝짝! …짝짝짝! 객석 왼쪽부터 앙코르 요청이 들어옵니다.',
    '객석 조명 켜 주세요. 잠깐, 이분들 전부 출연진인데요?',
    '“관객 여러분, 이제 무대로 돌아오세요.”',
  ];
  const palm = useId();
  return (
    <Panel lines={captions} beat={beat}>
      <div className={styles.house} data-beat={beat}>
        <svg className={styles.set} viewBox="0 0 800 450">
          <defs>
            <path id={palm} fill="#ffca8d" stroke="#542e2d" strokeWidth="3" strokeLinejoin="round"
              d="M0 14Q0 4 7 6L13 35V5Q15-2 21 4L25 31V7Q28 0 33 8L36 31V17Q42 10 45 19L46 48L56 38Q68 32 66 42L54 66L47 72H16L3 54Z" />
          </defs>
          <path fill="#271f43" d="M0 0H800V450H0Z" />
          <path fill="#703840" d="M0 210H800V334H0Z" />
          <path fill="#d69965" d="M0 210H800V259H0Z" />
          <path fill="#ffdfa4" opacity=".35" d="M344 0H456L565 223H235Z" />
          <ellipse cx="400" cy="224" rx="164" ry="24" fill="#fbe6a9" />
          {[0, 1].map(side =>
            <g key={side} transform={side === 1 ? 'translate(800) scale(-1 1)' : undefined}>
              <path fill="#94233d" d="M0 0H250Q220 91 106 147Q148 195 156 244H0Z" />
              <path fill="none" stroke="#c74447" strokeWidth="17" d="M54 -7 25 128 57 243M150-9Q138 73 60 132L114 243" />
              <path fill="#ffdc81" d="M-8 121 105 130 112 150 -8 152Z" />
              <g className={styles.followSpot}>
                <path d="M98 21 129 10 542 446H-5Z" fill="#ffe9a2" opacity=".42" />
                <ellipse cx="259" cy="432" rx="280" ry="49" fill="#ffeeb0" opacity=".5" />
              </g>
            </g>
          )}
          <path fill="#221b32" d="M0 260H800V468H0Z" />
          <g fill="#ffcf79">
            {Array.from({ length: 10 }, (_, i) => <circle key={i} cx={40 + i * 80} cy="260" r="8" />)}
          </g>
        </svg>
        <Actor beat={beat} className={styles.lead} poses={['bow', 'heart', 'shock', 'dance']} />
        <div className={styles.row}>
          {['hello', 'fighting', 'think', 'heart', 'lol', 'hello', 'ok'].map((pose, index) => (
            <span className={styles.seat} key={index} style={{ '--delay': `${index * 93}ms` } as CSSProperties}>
              <span className={styles.spectator}>
                <Image src={`/images/corp/story/emoticons/thumb/${pose}.webp`} unoptimized alt=""
                  width={192} height={192} loading="eager" />
              </span>
              <svg className={styles.clap} viewBox="0 0 120 110">
                <use href={`#${palm}`} className={styles.leftHand} />
                <use href={`#${palm}`} className={styles.rightHand} />
                <path d="M36 13 24 3M59 17V2M84 13 97 4" stroke="#ffda76" strokeWidth="6" strokeLinecap="round" fill="none" />
              </svg>
            </span>
          ))}
        </div>
      </div>
    </Panel>
  );
}

function Proofreader({ beat }: Cut) {
  const captions = [
    '퇴근 직전, 원고를 돌려보낸 분이 있습니다.',
    '용이 돋보기를 고쳐 쓰고 출연진 명단을 확인합니다.',
    '“그날 저도 야근했습니다.”',
    '대표가 조용히 ‘공동 출연’으로 고쳐 줍니다.',
  ];
  return (
    <Panel lines={captions} beat={beat}>
      <div className={styles.proof} data-beat={beat}>
        <svg className={styles.set} viewBox="0 0 800 450">
          <path fill="#a7cfc4" d="M0 0H800V450H0Z" />
          <path fill="#7bb2ac" d="M0 45H800V57H0ZM0 112H800V124H0ZM0 173H800V190H0Z" />
          <g stroke="#664438" strokeWidth="6" strokeLinejoin="round">
            <path fill="#ffe492" d="M75 34H367L407 93V306H75Z" />
            <path fill="#ca8053" d="M-8 248H809V454H-8Z" />
            <path fill="#f2e3ce" d="M-8 388H804V408H-8Z" />
          </g>
          <g fill="#173f45" fontWeight="900">
            <text x="103" y="100" fontSize="42">출연진</text>
            <text x="116" y="152" fontSize="32">주연　그뚠이</text>
          </g>
        </svg>
        <Actor beat={beat} className={styles.author} poses={['coffee', 'work', 'shock', 'bow']} />
        <span className={styles.dragon}>
          <Image unoptimized src="/images/corp/ceo-show/cast/dragon-idle.webp" loading="eager" width={1536} height={384} alt="" />
          <svg className={styles.glasses} viewBox="0 0 384 384">
            <g stroke="#2a2836" strokeWidth="6" strokeLinejoin="round" fill="#c3ecfe70">
              <path d="M158 138 212 125M118 138Q124 132 129 138" fill="none" />
              <ellipse cx="102" cy="141" rx="15" ry="21" />
              <circle cx="145" cy="140" r="22" />
            </g>
            <path d="M95 142 101 131M139 143 147 128M147 145 151 137" fill="none" stroke="#fffc" strokeWidth="4" strokeLinecap="round" />
          </svg>
        </span>
        <span className={styles.script}>
          <b>용</b>
          <strong>단역</strong>
          {beat === 2 && (
            <svg className={styles.correction} viewBox="0 0 245 119">
              <path d="M6 39 40 86 68 20M94 78 214 29M98 92 219 44" fill="none" stroke="#bb2d20" strokeWidth="9" strokeLinecap="round" strokeLinejoin="round" pathLength="1" />
            </svg>
          )}
          {beat === 3 && <em>공동 출연</em>}
        </span>
        <svg className={styles.redPen} viewBox="0 0 230 54">
          <g stroke="#502e29" strokeWidth="5" strokeLinejoin="round">
            <path fill="#de4538" d="M47 8H214Q225 8 225 23V34Q225 45 214 45H47Z" />
            <path fill="#f7d593" d="M5 27 46 8 59 19 47 29 61 37 46 45Z" />
            <path fill="#a72a26" d="M5 27 24 20V34Z" />
            <path fill="#faaf96" d="M187 8H209V45H187Z" />
          </g>
          <path d="M63 17H180" stroke="#fc967a" strokeWidth="6" />
        </svg>
      </div>
    </Panel>
  );
}

function Reservation({ beat }: Cut) {
  const chairs = useId();
  const cables = useId();
  const captions = [
    '101명 예약하셨죠? 수저도 101벌…',
    '잠깐만요! 이쪽 백 분은 충전 케이블 하나씩.',
    '탁. 젓가락은 사장님 앞에 딱 한 벌.',
    '“단체 예약 맞습니다. 콘센트 쪽으로요.”',
  ];
  return (
    <Panel lines={captions} beat={beat}>
      <div className={styles.banquet} data-beat={beat}>
        <svg className={styles.set} viewBox="0 0 800 450">
          <defs>
            <pattern id={chairs} width="38" height="42" patternUnits="userSpaceOnUse">
              <rect x="5" y="2" width="28" height="24" rx="8" fill="#c05239" stroke="#603426" strokeWidth="2.5" />
              <path fill="none" stroke="#ffb479" strokeWidth="3" d="M11 8H27" />
              <rect x="1" y="17" width="36" height="23" rx="3" fill="#fff7de" stroke="#603426" strokeWidth="2" />
              <circle cx="19" cy="27" r="7" fill="#f3d7a8" />
            </pattern>
            <pattern id={cables} width="38" height="42" patternUnits="userSpaceOnUse">
              <path d="M10 37C4 22 29 34 27 20Q26 15 20 15" fill="none" stroke="#20565f" strokeWidth="4" />
              <rect x="9" y="10" width="13" height="12" rx="3" fill="#39797a" stroke="#173650" strokeWidth="2" />
              <rect x="6" y="12" width="6" height="7" fill="#dbfff0" stroke="#173650" strokeWidth="1.8" />
              <circle cx="10" cy="36" r="4" fill="#81df9c" stroke="#20565f" strokeWidth="2" />
            </pattern>
          </defs>
          <path fill="#e6b878" d="M0 0H800V450H0Z" />
          <path fill="#f5cd8d" d="M0 0H800V241H0Z" />
          <g transform="translate(20 14)">
            {/* Five rows of twenty. Only the five reveal masks animate. */}
            <rect width="760" height="210" fill={`url(#${chairs})`} />
            {[0, 1, 2, 3, 4].map(row => (
              <rect className={styles.cables} key={row} y={row * 42} width="760" height="42"
                style={{ animationDelay: `${row * 145}ms` }} fill={`url(#${cables})`} />
            ))}
          </g>
          <path d="M0 254H800" stroke="#af6438" strokeWidth="8" />
          <g fill="#fff3ca" stroke="#733f2b" strokeWidth="6">
            <rect x="30" y="293" width="254" height="124" rx="19" />
            <path d="M690 434H315L343 297H663Z" />
            <ellipse cx="443" cy="357" rx="73" ry="48" fill="#d37a53" />
            <ellipse cx="443" cy="357" rx="62" ry="40" fill="#fff1cb" />
          </g>
          <path d="M406 357q38-25 74 0q-38 26-74 0Z" fill="#f4bc68" />
        </svg>
        <b className={styles.counter}>{beat === 0 ? '101인석' : '충전 100석'}</b>
        <Actor beat={beat} className={styles.diner} poses={['hello', 'think', 'shock', 'eat']} />
        {beat === 2 && (
          <svg className={styles.sticks} viewBox="0 0 131 154" stroke="#6b3428" strokeWidth="4" strokeLinejoin="round">
            {[0, 32].map(x =>
              <g key={x} transform={`translate(${x} 0)`}>
                <path className={styles.chopstick} d="M61 7H78L33 144H25Z" fill="#f99f4e" />
              </g>
            )}
            <path d="M12 109H83" strokeLinecap="round" />
          </svg>
        )}
      </div>
    </Panel>
  );
}

function AfterHours({ beat }: Cut) {
  const screens = useId();
  const smiles = useId();
  const captions = [
    '불은 다 껐는데… 책상 밑에서 작은 불빛이 반짝.',
    '리모컨을 누르자 모니터 100대가 동시에 렌즈를 바라봅니다.',
    '찰칵. 사진 끝에 줄무늬 하나가 걸렸어요.',
    '“다들 누굴 보고 웃는 거지?”',
  ];
  return (
    <Panel lines={captions} beat={beat}>
      <div className={styles.night} data-beat={beat}>
        <svg className={styles.set} viewBox="0 0 800 450">
          <defs>
            <pattern id={screens} width="44" height="34" patternUnits="userSpaceOnUse">
              <path d="M20 22V30H14V32H32V30H26V22" fill="#9baccd" />
              <path d="M9 3H39L33 25H3Z" fill="#2e4264" stroke="#89a1bd" strokeWidth="2.5" />
              <path d="M9 15H15M23 15H28" stroke="#95c0cd" strokeWidth="2.5" />
            </pattern>
            <pattern id={smiles} width="44" height="34" patternUnits="userSpaceOnUse">
              <path d="M20 22V30H14V32H32V30H26V22" fill="#a2cfdc" />
              <rect x="5" y="2" width="36" height="24" rx="5" fill="#9be2d5" stroke="#f2fff1" strokeWidth="2.5" />
              <path d="M10 13Q12 6 17 13M26 13Q29 6 33 13M17 16Q22 23 27 16" stroke="#144264" fill="none" strokeWidth="2.8" />
            </pattern>
          </defs>
          <path d="M0 0H800V450H0Z" fill="#172442" />
          <g fill="#2f4063" stroke="#526b96" strokeWidth="4">
            <rect x="533" y="56" width="195" height="196" rx="7" />
            <path d="M630 55V246M530 161H730" />
          </g>
          <path d="M578 83A35 35 0 1 0 611 123Q566 138 578 83Z" fill="#ffda76" />
          <g stroke="#e4f1fa" strokeWidth="3">
            <path d="M674 84V102M665 93H683M698 116V130M691 123H705" />
          </g>
          <g transform="translate(44 50)">
            <rect width="440" height="340" fill={`url(#${screens})`} />
            {beat >= 1 && <rect className={styles.smiles} width="440" height="340" fill={`url(#${smiles})`} />}
          </g>
          <path d="M511 337H800V450H496Z" fill="#3f5473" />
          <g transform="translate(625 350) rotate(8 57 34)" stroke="#0c1c32" strokeWidth="5">
            <rect width="115" height="58" rx="15" fill="#9caec6" />
            <circle className={styles.indicator} cx="29" cy="30" r="17" fill="#e55641" />
            <circle cx="73" cy="29" r="6" fill="#243550" />
            <circle cx="93" cy="29" r="6" fill="#243550" />
          </g>
          <path d="M593 348Q573 367 587 389M563 322Q513 370 557 410" fill="none" stroke="#ffda76" strokeWidth="8" strokeLinecap="round" className={styles.signal} />
        </svg>
        <Actor beat={beat} className={styles.witness} poses={['work', 'shock', 'think', 'base']} />
        {beat >= 2 && (
          <>
            <span className={styles.tail}><Cat pose="tail" /></span>
            <span className={styles.photo} />
          </>
        )}
      </div>
    </Panel>
  );
}

export default function StudioShorts({ id, beat }: SceneProps) {
  switch (id) {
    case '02A': return <Flight beat={beat} />;
    case '02B': return <CardTrick beat={beat} />;
    case '03A': return <Encore beat={beat} />;
    case '03B': return <Proofreader beat={beat} />;
    case '04A': return <Reservation beat={beat} />;
    case '04B': return <AfterHours beat={beat} />;
    default: return null;
  }
}
