import { useId } from 'react';
import css from './StudioArt.module.css';

// The striped tail and the pale chin come from the passer-by in 사업제휴 3컷.
// The little gold triangle is hidden on the back of the camera strap until the roof.
type Pose = 'sit' | 'nap' | 'run' | 'camera' | 'press' | 'paw' | 'tail' | 'nose';

function Tail() {
  const curve = 'M126 134C152 146 181 139 176 111S147 78 167 59Q177 50 184 57';
  return <g fill="none" className={css.tail}>
    <path d={curve} strokeWidth="22" />
    <path d={curve} stroke="#9b8071" strokeWidth="16" />
    <path d={curve} stroke="#47383b" strokeWidth="16" strokeDasharray="10 14" strokeLinecap="butt" />
    <path d="M165 61Q175 49 184 57" strokeWidth="17" />
    <path d="M168 53Q177 46 186 52" stroke="#ffdfa5" strokeWidth="2.5" />
  </g>;
}

export function Paw() {
  return <g fill="#352634" stroke="none">
    <ellipse cx="69" cy="69" rx="11" ry="16" transform="rotate(-24 69 69)" />
    <ellipse cx="89" cy="54" rx="11" ry="16" />
    <ellipse cx="113" cy="54" rx="11" ry="16" />
    <ellipse cx="132" cy="69" rx="11" ry="16" transform="rotate(24 132 69)" />
    <path d="M101 77C84 77 81 92 72 98C60 110 69 126 84 121Q101 116 117 121C132 126 142 111 129 98C119 90 117 77 101 77" />
  </g>;
}

function Face({ pose, coat }: { pose: Pose; coat: string }) {
  const nap = pose === 'nap';
  return <g className={css.head}>
    <path fill={coat} d="M50 54Q40 -8 57 10L81 25Q98 20 115 25L139 9Q154 -2 145 52Q164 85 125 99Q100 110 73 101Q31 89 50 54Z" />
    <path stroke="#775951" strokeWidth="2" fill="#f6aa96" d="M55 44L54 17L74 32Q61 34 55 44M140 43L140 17L123 32Q136 36 140 43" />
    <path fill="#fff1d6" stroke="none" d="M52 75Q62 85 79 76Q93 52 99 51Q109 56 114 76Q129 84 147 73Q145 100 99 103Q60 101 52 75Z" />
    <path stroke="none" fill="#47343a" d="M73 30L88 42L83 26L90 25L98 42L102 24L110 25L110 42L122 28L115 25Q93 18 73 30M47 59L63 65L46 66M46 69L65 73L49 77M149 59L133 65L150 66M149 69L130 73L146 77" />
    <g fill="none" strokeWidth="2.6">
      {nap ? <path d="M64 63Q73 71 84 63M113 63Q123 71 132 63" /> :
        <g className={css.blink}>
          <path fill="#fbd279" d="M60 53Q76 54 88 59C87 74 64 72 60 53ZM108 59Q122 53 135 53C131 72 109 73 108 59Z" />
          <g fill="#2c2330"><ellipse cx="78" cy="61" rx="3" ry="6" /><ellipse cx="120" cy="61" rx="3" ry="6" /></g>
          <path stroke="#fffbee" d="M75 58H77M117 58H119" />
          <path d="M59 45L78 46M115 44L130 41" />
        </g>}
      <path strokeWidth="2.2" d="M88 85Q97 86 98 77Q101 85 109 84M76 80L37 77M76 85L41 94M120 80L159 77M120 85L157 94" />
      <path fill="#ec897e" d="M91 74Q99 70 105 74L98 80Z" />
    </g>
  </g>;
}

