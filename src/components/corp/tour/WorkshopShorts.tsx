import { Panel, type SceneProps } from './Stage';
import styles from './WorkshopShorts.module.css';

type Beat = SceneProps['beat'];

// Load the small cast for this scene together. Reusing one SVG image per pose
// keeps a fast cut from flashing the previous face while the next URL decodes.
const cast: Partial<Record<SceneProps['id'], string[]>> = {
  '05A': ['hello', 'ok'],
  '05B': ['coffee', 'ok', 'angry', 'shock', 'base'],
  '10A': ['bow', 'shock', 'angry', 'base'],
  '10B': ['hello', 'think', 'ok', 'shock', 'base', 'coffee'],
  '11A': ['base', 'shock', 'think'],
};

function Portrait({ pose }: { pose: string }) {
  // A dropped phone and a crumpled tissue belong to the original stickers.
  // Crop those two props only, preserving the hands for this shot's tools.
  const clip = pose === 'shock' ? 'url(#workshop-no-phone)' : pose === 'angry' ? 'url(#workshop-no-tissue)' : undefined;
  return <image id={`workshop-${pose}`} href={`/images/corp/story/emoticons/thumb/${pose}.webp`} clipPath={clip} width="192" height="192" />;
}

function Actor({ pose, x, y, size }: { pose: string; x: number; y: number; size: number }) {
  return <use href={`#workshop-${pose}`} transform={`translate(${x} ${y}) scale(${size / 192})`} />;
}

function Flash({ x, y, rotation = 0 }: { x: number; y: number; rotation?: number }) {
  return (
    <g transform={`translate(${x} ${y}) rotate(${rotation})`}>
      <path d="M-11 6l-21-24m35 14L0-36M16 4l19-18" fill="none" stroke="#633b2e" strokeWidth="10" />
      <path d="M-11 6l-21-24m35 14L0-36M16 4l19-18" fill="none" stroke="#ffe578" strokeWidth="5" />
    </g>
  );
}

function Barcode() {
  return (
    <g stroke="#273547">
      <path d="M104 165v34m8-34v34m14-34v34m7-34v34m17-34v34m6-34v34m17-34v34m24-34v34" strokeWidth="4" />
      <path d="M143 165v34m21-34v34m18-34v34" strokeWidth="6" />
      <path d="M119 165v34m71-34v34m14-34v34" strokeWidth="2" />
    </g>
  );
}

function Parcel({ beat, detail }: SceneProps) {
  const open = beat >= 2;
  const words = detail || '불편한 일부터 함께 살펴봐요.';
  const split = words.lastIndexOf(' ', Math.min(words.length - 1, Math.ceil(words.length * .53) + 2));
  const invoiceSize = Math.min(15.5, 204 / Math.max(split, words.length - split - 1));
  return (
    <>
      <path fill="#264260" d="M0 0h480v270H0z" />
      <path fill="#416789" d="M10 10h460v151H10z" />
      {[0, 1, 2, 3, 4].map((i) => (
        <g key={i} transform={`translate(${22 + i * 89} 20)`}>
          <path d="M0 0h78v43H0z" fill="#9ad1dc" />
          <path d="M-2 21h83M39 0v43" stroke="#547d94" strokeWidth="5" />
          <path d="M14 16l10-12m-5 34L30 25m29-9L69 4" stroke="#ecffef" strokeWidth="4" />
        </g>
      ))}
      <path d="M26 68v123m428-123v123" stroke="#1a3046" strokeWidth="10" />
      <path d="M0 151h480v13H0z" fill="#e3a045" />
      <path d="M0 160l14-14m0 14 14-14m0 14 14-14m386 14 14-14m0 14 14-14m0 14 14-14" stroke="#203754" strokeWidth="6" />
      <g stroke="#1b303f" strokeWidth="4">
        <path d="M0 222h480v48H0Z" fill="#708aa5" />
        {Array.from({ length: 12 }, (_, i) => (
          <g transform={`translate(${20 + i * 40} 245)`} key={i}>
            <circle r="14" fill="#d2dce1" />
            <path className={styles.roller} d="M0-7V7" />
          </g>
        ))}
      </g>
      <g className={styles.shipment}>
        <g className={styles.parcelBody}>
          <path d="M65 121l21-32h294l32 32-38 84H105Z" fill="#8c5431" stroke="#542f28" strokeWidth="4" />
          {open && (
            <g clipPath="url(#workshop-box-opening)">
              <g className={styles.cashier}>
                <Actor x={177} y={-3} size={225} pose={beat === 2 ? 'hello' : 'ok'} />
              </g>
            </g>
          )}
          <g stroke="#673c27" strokeWidth="4">
            <path d="M65 121h306v105H65Z" fill="#f6bd71" />
            <path d="M371 121h41v95l-41 10z" fill="#d78d45" />
            <path d="M240 121h31v105h-31z" stroke="none" fill="#ffdc96" />
            <path d="M305 194v-30m-10 12 10-12 10 12m22 18v-30m-10 12 10-12 10 12m-57 29h63" stroke="#b74936" strokeWidth="5" fill="none" />
            <path className={open ? styles.flapLeft : undefined} d="M65 121l21-32h145l-16 32z" fill="#ffe6a9" />
            <path className={open ? styles.flapRight : undefined} d="M215 121l16-32h149l32 32z" fill="#ffdb8e" />
          </g>
        </g>
        {beat === 0 && (
          <g className={styles.looseLabel}>
            <path d="M91 139h129v54l-22 18H91z" fill="#fffcf0" stroke="#99502e" strokeWidth="3" />
            <Barcode />
            <path d="M105 154h36m8 0h12" stroke="#ce6346" strokeWidth="7" />
            <path d="M220 193h-22v18z" fill="#ffa946" stroke="#99502e" strokeWidth="3" />
          </g>
        )}
        {(beat === 1 || beat === 2) && (
          <g className={styles.unfold}>
            <path d="M119 104l35 22 33-22" stroke="#fd7050" strokeWidth="10" fill="none" />
            <rect x="83" y="116" width="143" height="102" rx="9" fill="#fffbed" stroke="#4d3d38" strokeWidth="4" />
            <rect x="134" y="111" width="42" height="13" rx="5" fill="#79959f" stroke="#485465" strokeWidth="3" />
            <text x="155" y="153" textAnchor="middle" fill="#29384a" fontWeight="950" fontSize="22">대표이사</text>
            <Barcode />
          </g>
        )}
        {beat === 3 && (
          <g className={styles.reverseLabel}>
            <path d="M18 106h235v101l-22 18H18z" fill="#fffae8" stroke="#614135" strokeWidth="4" />
            <path d="M231 225v-18h22" fill="#e99e51" stroke="#6e4029" strokeWidth="3" />
            <text x="36" y="139" fontSize="21" fontWeight="950" fill="#b84631">시연 범위</text>
            <path d="M35 149h199" stroke="#c89055" strokeWidth="2" strokeDasharray="4 5" />
            <text fontSize={invoiceSize} fontWeight="850" fill="#273447">
              <tspan x="33" y="175">{words.slice(0, split)}</tspan>
              <tspan x="33" y="198">{words.slice(split + 1)}</tspan>
            </text>
          </g>
        )}
      </g>
      {beat === 1 && (
        <g className={styles.knock}>
          <Flash x={302} y={77} rotation={13} />
          <text x="228" y="73" fontSize="32" fontWeight="950" fill="#fff1af" stroke="#4b372d" strokeWidth="6" paintOrder="stroke">똑!</text>
        </g>
      )}
    </>
  );
}

function Carton({ x, y, size }: { x: number; y: number; size: number }) {
  return (
    <g transform={`translate(${x} ${y}) scale(${size / 100})`}>
      <g className={styles.box} stroke="#674129" strokeWidth="3.5">
        <path d="M5 7h69v62H5Z" fill="#ffda8f" />
        <path d="M74 7l19-8v57l-19 13Z" fill="#dc9348" />
        <path d="M5 7l18-9h70L74 7Z" fill="#ffedb0" />
        <path d="M33 8h16v27l-5-4-5 3-6-3z" fill="#f3955d" stroke="none" />
        <path d="M12 44h15v15H12z" fill="#fff9ed" strokeWidth="2" />
        <path d="M53 58h14m-7-5V41m-6 6 6-6 6 6" fill="none" stroke="#957345" />
      </g>
    </g>
  );
}