export function Cat({ pose = 'sit', className }: { pose?: Pose; className?: string }) {
  const id = useId().replace(/[^a-zA-Z0-9]/g, '');
  const coat = 'url(#fur' + id + ')';
  const nap = pose === 'nap';
  const run = pose === 'run';
  return <svg className={className} data-cat={pose} aria-hidden="true" viewBox="0 0 200 165" width="100%" height="100%"
    fill="#fff0d3" stroke="#302334" strokeWidth="3.3" strokeLinejoin="round" strokeLinecap="round">
    <defs>
      <linearGradient id={'fur' + id} x1="0" y1="0" x2=".28" y2="1">
        <stop stopColor="#eed1a1" /><stop offset=".4" stopColor="#a88c78" /><stop offset=".8" stopColor="#80655e" /><stop offset="1" stopColor="#b89675" />
      </linearGradient>
      <radialGradient id={'nose' + id} cx=".42" cy=".3" r=".7">
        <stop stopColor="#ffb7ac" /><stop offset="1" stopColor="#ce5c69" />
      </radialGradient>
    </defs>
    {pose === 'tail' ? <g transform="translate(-166 -72) scale(1.6)"><Tail /></g> :
      pose === 'paw' ? <>
        <path fill={coat} d="M55 176L59 116Q18 58 52 49Q62 14 83 23Q102 2 118 23Q143 14 148 48Q180 58 143 116L150 178" />
        <path stroke="none" d="M47 66Q52 23 99 21Q148 24 154 68Q161 102 131 133Q98 150 67 131Q42 106 47 66" />
        <g className={css.pads}><Paw /></g>
      </> : pose === 'nose' ? <>
        <path fill={coat} d="M-6 -6H206V171H-6Z" stroke="none" />
        <path d="M-16 120Q55 37 98 56Q170 23 230 118V177H-16Z" stroke="none" />
        <path fill="#402935" d="M-10 0Q17 4 46 12Q24 42 -12 16M210 0Q183 4 154 12Q176 42 212 16" />
        <path d="M46 130Q97 141 99 106Q111 138 154 127M44 98L-3 92M161 100L205 92M54 111L-7 124M152 109L211 122" fill="none" />
        <g className={css.sniff}><path fill={'url(#nose' + id + ')'} d="M37 51Q41 28 100 34Q161 28 164 52C167 75 122 114 99 114S35 79 37 51" />
          <path stroke="#ffdcc4" strokeWidth="6" d="M53 53Q63 44 81 46" fill="none" />
          <path strokeWidth="8" d="M49 64Q60 59 69 73M151 64Q139 59 130 73" fill="none" /></g>
      </> : <>
        <ellipse cx="100" cy="151" rx="80" ry="9" fill="#2b1730" opacity=".22" stroke="none" />
        {run ? <g transform="translate(200 -8) scale(-1 1)"><Tail /></g> : <Tail />}
        {nap ? <>
          <path fill={coat} d="M61 145Q5 141 21 96C44 52 123 77 154 112C196 157 138 149 61 145Z" />
          <path fill="none" strokeWidth="8" d="M52 81Q43 86 41 104M75 79Q66 94 67 103M96 85Q89 101 95 110" />
          <path d="M31 132Q12 156 80 148L128 153Q193 151 156 135L109 130Z" />
          <g transform="translate(30 36) rotate(11 96 63)"><Face pose={pose} coat={coat} /></g>
        </> : <>
          <g transform={run ? 'translate(163 3) scale(-1 1)' : undefined}>
            <path fill={coat} d="M69 84Q50 106 58 126Q31 143 61 149L139 150Q169 152 152 115Q143 93 122 85Z" />
            <path fill="none" strokeWidth="6" d="M146 107L132 115M152 119L140 126M60 107L69 112" />
            <path d="M75 96Q77 131 90 139Q109 131 121 94Z" stroke="none" />
            <g className={run ? css.stride : undefined}>
              <path fill={coat} d="M79 114L76 145H95L95 128M120 114L121 145H104L103 127" />
              <path d="M76 137Q69 137 68 145Q67 155 97 151Q101 134 76 137ZM121 137Q130 137 132 145Q133 155 102 151Q97 134 121 137Z" />
            </g>
          </g>
          <g transform={run ? 'translate(37 -1) rotate(-9 100 63)' : undefined}>
            <path fill="#ffce45" d="M66 91Q96 105 126 92L126 105Q99 115 66 104Z" />
            <path fill="#ffc729" d="M88 106L110 106L99 123Z" />
            <Face pose={pose} coat={coat} />
          </g>
          {pose === 'press' && <g className={css.press}>
            <path fill={coat} d="M79 116Q35 112 29 67L21 26L35 19L54 71L84 98" />
            <path d="M34 66L48 61M40 81L53 76" strokeWidth="6" />
            <path d="M38 21Q30 8 13 13Q2 24 15 32L30 35L40 31" />
            <path d="M12 29L16 24M20 32L24 27" strokeWidth="2" />
          </g>}
          {pose === 'camera' && <g className={css.camera}>
            <path d="M54 94Q97 124 129 92" strokeWidth="5" fill="none" />
            <rect x="58" y="104" width="80" height="41" rx="8" fill="#314760" />
            <path d="M73 104L84 96H108L119 104ZM64 101H72" fill="#68808a" />
            <circle cx="97" cy="124" r="19" fill="#a6f0d9" /><circle cx="97" cy="124" r="13" fill="#20465a" />
            <path d="M93 120L98 117" stroke="#fff" />
            <rect x="118" y="110" width="12" height="8" rx="3" fill="#ffd765" />
            <path d="M43 110Q62 84 74 102Q80 114 56 121M144 110Q139 116 131 118Q119 129 136 135Q151 138 156 122" />
          </g>}
        </>}
      </>}
  </svg>;
}

export function Fish({ className }: { className?: string }) {
  return <svg aria-hidden="true" className={className} width="100%" height="100%" viewBox="0 0 100 60"
    stroke="#172f44" strokeWidth="3.5" strokeLinecap="round" strokeLinejoin="round" fill="#88dac6">
    <path d="M68 24L94 9L91 31L95 49L70 37M33 15L53 4L58 19M34 44L47 55L58 42" fill="#f9bd57" />
    <path d="M5 31Q36 -9 75 29Q40 67 5 31Z" />
    <path d="M30 17Q41 32 30 44M44 22L48 25L44 29M55 28L59 31L55 35M44 34L48 37L44 40" fill="none"/>
    <circle cx="21" cy="28" r="3" fill="#233755" />
  </svg>;
}