function Cleanup({ beat }: { beat: Beat }) {
  return (
    <>
      <path fill="#f7daa5" d="M0 0h480v270H0z" />
      <path d="M0 139h480v131H0z" fill="#d69963" />
      <g fill="none" stroke="#ba7650" strokeWidth="2">
        <path d="M0 168h480M0 210h480M0 257h480M77 169L48 209m49-69-20 29m188 0 1 41m-6 0-3 49m129-49 38 48M38 211l-33 47m420-118 42 27" />
        <path d="M0 136h480" strokeWidth="10" />
      </g>
      <g stroke="#7f5339" strokeWidth="3">
        <rect x="25" y="20" width="109" height="80" rx="8" fill="#65a7a0" />
        <path d="M21 114h119" strokeWidth="8" />
        <path d="M40 39h33m-33 19h34m-34 19h31m18-38 6 6 17-15m-23 27 6 6 17-15m-23 27 6 6 17-15" stroke="#fffbdc" fill="none" strokeWidth="5" />
        <circle cx="397" cy="59" r="39" fill="#fff9dd" strokeWidth="6" />
        <path d="M397 32v25l22 13" fill="none" strokeWidth="6" />
      </g>
      <ellipse cx="241" cy="211" rx="70" ry="12" fill="#724128" opacity=".35" />
      <g className={styles.owner}>
        <Actor x={141} y={27} size={194} pose={['coffee','ok','shock','base'][beat]} />
      </g>
      {beat <= 1 && (
        <>
          <g className={styles.papers}>
            {[0, 1, 2, 3].map((i) => (
              <g transform={`translate(${38 + i * 35} ${194 + i % 2 * 18}) rotate(${i % 2 ? -19 : 13} 32 15)`} key={i}>
                <path d="M0 0h60l6 36H4z" fill="#fffcee" stroke="#92643b" strokeWidth="2.5" />
                <path d="M11 10h23m-22 8h34m-32 8h20" stroke="#7d91a5" strokeWidth="3" />
              </g>
            ))}
          </g>
          <g className={styles.cables} stroke="#304562">
            <path d="M305 244c96 9 74-79 8-40-69 42 90 43 96 20s-132-18-48 13q45 14 70-39" fill="none" strokeWidth="7" />
            <path d="M419 202l10-20 16 8-10 20Z" fill="#fff8db" strokeWidth="4" />
            <path d="M433 183l3-9m5 13 4-9" strokeWidth="4" />
          </g>
        </>
      )}
      {beat === 1 && [false, true].map((right) => (
        <g key={String(right)} transform={right ? 'translate(480 0) scale(-1 1)' : undefined}>
          <g className={right ? styles.runnerRight : styles.runnerLeft}>
            <path d="M223 136h92m-71 25h99m-68 24h28" stroke="#fff7cd" strokeWidth="6" />
            <g className={styles.sweep} stroke="#63452d" strokeWidth="4">
              <path d="M163 144L77 226" strokeWidth="11" />
              <path d="M163 144L77 226" stroke="#ffb969" strokeWidth="5" />
              <path d="M65 207l34 13-2 34H27z" fill="#ffe183" />
              <path d="M64 208l34 11" stroke="#c74839" strokeWidth="12" />
              <path d="M50 252l16-24m-1 24 10-22m6 22 4-20" strokeWidth="3" />
            </g>
            <Actor pose="angry" x={93} y={38} size={205} />
          </g>
        </g>
      ))}
      {beat >= 2 && [
        [0, 184, 98], [86, 189, 91], [314, 188, 88], [390, 177, 106],
        [7, 122, 95], [348, 116, 102], [81, 136, 82], [55, 78, 88],
        [318, 61, 84], [393, 57, 92], [22, 34, 74], [0, 221, 86],
      ].map(([x, y, size], i) => (
        <g key={i} className={styles.drop} data-row={Math.floor(i / 4)}><Carton x={x} y={y} size={size} /></g>
      ))}
      {beat === 3 && <g className={styles.crown}><Carton x={211} y={2} size={55} /></g>}
    </>
  );
}

function Lint({ beat }: { beat: Beat }) {
  const raised = beat === 1 || beat === 2;
  return (
    <>
      <path fill="#d6f1e7" d="M0 0h480v270H0z" />
      <path d="M0 0h480v127H0z" fill="#a0cdba" />
      <path d="M0 107L203 0h110L49 140H0zM377 0h88L219 130h-87z" fill="#e0f2c2" opacity=".6" />
      <path d="M0 126h480" stroke="#679387" strokeWidth="8" />
      <g transform="translate(400 20) rotate(-7)">
        <path d="M0 0h67v56H0z" stroke="#47857b" strokeWidth="3" fill="#fffde8" />
        <path d="M10 21h47m-47 9h28m-28 9h38" stroke="#b9ccbd" strokeWidth="5" />
        <circle cx="36" cy="3" r="6" fill="#e78657" />
      </g>
      <ellipse cx="359" cy="241" rx="100" ry="12" fill="#79af9c" opacity=".55" />
      <g stroke="#203d48" strokeWidth="5">
        <path d="M166 174v84m0-17-73 24m73-24 73 24" fill="none" strokeWidth="16" />
        <rect x="48" y="14" width="235" height="169" rx="39" fill="#3f988d" />
        <rect x="64" y="29" width="202" height="119" rx="26" fill="#74c9b4" strokeWidth="3" />
        <path d="M80 57q6-14 22-14h126q15 0 21 12M82 108q9 19 31 20h106q22-2 30-17" fill="none" stroke="#499789" strokeDasharray="5 7" strokeWidth="3" />
        <circle cx="122" cy="87" r="6" fill="#388779" strokeWidth="2" />
        <circle cx="209" cy="87" r="6" fill="#388779" strokeWidth="2" />
        <path d="M36 161H16v-37h29m241 37h23v-37h-22" fill="none" strokeWidth="11" />
        <rect x="8" y="112" width="37" height="14" rx="6" fill="#569894" />
        <rect x="286" y="112" width="37" height="14" rx="6" fill="#569894" />
      </g>
      <g className={styles.cushion}>
        <path d="M31 147Q163 161 298 147q40 8 24 58-6 16-30 16H38q-23 0-30-16-12-51 23-58Z" fill="#47ab9a" stroke="#203d48" strokeWidth="5" />
        <path d="M10 178q149 30 313 0" stroke="#2b7e78" strokeWidth="3" strokeDasharray="5 6" fill="none" />
        <ellipse cx="164" cy="164" rx="74" ry="15" fill="#398f85" />
        <path d="M96 161q18 18 72 14t64-13" stroke="#39776e" strokeWidth="4" fill="none" />
        <path d="M65 159l20 1m-16 13 15-6m169-3 14-6m-16 12 12 4" stroke="#8fcdbc" strokeWidth="4" />
      </g>
      {beat === 0 && <path className={styles.whisker} d="M157 160q22 12 28-9t9-2" stroke="#fff4cb" strokeWidth="4" fill="none" />}
      {raised && (
        <g className={styles.strays}>
          <g className={styles.strap}>
            <path d="M151 165c-108-25-6-142 59-66 40 42-12 80-60 66" fill="none" stroke="#243442" strokeWidth="19" />
            <path d="M151 165c-108-25-6-142 59-66 40 42-12 80-60 66" fill="none" stroke="#ffc751" strokeWidth="5" strokeDasharray="5 7" />
            <g transform="rotate(38 214 109)">
              <rect x="195" y="94" width="40" height="33" rx="6" fill="#fee2a8" stroke="#243442" strokeWidth="4" />
              <path d="M202 104h26v13h-26z" fill="#243442" />
              <circle cx="214" cy="110" r="11" fill="#91c7d3" stroke="#243442" strokeWidth="3" />
              <circle cx="218" cy="106" r="3" fill="#fff" />
            </g>
          </g>
          <g className={styles.fur} stroke="#956047" strokeWidth="3">
            <path d="M121 156q-35-19-2-26c-9-29 18-23 25-9 3-22 33-17 31 4 27-19 37 9 15 16 29 26-25 42-34 26-16 16-45 2-35-11Z" fill="#ffdea1" />
            <path d="M134 138q18-20 24 1t19 5m-41 5q5 12 16 1m10-30q-2 10 9 6M121 141q-9-20-29-26m71 6q-19-36 6-45" fill="none" />
            <path d="M119 138l19-11m31 25 20-6" stroke="#fff9de" strokeWidth="4" />
          </g>
        </g>
      )}
      {beat === 2 && (
        <g className={styles.lintBrush}>
          <path d="M121 159h-14l4-56h134" fill="none" stroke="#324e61" strokeWidth="8" />
          <rect x="117" y="135" width="99" height="48" rx="13" fill="#fffef0" stroke="#234154" strokeWidth="4" />
          <ellipse cx="213" cy="159" rx="10" ry="22" stroke="#234154" fill="#c6dede" strokeWidth="4" />
          <g className={styles.lintSeam}>
            <path d="M135 143l21 32m16-32 20 31" stroke="#99bfb8" strokeWidth="3" />
            <path d="M156 159q6-13 18-4t12-4" stroke="#ab704b" strokeWidth="4" fill="none" />
          </g>
          <path d="M107 149l-18-5m20 17-25 3m23 11-8 7" stroke="#fffde5" strokeWidth="5" />
        </g>
      )}
      <g className={styles.janitor}>
        {beat === 2 && (
          <>
            <path d="M174 103h60l19 14" fill="none" stroke="#324e61" strokeWidth="12" />
            <path d="M236 106l69 52" stroke="#713d33" strokeWidth="24" />
            <path d="M236 106l69 52" stroke="#ff9260" strokeWidth="17" />
          </>
        )}
        <g transform={beat === 0 ? 'translate(722 0) scale(-1 1)' : undefined}>
          <Actor pose={['bow', 'shock', 'angry', 'base'][beat]} size={beat === 2 ? 251 : 223} x={beat === 2 ? 237 : 250} y={beat === 2 ? -5 : 26} />
        </g>
      </g>
      {beat === 3 && (
        <>
          <g className={styles.lastHair}>
            <path d="M132 166q-7-24 21-10t33-6" stroke="#854431" strokeWidth="7" fill="none" />
            <path d="M132 166q-7-24 21-10t33-6" stroke="#ffef9f" strokeWidth="3" fill="none" />
          </g>
          <g className={styles.cueHair}><Flash x={164} y={128} rotation={9} /></g>
        </>
      )}
    </>
  );
}

function Mirror({ beat }: { beat: Beat }) {
  return (
    <>
      <path d="M0 0h480v270H0Z" fill="#a64c51" />
      {Array.from({ length: 7 }, (_, i) => (
        <path d="M0-10Q-15 65 4 214" stroke={i % 2 ? '#bf5c57' : '#813e48'} strokeWidth="23" fill="none" key={i} transform={`translate(${i * 46} 0)`} />
      ))}
      <path d="M0 17q38 40 82 3 63 48 120 3 43 21 82 7V0H0Z" fill="#813740" stroke="#edaa57" strokeWidth="5" />
      <path d="M255 227V93C255-14 465-25 465 93v134Z" fill="#d4874e" stroke="#533438" strokeWidth="6" />
      <path d="M276 220V94c1-86 167-91 167 0v126Z" fill="#bfdfdb" stroke="#704841" strokeWidth="4" />
      <path d="M280 114L356 32q20-1 34 6L280 151Zm0 68L415 50l8 7L280 201Z" fill="#eef5e5" opacity=".6" />
      {[260, 460].map((x) => (
        <g fill="#ffed9a" stroke="#7c4c36" strokeWidth="2" key={x}>
          {[91, 126, 161, 196].map(y => <circle key={y} cx={x} cy={y} r="8" className={styles.bulb} />)}
        </g>
      ))}
      <path d="M279 53Q353-31 442 51" stroke="#fff0a2" strokeDasharray="1 30" strokeWidth="13" fill="none" />
      <g className={styles.host}>
        <Actor x={0} y={20} size={226} pose={['hello','think','shock','base'][beat]} />
      </g>
      <g transform="translate(720 0) scale(-1 1)">
        <g className={styles.reflection}>
          <Actor x={266} y={41} size={190} pose={['hello','think','ok','coffee'][beat]} />
        </g>
      </g>
      <path d="M0 212h480v58H0z" fill="#e6af72" />
      <path d="M0 211h480M0 262h480" stroke="#553731" strokeWidth="5" />
      <g stroke="#604032" strokeWidth="3" fill="#fff4d1">
        <path d="M44 217h116l-6 32H38zM160 217l9 32h-15z" />
        <path d="M316 217h110l7 32H323zM316 217l-8 32h15Z" />
      </g>
      <g fontWeight="950" fill="#53343b" fontSize="20" textAnchor="middle">
        <text x="101" y="240">면접관</text>
        <text x="373" y="240">지원자</text>
      </g>
      <path d="M206 239q-4-13 24-13t29 13Z" fill="#33444f" stroke="#352c32" strokeWidth="4" />
      <g className={styles.mic}>
        <path d="M231 227q-1-38 0-82" stroke="#263544" strokeWidth="8" />
        <rect x="214" y="102" width="34" height="54" rx="16" fill="#839fa8" stroke="#352c32" strokeWidth="4" />
        <path d="M225 114h12m-15 9h18m-14 9h10" stroke="#304358" strokeWidth="4" />
        <circle cx="231" cy="144" r="4" fill="#ff7554" />
      </g>
      {beat === 1 && <text className={styles.question} x="210" y="84" fill="#fff3a5" stroke="#652c34" strokeWidth="8" paintOrder="stroke" fontSize="53" fontWeight="950">?</text>}
      {beat === 2 && (
        <g className={styles.answer}>
          <Flash x={237} y={70} />
          <path d="M324 119l36 41 34-40" stroke="#d37548" strokeWidth="6" fill="none" />
          <rect x="321" y="147" width="78" height="31" fill="#ffda76" stroke="#78432e" strokeWidth="3" rx="6" />
          <text x="360" y="170" fontSize="20" fontWeight="900" fill="#793b2e" textAnchor="middle">대표</text>
        </g>
      )}
    </>
  );
}

function Suit({ beat }: { beat: Beat }) {
  // The cardstock suit and articulated hands are independent of the portrait.
  const face = [
    ['base', '69 9 56 72'], ['shock', '68 0 58 66'], ['base', '69 9 56 72'], ['think', '71 5 53 65'],
  ][beat];
  return (
    <>
      <path d="M0 0h480v270H0Z" fill="#49768d" />
      <path d="M0 28h480M0 67h480M0 106h480M0 145h480M0 184h480M0 223h480M29 0v270m42 0V0m42 0v270m250 0V0m42 0v270m42 0V0" stroke="#59889c" strokeWidth="2" />
      <g transform="rotate(-8 60 95)" strokeWidth="3">
        <path d="M-22 46h150v103H-22Z" fill="#f5c579" stroke="#805334" />
        <path d="M-11 60l58 44 54-44m-54 44-51 38" fill="none" stroke="#a1683d" />
        <circle cx="45" cy="103" r="12" fill="#df6246" stroke="#773e32" />
      </g>
      <g transform="translate(400 177) rotate(15)">
        <path d="M-20 4h121v100H-20Z" fill="#f9df93" stroke="#805334" strokeWidth="4" />
        <path d="M-4 30h76m-76 12h62m-62 12h37" stroke="#c49965" strokeWidth="4" />
        <path d="M14 18l2-28c1-14 19-12 18 2l-3 33q-4 10-10 2l2-32" stroke="#4a5863" fill="none" strokeWidth="4" />
      </g>
      <g className={styles.cutout}>
        <path d="M92 12h299v262H92z" fill="#264d61" opacity=".6" />
        <path d="M84 4h297v274H84Z" stroke="#5d4439" strokeWidth="4" fill="#fff7dc" />
        <path d="M96 16h273v245H96Z" fill="#f5c789" />
        <path d="M100 132l267-87v31l-267 90zm2-44 174-70h43L102 108z" fill="#ffe7b4" />
        <path d="M94 8l44-10 9 22-44 14z" fill="#ffe88d" opacity=".76" />
        <path d="M323 0l48 3 3 24-49-9Z" fill="#9cd3c1" opacity=".87" />
        <g className={styles.shoulders}>
          <path d="M123 259l5-59q4-21 27-29l47-17 64-1 46 17q22 8 26 29l7 60z" fill="#335b7c" stroke="#25364d" strokeWidth="4" />
          <path d="M170 170l30-14 69-3 31 17-64 89Z" fill="#fffdf4" stroke="#223c53" strokeWidth="4" />
          <path d="M201 156l-29 12-10 25 22 1-13 19 56 46zM269 153l28 13 9 26-20 2 13 19-57 46z" fill="#497999" stroke="#293e54" strokeWidth="4" />
          <path d="M194 134v27l41 18 41-18v-27z" fill="#db9766" stroke="#694230" strokeWidth="4" />
          <g className={styles.face}>
            <g clipPath="url(#workshop-portrait)">
              <svg x="169" y="18" width="132" height="147" viewBox={face[1]} preserveAspectRatio="xMidYMid slice" overflow="hidden">
                <Actor pose={face[0]} x={0} y={0} size={192} />
              </svg>
            </g>
          </g>
          <path d="M196 153l39 22-24 19-26-35ZM275 153l-40 22 23 19 26-35Z" stroke="#425867" strokeWidth="3" fill="#fffdf3" />
          <g className={styles.necktie}>
            <path d="M232 183l-16 56 19 18 19-18-16-56z" fill="#eb6346" stroke="#6e3529" strokeWidth="4" />
            <path d="M224 219l23-8m-27 26 31-13" stroke="#ffce73" strokeWidth="6" />
            <path d="M220 177l15-9 15 9-6 17h-18Z" fill="#e6503a" stroke="#6e3529" strokeWidth="4" />
          </g>
          {beat < 3 && [false, true].map((right) => (
            <g key={String(right)} transform={right ? 'translate(470 0) scale(-1 1)' : undefined}>
              <g className={styles.fist} stroke="#754335" strokeWidth="3">
                <path d="M104 259q-3-18 20-24l51-21 14 33-20 12Z" fill="#456f90" stroke="#253749" />
                <path d="M162 220l17-8 14 35-16 8z" fill="#fff8ee" stroke="#33445a" />
                <path d="M182 218q-4-16 9-17l10-5c7-13 20-13 18-2-1 3-10 7-8 7 16-3 20 7 13 12 7 8 0 16-7 16-3 8-14 13-24 10Z" fill="#ffc486" />
                <path d="M224 213l-13 3m6 13-6-2" fill="none" />
              </g>
            </g>
          ))}
        </g>
        {beat === 1 && (
          <g className={styles.sweat}>
            <path d="M317 47q22 40 5 43t-5-43Z" fill="#73cfe4" stroke="#315976" strokeWidth="3" />
            <path d="M317 70l2 10" stroke="#fff" strokeWidth="4" />
          </g>
        )}
        {beat === 2 && (
          <g className={styles.exhale}>
            <path d="M236 121c54 10 62-32 110-20 33-25 84-17 79 11 35 8 26 42-7 44-36 38-78 19-86 2-28 7-53-17-96-37Z" fill="#f6ffff" stroke="#6ba1b1" strokeWidth="3" />
            <path d="M296 123h58q21 0 14-11m-34 25h52q17 0 15 9" stroke="#95c6cb" fill="none" strokeWidth="5" />
          </g>
        )}
        {beat === 3 && <g className={styles.laugh}><Flash x={324} y={76} rotation={47} /></g>}
      </g>
    </>
  );
}

function Plane() {
  return (
    <g stroke="#344665" strokeWidth="3">
      <path d="M-104-30L0 0l-87 13 12-17z" fill="#fffef5" />
      <path d="M-75-4L0 0l-64 29z" fill="#90c6d7" />
      <path d="M-64 29l19-25 45-4z" fill="#6493b7" />
      <path d="M-75-4L0 0l-98 18z" fill="#ffeecf" />
      <path d="M-88-9l34 6" stroke="#ffa165" strokeWidth="3" />
    </g>
  );
}

function Airmail({ beat }: { beat: Beat }) {
  return (
    <>
      <path d="M0 0h480v270H0Z" fill="#bbdce2" />
      <path d="M15 14h291v162H15z" stroke="#45708a" strokeWidth="5" fill="#89c8e2" />
      <g className={styles.cloud}>
        <path d="M48 97q-28-24 17-28c-3-31 52-38 55-5q34-9 35 19c18 3 12 18-8 16Z" fill="#fffcec" />
        <path d="M170 64q-8-13 11-17c4-24 39-24 48-2q25-9 25 14Z" fill="#e2f4ec" />
      </g>
      <path d="M16 135l20 8v-17h36v-18h21v34h19v-24h38v20h22v-25h23V93h35v30h43v-20h32v55H16Z" fill="#649bb5" />
      <path d="M15 157h292M104 14v143m100-143v143" stroke="#427693" strokeWidth="6" />
      <path d="M0 145h480v125H0z" fill="#efbe7e" />
      <path d="M0 195h480M0 229h480" stroke="#a97453" strokeWidth="2" />
      <g stroke="#2c4259" strokeWidth="4">
        <rect x="265" y="95" width="179" height="99" fill="#3f607f" rx="7" />
        <rect x="271" y="102" width="166" height="82" fill="#e9f6f3" />
        <path d="M281 116h89m-89 15h23m-23 15h47m-47 14h39" stroke="#a8ccce" strokeWidth="8" />
        <path d="M253 196h196l-8 28H241Z" fill="#76a3b5" />
        <path d="M263 207h52m-58 9h48" strokeDasharray="4 6" />
      </g>
      <g className={styles.boss}>
        <path d="M281 270q-2-49 37-61l56-19 63 17q32 13 34 63Z" fill="#fff7e5" stroke="#364052" strokeWidth="4" />
        <path d="M340 176h72v25q-42 39-72-1Z" fill="#e4a26e" stroke="#784737" strokeWidth="4" />
        <path d="M339 198l-17 10q43 36 104-1l-13-9q-43 25-74 0Z" fill="#7aa6b1" stroke="#31455a" strokeWidth="3" />
        <g className={styles.backHead}>
          <path d="M318 145c-22-22-30 19-8 32l18 3c26 33 100 25 112-6 18-3 19-43-3-31l-13-36h-93Z" fill="#ffc07f" stroke="#6c4033" strokeWidth="4" />
          <path d="M311 155q-5-11 7 6m123-7q-3-9-7 8" stroke="#ac5d40" strokeWidth="4" fill="none" />
          <path d="M320 161l-7-27q-17-13-3-31c-5-17 4-27 17-27q3-23 27-15c12-22 35-5 39 0 20-9 35-5 36 10q27 2 18 32c16 10-2 29-5 34l-7 26-9-17q0 28-18 34l-3-10-21 12-9-11-17 14-4-12q-25 6-29-25Z" fill="#332c35" stroke="#212131" strokeWidth="5" />
          <path d="M321 103q5-20 20-15m-2-9q10-11 26-4m11-5q13-6 19 6m11 5q12-5 19 9m-58 16q26-33 46 2m-82 24q4 17 17 17" stroke="#60505b" strokeWidth="6" fill="none" />
          <path className={styles.cowlick} d="M360 65q-23-13-10-30l16 13c17-28 39-11 25 5l-8 9" stroke="#272331" strokeWidth="4" fill="#332c35" />
        </g>
        <rect x="293" y="242" width="166" height="67" rx="15" fill="#51a090" stroke="#283d51" strokeWidth="5" />
      </g>
      <path d="M27 192h131l25 54H20Z" fill="#c5935b" />
      <path d="M21 190h132l22 51H13Z" fill="#fffaf0" stroke="#695349" strokeWidth="3" />
      <text x="90" y="225" fontSize="21" fontWeight="950" fill="#86472c" textAnchor="middle">연습용</text>
      {beat === 0 && (
        <g className={styles.newWing}>
          <path d="M32 91h108l15 94H22Z" fill="#fffef6" stroke="#334564" strokeWidth="3" />
          <path d="M86 91v94M23 183l63-92 68 92" stroke="#6997ad" strokeWidth="3" strokeDasharray="5 5" fill="none" />
          <path className={styles.foldWing} d="M32 91h54l-64 94Z" fill="#e3edf0" stroke="#354863" strokeWidth="3" />
        </g>
      )}
      {beat >= 1 && (
        <path d="M55 162C-20 74 79 0 153 55S77 176 95 100 209 33 272 87" stroke="#fef9e6" strokeWidth="5" strokeDasharray="7 10" fill="none" className={styles.trail} />
      )}
      <g className={styles.airplane}><Plane /></g>
      {beat === 2 && (
        <g className={styles.touch}>
          <path d="M295 92l-22-21 25 4 1-24 12 23 16-10-10 21 14 9-20 6-5 16-12-13-22 5Z" fill="#ffde73" stroke="#974e31" strokeWidth="3" />
          <text x="260" y="52" fontSize="34" fontWeight="950" fill="#fff1ad" paintOrder="stroke" stroke="#663e35" strokeWidth="7">톡</text>
        </g>
      )}
    </>
  );
}

function storyboard({ id, detail }: SceneProps) {
  switch (id) {
    case '05A':
      return ['취급 주의. 사장 재중.', '똑똑. 안에서 누가 문을 두드리는데요?', '담당자가 제품 설명하러 같이 왔습니다!', detail || '어떤 일을 줄이고 싶으세요? 필요한 기능부터 같이 정해요.'];
    case '05B':
      return ['오늘 일은 다 끝났나?', '서류도, 전선도 한 번에 쓱싹.', '어라. 박스는 누가 접지?', '박스 접기는 다음 업데이트에…'];
    case '10A':
      return ['방금 누가 일어난 것 같은데…', '카메라 끈? 이 털은 또 뭐지?', '돌돌이로 한 번만 더!', '전임자가 인수인계를 털로 남겼네요.'];
    case '10B':
      return ['면접관도 연습이 필요해요.', '우리 회사에 왜 지원하셨죠?', '제가 만들었는데요.', detail || '운영·콘텐츠·제품 분야에서 어떤 일을 같이 해 보고 싶으세요?'];
    case '11A':
      return ['넥타이가 좀 비뚤어졌죠?', '잠깐, 너무 꽉 조였…', '후우. 천천히 숨을 내쉬고.', '아, 면접 보는 쪽은 나였나?'];
    default:
      return ['연습용 종이 한 장, 이륙합니다.', '받을 사람은 바로 앞에…', '사내 우편은 여기까지입니다.', '연습 종이예요. 실제 지원은 메일 앱에서 직접 보내세요.'];
  }
}

export default function WorkshopShorts(props: SceneProps) {
  const { id, beat } = props;
  return (
    <Panel lines={storyboard(props)} beat={beat}>
      <svg aria-hidden="true" viewBox="0 0 480 270" className={styles.shot} data-beat={beat} data-reduced={props.reduced}>
        <defs>
          <clipPath id="workshop-no-phone" clipPathUnits="objectBoundingBox"><path d="M0 0H1V1H0V.567H.278V.38H0Z" /></clipPath>
          <clipPath id="workshop-no-tissue" clipPathUnits="objectBoundingBox"><path d="M0 0H1V1H0V.839H.319V.704H0Z" /></clipPath>
          <clipPath id="workshop-portrait"><path d="M170 15h130v58l-11 3-4 17 1 13c0 34-27 48-51 48s-51-18-51-47l1-11-5-19-10-2Z" /></clipPath>
          <clipPath id="workshop-box-opening"><path d="M0 0h480v121H0Z" /></clipPath>
          {cast[id]?.map(pose => <Portrait key={pose} pose={pose} />)}
        </defs>
        {id === '05A' && <Parcel {...props} />}
        {id === '05B' && <Cleanup beat={beat} />}
        {id === '10A' && <Lint beat={beat} />}
        {id === '10B' && <Mirror beat={beat} />}
        {id === '11A' && <Suit beat={beat} />}
        {id === '11B' && <Airmail beat={beat} />}
      </svg>
    </Panel>
  );
}
