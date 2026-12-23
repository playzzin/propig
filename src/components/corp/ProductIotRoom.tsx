'use client';

import { useEffect, useMemo, useState, type CSSProperties } from 'react';
import {
  AirVent, Armchair, BatteryFull, Blinds, Bot, Cctv, Check, Clapperboard, Fan, Flame, Focus, Gamepad2, House, LampCeiling, LampDesk, MapPin, Mic, Minus, Monitor,
  MoonStar, PartyPopper, Play, Plus, PowerOff, Projector, Refrigerator, ShieldAlert, Signal, Siren, Smartphone, Speaker, Sunrise, Tv, Wifi, Wind, type LucideIcon,
} from 'lucide-react';
import { useWorkshopClock } from './tour/WorkshopExtras';
import styles from './ProductIotRoom.module.css';
import {
  IOT_DEFAULT_CONTROLS, IOT_DEVICES, IOT_MEDIA, IOT_SPOTS, LIGHT_NAMES, deviceStatus, devicePower, iotSceneMs, iotStateAt, isDeviceOn,
  type IotControls, type IotDeviceId, type IotLight, type IotOutside, type IotPose, type IotScene, type IotState,
} from './productIotScenes';

const ICONS: Record<IotDeviceId, LucideIcon> = {
  light: LampCeiling, curtain: Blinds, ac: AirVent, heater: Flame, vent: Wind, purifier: Fan, monitor: Monitor, desk: LampDesk,
  speaker: Speaker, tv: Tv, projector: Projector, fridge: Refrigerator, vacuum: Bot, recliner: Armchair, camera: Cctv,
};

type RoomKey = keyof typeof IOT_MEDIA.rooms;
const ROOM_KEYS = Object.keys(IOT_MEDIA.rooms) as RoomKey[];
const LIGHT_CYCLE: readonly IotLight[] = ['off', 'warm', 'cool', 'rgb', 'party'];
const CENTER = { x: 50, y: 92 };

function preparePose(src: string) {
  const image = new Image();
  image.fetchPriority = 'low';
  image.src = src;
  // Best effort only. An interrupted decode must never block a new selection.
  void image.decode().catch(() => {});
}

const OUTSIDE_INFO: Record<IotOutside, { label: string; bubble: { x: number; y: number } }> = {
  subway: { label: '출근길 지하철 · 집에서 8.4km', bubble: { x: 33, y: 10 } },
  beach: { label: '휴가지 해변 · 집에서 412km', bubble: { x: 62, y: 12 } },
};

type Phase = 'walk' | 'react';
type Manual = {
  controls: IotControls;
  away: boolean;
  outside: IotOutside;
  pose: IotPose;
  spot: { x: number; y: number };
  facing: 'left' | 'right';
  line: string | null;
  jarvis: string | null;
  last: IotDeviceId | null;
  selected: IotDeviceId;
  count: number;
  phase: Phase;
};

type View = IotState & { count: number; selected: IotDeviceId; manual: boolean; pip: IotOutside };

// 기기를 켜고 끌 때 자비스와 그뚠이의 반응
type Reaction = { jarvis: string; line: string; pose: IotPose };
function reaction(id: IotDeviceId, before: IotControls, after: IotControls): Reaction {
  const on = isDeviceOn(id, after);
  switch (id) {
    case 'light':
      return {
        off: { jarvis: '조명을 끕니다.', line: '어둠 속의 그뚠이…', pose: 'shock' as IotPose },
        warm: { jarvis: '웜화이트 조명을 켭니다.', line: '아늑하다… 이대로 눕고 싶다.', pose: 'yawn' as IotPose },
        cool: { jarvis: '집중광 5000K로 바꿉니다.', line: '눈이 번쩍! 일해야 할 것 같은 빛이야.', pose: 'type' as IotPose },
        rgb: { jarvis: 'RGB 웨이브 조명을 켭니다.', line: '이게 바로 게이머의 방이지!', pose: 'dance' as IotPose },
        party: { jarvis: '파티 모드! 모든 조명이 음악에 맞춰 춤춥니다.', line: '파티 타임!! 이웃집 미안해요~', pose: 'dance' as IotPose },
      }[after.light];
    case 'curtain':
      return on ? { jarvis: '커튼을 엽니다.', line: '으악, 햇빛 공격이다!', pose: 'shock' } : { jarvis: '커튼을 닫습니다.', line: '햇빛 차단 완료. 낮잠 각이다.', pose: 'yawn' };
    case 'ac':
      if (!on) return { jarvis: '에어컨을 끕니다.', line: before.ac === 'cool' ? '벌써 땀나기 시작했어…' : '앗, 다시 추워진다…', pose: before.ac === 'cool' ? 'hot' : 'cold' };
      return after.ac === 'cool'
        ? { jarvis: `냉방 ${after.acTemp}°C로 켭니다.`, line: '아~ 시원해. 여기가 북극이야.', pose: 'wave' }
        : { jarvis: `온풍 ${after.acTemp}°C로 켭니다.`, line: '따뜻한 바람 최고… 녹는다 녹아.', pose: 'yawn' };
    case 'heater':
      return on ? { jarvis: '바닥 난방을 25°C로 켭니다.', line: '바닥이 뜨끈뜨끈~ 등 지지고 싶다.', pose: 'yawn' } : { jarvis: '바닥 난방을 끕니다.', line: '발이 시려워지기 시작했어…', pose: 'cold' };
    case 'vent':
      return on ? { jarvis: '환기를 시작합니다.', line: '내 양말 냄새도 같이 나가라~', pose: 'remote' } : { jarvis: '환기를 멈춥니다.', line: '공기야, 조금만 버텨 줘.', pose: 'remote' };
    case 'purifier':
      return on ? { jarvis: '공기청정기를 켭니다.', line: '미세먼지 컷! 과자 가루도 컷!', pose: 'remote' } : { jarvis: '공기청정기를 끕니다.', line: '잠깐 쉬어도 돼, 청정기야.', pose: 'remote' };
    case 'monitor':
      return on ? { jarvis: 'PC와 모니터 3대를 켭니다.', line: '부팅 3초, 일하기 싫은 마음 3시간.', pose: 'type' } : { jarvis: 'PC와 모니터를 끕니다.', line: '오늘 업무 끝! (아직 오전)', pose: 'dance' };
    case 'desk':
      return on ? { jarvis: '책상을 스탠딩 높이로 올립니다.', line: '서서 일하면 살 빠진대!', pose: 'type' } : { jarvis: '책상을 앉은 높이로 내립니다.', line: '역시 앉는 게 국룰이지.', pose: 'remote' };
    case 'speaker':
      return on ? { jarvis: '음악을 재생합니다.', line: '볼륨 업! 몸이 먼저 반응한다~', pose: 'dance' } : { jarvis: '음악을 멈춥니다.', line: '조용… 내 배꼽시계 소리만 들리네.', pose: 'remote' };
    case 'tv':
      if (!on) return { jarvis: 'TV를 끕니다.', line: '엔딩 아직 안 봤는데…!', pose: 'shock' };
      return after.tv === 'movie' ? { jarvis: 'TV에서 영화를 재생합니다.', line: '딱 한 편만 보고 일할게.', pose: 'snack' } : { jarvis: '게임 화면으로 전환합니다.', line: '오늘 밤은 내가 프로게이머다!', pose: 'dance' };
    case 'fridge':
      return on ? { jarvis: '냉장고 문을 엽니다. 콜라 3캔 있습니다.', line: '콜라야, 기다렸지?', pose: 'snack' } : { jarvis: '냉장고 문을 닫습니다.', line: '문 닫아야 전기세 아끼지.', pose: 'snack' };
    case 'vacuum':
      return on ? { jarvis: '로봇청소기 청소를 시작합니다.', line: '청소기야, 내 발은 청소하지 마!', pose: 'shock' } : { jarvis: '로봇청소기를 충전대로 보냅니다.', line: '수고했어, 들어가 쉬어.', pose: 'wave' };
    case 'recliner':
      if (after.recliner === 'bed') return { jarvis: '리클라이너를 침대로 바꿉니다.', line: '이불만 있으면 완벽해… 쿨…', pose: 'recliner' };
      return on ? { jarvis: '리클라이너를 눕히고 발받침을 올립니다.', line: '아~ 여기가 천국이구나.', pose: 'recliner' } : { jarvis: '리클라이너를 세웁니다.', line: '영차… 다시 현실로.', pose: 'remote' };
    case 'projector':
      return on ? { jarvis: '커튼을 닫고 조명을 끈 뒤 스크린을 내립니다. 상영을 시작합니다.', line: '우리 집이 영화관이다! 팝콘 어딨지?', pose: 'snack' } : { jarvis: '스크린을 올리고 빔프로젝터를 끕니다.', line: '엔딩 크레딧까지 봐야 하는데…', pose: 'shock' };
    case 'camera':
      return on ? { jarvis: '보안 카메라 녹화를 시작합니다.', line: '카메라야 안녕~ 나 잘 나와?', pose: 'wave' } : { jarvis: '보안 카메라를 끕니다.', line: '사생활 모드 ON.', pose: 'remote' };
  }
}

function toggled(controls: IotControls, id: IotDeviceId): IotControls {
  switch (id) {
    case 'light': return { ...controls, light: LIGHT_CYCLE[(LIGHT_CYCLE.indexOf(controls.light) + 1) % LIGHT_CYCLE.length] ?? 'warm' };
    case 'ac': return { ...controls, ac: controls.ac === 'off' ? 'cool' : 'off' };
    case 'tv': return { ...controls, tv: controls.tv === 'off' ? 'movie' : 'off' };
    case 'recliner': return { ...controls, recliner: controls.recliner === 'up' ? 'recline' : controls.recliner === 'recline' ? 'bed' : 'up' };
    case 'projector': return controls.projector ? { ...controls, projector: false } : { ...controls, projector: true, curtain: false, light: 'off', tv: 'off' };
    default: return { ...controls, [id]: !controls[id] };
  }
}

type Preset = { id: string; label: string; icon: LucideIcon; controls: Partial<IotControls>; away?: boolean; pose: IotPose; spot: { x: number; y: number }; jarvis: string; line: string };
const PRESETS: readonly Preset[] = [
  { id: 'morning', label: '출근', icon: Sunrise, pose: 'yawn', spot: CENTER, controls: { curtain: true, light: 'warm', brightness: 80, heater: true, monitor: true, speaker: true, volume: 30, tv: 'off', projector: false, recliner: 'up', vacuum: false, ac: 'off', fridge: false, camera: false }, jarvis: '출근 모드: 커튼·조명·난방·PC를 켭니다.', line: '좋은 아침~ 아직 눈은 안 떠졌지만.' },
  { id: 'focus', label: '집중', icon: Focus, pose: 'type', spot: { x: 30, y: 85 }, controls: { curtain: false, light: 'cool', brightness: 90, ac: 'cool', acTemp: 24, heater: false, purifier: true, vent: true, monitor: true, speaker: true, volume: 20, tv: 'off', projector: false, recliner: 'up', vacuum: false }, jarvis: '집중 모드: 5000K 조명, 24°C 냉방, 방해금지.', line: '좋아, 진짜 일한다. (아마도)' },
  { id: 'play', label: '게임', icon: Gamepad2, pose: 'recliner', spot: { x: 66, y: 93 }, controls: { light: 'rgb', brightness: 70, tv: 'game', projector: false, speaker: true, volume: 70, recliner: 'recline', curtain: false, monitor: false, desk: false, camera: false }, jarvis: '게임 모드: RGB, 7.1 사운드, 리클라이너.', line: '오늘 밤은 내가 프로게이머다!' },
  { id: 'cinema', label: '영화관', icon: Clapperboard, pose: 'recliner', spot: { x: 66, y: 93 }, controls: { curtain: false, light: 'off', projector: true, tv: 'off', recliner: 'recline', speaker: true, volume: 80, monitor: false }, jarvis: '영화관 모드: 커튼·조명 OFF, 스크린 DOWN, 7.1 사운드.', line: '팝콘 각! 오늘은 내가 VIP석이다.' },
  { id: 'away', label: '외출', icon: MapPin, pose: 'remote', spot: CENTER, away: true, controls: { light: 'off', tv: 'off', ac: 'off', heater: false, monitor: false, speaker: false, desk: false, fridge: false, projector: false, recliner: 'up', curtain: false, vacuum: true, camera: true }, jarvis: '외출 모드: 전원 차단, 빈집 청소, 보안 카메라 ON.', line: '다녀올게! 집은 자비스가 지켜 줘.' },
  { id: 'night', label: '취침', icon: MoonStar, pose: 'recliner', spot: { x: 66, y: 93 }, controls: { light: 'off', tv: 'off', projector: false, monitor: false, speaker: false, heater: true, ac: 'heat', acTemp: 26, camera: true, recliner: 'bed', curtain: false, vacuum: false }, jarvis: '취침 모드: 전원 차단, 난방 26°C, 보안 카메라.', line: '드르렁… 쿠울…' },
];

function roomKey(room: 'day' | 'night', controls: IotControls): RoomKey {
  if (room === 'day') return controls.curtain ? 'dayOpen' : 'dayClosed';
  if (controls.light === 'off') return 'nightOff';
  if (controls.light === 'warm' || controls.light === 'cool') return 'nightWarm';
  return 'nightRgb';
}

// 멀리 있을수록 작게: 방 안쪽(y가 작을수록)으로 갈수록 그뚠이를 줄인다.
function depth(y: number) {
  return Math.max(0.55, Math.min(1, 0.6 + 0.4 * ((y - 75) / 18)));
}

type Props = {
  scene: IotScene;
  elapsedMs: number;
  playing: boolean;
  reducedMotion: boolean;
  onInteract: () => void;
  onResume?: () => void;
  onPlayScene?: (index: number) => void;
};

export default function ProductIotRoom({ scene, elapsedMs, playing, reducedMotion, onInteract, onResume, onPlayScene }: Props) {
  const { ref: frame, seen, visible, after, clear } = useWorkshopClock<HTMLDivElement>();
  const [manual, setManual] = useState<Manual | null>(null);

  const second = reducedMotion && elapsedMs === 0 ? scene.heroSecond : Math.min(Math.floor(elapsedMs / 1000), iotSceneMs(scene) / 1000 - 1);
  const auto = iotStateAt(scene, second);
  const control = playing ? null : manual;
  const view: View = control ? {
    ...auto,
    controls: control.controls,
    notes: {},
    away: control.away,
    outside: null,
    pose: control.pose,
    spot: control.spot,
    facing: control.facing,
    focus: { x: control.spot.x, y: 55, zoom: 1 },
    gddooni: control.away ? null : control.line,
    jarvis: control.jarvis,
    alert: null,
    packets: control.last ? [control.last] : [],
    hud: {
      temp: control.controls.ac === 'cool' ? control.controls.acTemp : control.controls.ac === 'heat' ? control.controls.acTemp - 0.4 : control.controls.heater ? 24.8 : auto.hud.temp,
      hum: control.controls.ac === 'cool' ? 42 : auto.hud.hum,
      co2: control.controls.vent ? 560 : control.controls.purifier ? 690 : Math.max(auto.hud.co2, 780),
    },
    vacuum: control.controls.vacuum ? 'roam' : 'dock',
    mom: null, momSay: null, police: null, policeSay: null, siren: false, alarm: false, nightVision: false,
    count: control.count,
    selected: control.selected,
    manual: true,
    pip: control.outside,
  } : { ...auto, count: auto.beat, selected: auto.packets[0] ?? 'light', manual: false, pip: auto.outside ?? 'subway' };

  const c = view.controls;
  const key = roomKey(view.room, c);
  // Stacked transparent images are all "in view" to native lazy loading.
  // Keep the current shot, and prepare only this episode's alternate plates
  // for its dissolves. Manual control can switch to any room or device.
  const art = useMemo(() => {
    const rooms = new Set<RoomKey>();
    const outside = new Set<IotOutside>();
    const tv = new Set<IotControls['tv']>();
    const seats = new Set<IotControls['recliner']>();
    let light: 'day' | 'night' = 'day';
    let devices = scene.start;
    let cinema = false;
    for (const beat of scene.beats) {
      devices = { ...devices, ...beat.set };
      light = beat.room ?? light;
      rooms.add(roomKey(light, devices));
      tv.add(devices.tv);
      seats.add(devices.recliner);
      if (beat.outside) outside.add(beat.outside);
      if (devices.projector) cinema = true;
    }
    return { rooms, outside, tv, seats, cinema };
  }, [scene]);
  const warm = seen && !reducedMotion;
  const nextBeat = visible && playing && !reducedMotion ? scene.beats[auto.beat + 1] : undefined;
  useEffect(() => {
    if (!nextBeat) return;
    const { pose, mom, police, set } = nextBeat;
    if (pose && pose !== 'recliner') preparePose(IOT_MEDIA.poses[pose]);
    if (set?.recliner === 'bed') preparePose(IOT_MEDIA.recliner.sleep);
    if (mom) preparePose(IOT_MEDIA.mom[mom]);
    if (police === 'arrive') preparePose(IOT_MEDIA.police);
  }, [nextBeat]);
  const recline = !!control || c.recliner === 'recline' || (warm && art.seats.has('recline'));
  const bed = !!control || c.recliner === 'bed' || (warm && art.seats.has('bed'));
  const power = devicePower(c);
  const onCount = IOT_DEVICES.filter(device => isDeviceOn(device.id, c)).length;
  const scale = depth(view.spot.y);
  const poseWidth = (view.pose === 'sleep' ? 22 : 15) * scale;
  const hand = { x: view.spot.x + (view.facing === 'left' ? 4 : -5) * scale, y: view.spot.y - 19 * scale };
  const active = new Set(view.packets);
  const co2Level = view.hud.co2 >= 1000 ? 'bad' : view.hud.co2 >= 800 ? 'warn' : 'good';
  const selectedDevice = IOT_DEVICES.find(device => device.id === view.selected) ?? IOT_DEVICES[0]!;
  const notice = (id: IotDeviceId) => view.notes[id] ?? deviceStatus(id, c);
  // Keep the face in the 4:3 crop, even when the film directs our gaze at the screen.
  const cameraX = view.pose === 'recliner' ? 64 : view.focus.x;
  const speaking = view.gddooni && !view.away && !view.outside;
  const speaker = view.pose === 'recliner' ? 80 : view.spot.x;
  const head = view.spot.y - poseWidth * (16 / 9) * (view.pose === 'sleep' ? .77 : 1);
  const vars = {
    '--fx': `${view.focus.x}%`, '--fy': `${view.focus.y}%`, '--fxn': cameraX, '--zoom': view.focus.zoom,
    '--speaker': `${speaker}%`,
    '--exposure': view.room === 'night' && c.light !== 'off' ? 0.72 + (c.brightness / 100) * 0.45 : view.room === 'day' && c.light !== 'off' ? 0.96 + (c.brightness / 100) * 0.08 : 1,
    '--volume': c.volume / 100,
  } as CSSProperties;

  // ----- 직접 조작 -----
  const base = (): Manual => control ?? {
    controls: auto.controls, away: auto.away, outside: auto.outside ?? 'subway', pose: auto.pose === 'sleep' || auto.pose === 'recliner' ? 'remote' : auto.pose,
    spot: auto.spot, facing: auto.facing, line: null, jarvis: null, last: null, selected: 'light', count: 0, phase: 'react',
  };

  const act = (next: Manual, target?: { x: number; y: number }, react?: Reaction) => {
    clear();
    if (target && !next.away && react && react.pose !== 'sleep') {
      const walking = Math.abs(target.x - next.spot.x) + Math.abs(target.y - next.spot.y) > 4;
      if (walking && !reducedMotion) {
        if (react.pose !== 'recliner') preparePose(IOT_MEDIA.poses[react.pose]);
        setManual({ ...next, pose: 'walk', spot: target, facing: target.x < next.spot.x ? 'left' : 'right', line: null, phase: 'walk' });
        after(1250, () => setManual(current => current && current.count === next.count ? { ...current, pose: react.pose, line: react.line, phase: 'react' } : current));
      } else setManual({ ...next, spot: target, pose: react.pose, line: react.line, phase: 'react' });
    } else setManual({ ...next, pose: next.pose === 'walk' ? 'remote' : next.pose, phase: 'react' });
    onInteract();
  };

  const toggle = (id: IotDeviceId) => {
    const current = base();
    const controls = toggled(current.controls, id);
    const react = reaction(id, current.controls, controls);
    const device = IOT_DEVICES.find(item => item.id === id)!;
    const pose: IotPose = current.pose === 'recliner' && (id !== 'recliner' || controls.recliner === 'up') ? 'remote' : current.pose;
    act({ ...current, controls, last: id, selected: id, count: current.count + 1, jarvis: current.away ? `원격 명령 · ${react.jarvis}` : react.jarvis, line: react.line, pose }, device.stand, react);
  };

  const update = (id: IotDeviceId, patch: Partial<IotControls>, jarvis: string) => {
    const current = base();
    const seat = patch.recliner === undefined ? {} : patch.recliner === 'up'
      ? { pose: current.pose === 'recliner' ? 'remote' as IotPose : current.pose }
      : { pose: 'recliner' as IotPose, spot: IOT_DEVICES.find(device => device.id === 'recliner')!.stand };
    act({ ...current, ...seat, controls: { ...current.controls, ...patch }, last: id, selected: id, count: current.count + 1, jarvis });
  };

  const setAway = (away: boolean) => {
    const current = base();
    act({
      ...current, away, count: current.count + 1, last: away ? 'camera' : null, selected: 'camera',
      controls: away ? { ...current.controls, camera: true } : current.controls,
      jarvis: away ? '외출 모드: 거실 카메라로 집을 연결했습니다. 어디서든 제어할 수 있어요.' : '어서 오세요, 그뚠이님. 집 안 모드로 전환합니다.',
      line: away ? null : '다녀왔습니다~ 집이 최고야.', pose: away ? current.pose : 'wave', spot: away ? current.spot : CENTER,
    });
  };

  const applyPreset = (preset: Preset) => {
    const current = base();
    act({
      ...current, controls: { ...current.controls, ...preset.controls }, away: preset.away ?? false, count: current.count + 1, last: null, selected: current.selected,
      jarvis: preset.jarvis, line: preset.line, pose: preset.pose, spot: preset.spot, facing: preset.spot.x < current.spot.x ? 'left' : 'right',
    });
  };

  const setAll = (turnOn: boolean) => {
    const current = base();
    const controls: IotControls = turnOn
      ? { ...current.controls, light: 'party', brightness: 100, curtain: true, ac: 'cool', heater: true, vent: true, purifier: true, monitor: true, desk: true, speaker: true, volume: 90, tv: 'game', projector: true, fridge: true, vacuum: true, recliner: 'recline', camera: true }
      : { ...IOT_DEFAULT_CONTROLS, light: 'off', curtain: false, brightness: current.controls.brightness, acTemp: current.controls.acTemp, volume: current.controls.volume };
    act({
      ...current, controls, count: current.count + 1, last: null, pose: turnOn ? 'dance' : 'shock', spot: turnOn ? CENTER : current.spot,
      jarvis: turnOn ? '모든 기기를 동시에 켭니다. 전력 사용량이 급상승합니다!' : '모든 기기의 전원을 차단합니다.',
      line: turnOn ? '전부 켜! 오늘은 내 방이 놀이공원이다!' : '잠깐, 아무것도 안 보여!',
    });
  };

  const resume = () => {
    clear();
    setManual(null);
    onResume?.();
  };

  const tileLabel = (id: IotDeviceId) => {
    const device = IOT_DEVICES.find(item => item.id === id)!;
    if (id === 'light') return `${device.label} 모드 바꾸기, 현재 ${LIGHT_NAMES[c.light]}`;
    return `${device.label} ${isDeviceOn(id, c) ? '끄기' : '켜기'}`;
  };

  return (
    <figure className={styles.film} data-iot-scene={scene.id} data-room={view.room} data-key={key} data-light={c.light} data-ac={c.ac} data-tv={c.tv}
      data-manual={view.manual} data-live={visible && !reducedMotion} data-away={view.away} data-outside={view.outside ?? 'none'} data-vacuum={view.vacuum}
      data-recliner={c.recliner} data-siren={view.siren} data-alarm={view.alarm} data-nv={view.nightVision}
      {...Object.fromEntries(IOT_DEVICES.map(({ id }) => [`data-on-${id}`, isDeviceOn(id, c)]))}
      aria-label={`${scene.label} · ${scene.title}`}>
      <div className={styles.screen}>
        <div className={styles.viewer} style={vars}>
          <div ref={frame} data-motion-scene className={styles.frame}>
            <div className={styles.world} data-wide={!!(view.mom || view.police)}>
              <div className={styles.rooms}>
                {ROOM_KEYS.filter(room => room !== 'nightOpen' && (room === key || control || (warm && art.rooms.has(room)))).map(room => (
                  <img
                    key={room}
                    className={styles.room}
                    src={IOT_MEDIA.rooms[room]}
                    alt=""
                    draggable={false}
                    loading={room === key ? 'eager' : 'lazy'}
                    fetchPriority={room === key ? 'high' : 'low'}
                    decoding="async"
                    data-visible={room === key}
                  />
                ))}
                <span className={styles.coolLight} aria-hidden="true" />
                <span className={styles.cinemaDim} aria-hidden="true" />
              </div>
              <span className={styles.glass} style={box(IOT_SPOTS.glass)} aria-hidden="true">
                <img src={view.room === 'day' ? IOT_MEDIA.rooms.dayOpen : IOT_MEDIA.rooms.nightOpen} alt="" draggable={false} loading="lazy" decoding="async" style={crop(IOT_SPOTS.glass)} />
              </span>

              <span className={styles.screenCover} style={box(IOT_SPOTS.tv)} aria-hidden="true" />
              {IOT_SPOTS.monitors.map((spot, index) => <span key={`cover-${index}`} className={styles.monitorCover} style={box(spot)} aria-hidden="true" />)}
              {IOT_SPOTS.monitors.map((spot, index) => (
                <span key={`monitor-${index}`} className={styles.monitorScreen} style={{ ...box(spot), '--delay': `${index * 0.18}s` } as CSSProperties} aria-hidden="true">
                  <img src={IOT_MEDIA.monitor} alt="" draggable={false} loading="lazy" decoding="async" style={{ objectPosition: `${index * 50}% 50%` }} />
                </span>
              ))}
              <span className={styles.tvScreen} style={box(IOT_SPOTS.tv)} aria-hidden="true">
                {(control || c.tv === 'movie' || (warm && art.tv.has('movie'))) &&
                  <img className={styles.tvMovie} src={IOT_MEDIA.tv.movie} alt="" draggable={false} loading="lazy" fetchPriority="low" decoding="async" />}
                {(control || c.tv === 'game' || (warm && art.tv.has('game'))) &&
                  <img className={styles.tvGame} src={IOT_MEDIA.tv.game} alt="" draggable={false} loading="lazy" fetchPriority="low" decoding="async" />}
                <i className={styles.tvFlash} key={c.tv} />
              </span>

              <span className={styles.sunbeam} aria-hidden="true"><i /><i /><i /><i /><i /><i /><i /><i /></span>
              <span className={styles.screenSpill} aria-hidden="true" />
              <span className={styles.projScreen} style={box(IOT_SPOTS.screen)} aria-hidden="true">
                <i className={styles.screenCase} />
                <span className={styles.screenCloth}>
                  {(control || c.projector || (warm && art.cinema)) &&
                    <img src={IOT_MEDIA.cinema} alt="" draggable={false} loading="lazy" fetchPriority="low" decoding="async" />}
                </span>
              </span>
              <span className={styles.beam} aria-hidden="true" />
              <img className={styles.projector} src={IOT_MEDIA.projector} alt="" draggable={false} loading="lazy" decoding="async" style={point(IOT_SPOTS.projector)} />
              <span className={styles.floorHeat} aria-hidden="true"><i /><i /><i /><i /><i /><i /></span>
              <span className={styles.acFlow} style={point(IOT_SPOTS.ac)} aria-hidden="true"><i /><i /><i /><i /></span>
              <span className={styles.ventFlow} style={point(IOT_SPOTS.vent)} aria-hidden="true"><i /><i /><i /></span>
              <span className={styles.purifierGlow} style={point(IOT_SPOTS.purifier)} aria-hidden="true"><i /><i /><i /></span>
              <span className={styles.sound} style={point(IOT_SPOTS.speaker)} aria-hidden="true"><i /><i /><i /></span>
              <span className={styles.fridgeGlow} style={box(IOT_SPOTS.fridge)} aria-hidden="true"><i /></span>
              <span className={styles.deskLift} style={point(IOT_SPOTS.desk)} aria-hidden="true"><i>{view.notes.desk ?? '118cm'}</i></span>
              <span className={styles.cameraScan} style={point(IOT_SPOTS.camera)} aria-hidden="true"><i /></span>

              <span className={styles.recliner} style={{ left: `${IOT_SPOTS.recliner.x}%`, top: `${IOT_SPOTS.recliner.y}%`, width: `${IOT_SPOTS.recliner.w}%` }} aria-hidden="true">
                <img className={styles.reclinerUp} src={IOT_MEDIA.recliner.up} alt="" draggable={false} loading="lazy" decoding="async" />
                {recline && <img className={styles.reclinerDown} src={IOT_MEDIA.recliner.recline} alt="" draggable={false} loading="lazy" decoding="async" />}
                {bed && <img className={styles.reclinerBed} src={IOT_MEDIA.recliner.bed} alt="" draggable={false} loading="lazy" decoding="async" />}
                {(recline || bed) && <img className={styles.reclinerGddooni} src={c.recliner === 'bed' ? IOT_MEDIA.recliner.sleep : IOT_MEDIA.recliner.gddooni} alt="" draggable={false} loading="lazy" decoding="async"
                  data-visible={view.pose === 'recliner' && !view.away && c.recliner !== 'up'} key={c.recliner} />}
              </span>

              <span className={styles.vacuum} data-mode={view.vacuum} style={{ '--vx': `${IOT_SPOTS.vacuum.x}%`, '--vy': `${IOT_SPOTS.vacuum.y}%` } as CSSProperties} aria-hidden="true">
                <img src={IOT_MEDIA.vacuum} alt="" draggable={false} loading="lazy" decoding="async" />
              </span>

              <svg className={styles.wires} viewBox="0 0 160 90" preserveAspectRatio="none" aria-hidden="true">
                {IOT_DEVICES.filter(device => active.has(device.id)).map(device => {
                  const from = view.away ? { x: 4, y: 96 } : hand;
                  const x1 = from.x * 1.6, y1 = from.y * 0.9, x2 = device.x * 1.6, y2 = device.y * 0.9;
                  const d = `M ${x1} ${y1} Q ${(x1 + x2) / 2} ${Math.min(y1, y2) - 14} ${x2} ${y2}`;
                  return (
                    <g key={`${view.count}-${device.id}`}>
                      <path className={styles.wireBase} d={d} />
                      <path className={styles.wirePulse} d={d} pathLength={100} />
                    </g>
                  );
                })}
              </svg>

              {view.mom && (
                <span className={styles.mom} style={{ left: `${view.momSpot.x}%`, top: `${view.momSpot.y}%` }} data-pose={view.mom}>
                  <img key={view.mom} src={IOT_MEDIA.mom[view.mom]} alt="" draggable={false} loading="lazy" decoding="async" />
                </span>
              )}
              {view.police && (
                <span className={styles.police} data-move={view.police}>
                  <img src={IOT_MEDIA.police} alt="" draggable={false} loading="lazy" decoding="async" />
                </span>
              )}
              {!view.away && view.pose !== 'recliner' && (
                <span className={styles.gddooni} style={{ left: `${view.spot.x}%`, top: `${view.spot.y}%`, width: `${poseWidth}%` }} data-pose={view.pose} data-facing={view.facing}>
                  <img key={`${view.pose}-${view.count}`} src={IOT_MEDIA.poses[view.pose]} alt="" draggable={false} loading="lazy" decoding="async" />
                </span>
              )}

              {IOT_DEVICES.map(device => {
                const Icon = ICONS[device.id];
                const isOn = isDeviceOn(device.id, c);
                return (
                  <button key={device.id} type="button" className={styles.device} style={{ left: `${device.x}%`, top: `${device.y}%` }}
                    data-on={isOn} data-active={active.has(device.id)} data-side={device.x > 68 ? 'left' : 'right'}
                    aria-label={tileLabel(device.id)} aria-pressed={device.id === 'light' ? undefined : isOn} onClick={() => toggle(device.id)}>
                    <span className={styles.dot}><Icon size={12} strokeWidth={2.4} aria-hidden="true" /></span>
                    <span className={styles.chip} aria-hidden="true"><b>{device.label}</b><small>{notice(device.id)}</small></span>
                  </button>
                );
              })}
            </div>

            <div className={styles.cctv} aria-hidden="true">
              <span className={styles.cctvLabel}><i />{view.nightVision ? 'IR 야간 감시 · 거실 카메라 01' : 'LIVE · 거실 카메라 01'}</span>
            </div>
            <div className={styles.siren} aria-hidden="true" />
            <div className={styles.alarmFlash} aria-hidden="true" />

            <div className={styles.outsideLayer} aria-hidden={!view.outside}>
              {(['subway', 'beach'] as const).map(place => (view.outside === place || (warm && art.outside.has(place))) &&
                <img key={place} className={styles.outsideImage} src={IOT_MEDIA.outside[place]} alt="" draggable={false} loading="lazy" fetchPriority="low" decoding="async" data-visible={view.outside === place} />)}
              {view.outside && (
                <>
                  <p className={styles.outsideTag}><MapPin size={13} aria-hidden="true" />{OUTSIDE_INFO[view.outside].label}</p>
                  {view.gddooni && <p key={view.gddooni} className={styles.outsideBubble} style={{ left: `${OUTSIDE_INFO[view.outside].bubble.x}%`, '--bubble-y': `${OUTSIDE_INFO[view.outside].bubble.y}%` } as CSSProperties}>{view.gddooni}</p>}
                </>
              )}
            </div>

            <div className={styles.overlay}>
              <p className={styles.clock}><b>{view.clock}</b><small>{view.manual ? 'MANUAL' : scene.mode}</small></p>
              {view.momSay || view.policeSay ? (
                <div className={styles.exchange}>
                  {view.policeSay && <p key={view.policeSay} className={`${styles.bubble} ${styles.policeBubble}`}>{view.policeSay}</p>}
                  {view.momSay && <p key={view.momSay} className={`${styles.bubble} ${styles.momBubble}`}>{view.momSay}</p>}
                  {speaking && <p key={view.gddooni} className={styles.bubble}>{view.gddooni}</p>}
                </div>
              ) : speaking && (
                <p key={`${view.gddooni}-${view.count}`} className={styles.bubble}
                  style={{ top: view.pose === 'recliner' ? '62%' : `calc(${head}% - 7px)` }}>
                  {view.gddooni}
                </p>
              )}
              {view.alert && <p key={view.alert} className={styles.alert} role="status"><Siren size={15} aria-hidden="true" />{view.alert}</p>}
              {view.away && !view.outside && (
                <p className={styles.pip}>
                  <img src={IOT_MEDIA.outside[view.pip]} alt="" draggable={false} loading="lazy" decoding="async" />
                  <span><b>그뚠이 · 외출 중</b><small>{OUTSIDE_INFO[view.pip].label}</small></span>
                </p>
              )}
              {view.away && !view.outside && view.packets.length > 0 && (
                <p key={`remote-${view.count}`} className={styles.remoteToast}><Smartphone size={13} aria-hidden="true" />원격 명령 전송 → {view.packets.map(id => IOT_DEVICES.find(device => device.id === id)?.short).join('·')} · 0.3초</p>
              )}
            </div>
          </div>
          <p key={view.jarvis ?? 'status'} className={styles.jarvis} data-rest={!view.jarvis}>
            <span className={styles.orb} aria-hidden="true"><Mic size={13} /></span>
            <span>
              <b>자비스</b><span className={styles.wave} aria-hidden="true"><i /><i /><i /><i /><i /><i /><i /></span>
              <em>{view.jarvis ?? `${control ? '직접 조작' : scene.label} · 기기 ${onCount}대 작동 중 · ${power.toFixed(1)} kW`}</em>
            </span>
          </p>
        </div>

        <div className={styles.phone} data-away={view.away}>
          <div className={styles.phoneScreen}>
            <p className={styles.statusBar}><b>{view.clock.replace(/^D\+\d+ /, '')}</b><span><Signal size={11} aria-hidden="true" /><Wifi size={11} aria-hidden="true" /><BatteryFull size={13} aria-hidden="true" /></span></p>
            <div className={styles.app}>
              <header className={styles.appHead}>
                <p><small>{view.away ? '외출 중 · 원격 연결됨' : '우리 집 · 거실'}</small><strong>그뚠홈</strong></p>
                <span className={styles.segment} role="group" aria-label="위치 선택">
                  <button type="button" aria-pressed={!view.away} onClick={() => setAway(false)}><House size={12} aria-hidden="true" />집 안</button>
                  <button type="button" aria-pressed={view.away} onClick={() => setAway(true)}><MapPin size={12} aria-hidden="true" />외출</button>
                </span>
              </header>

              <dl className={styles.stats}>
                <div><dt>온도</dt><dd>{view.hud.temp.toFixed(1)}°</dd></div>
                <div><dt>습도</dt><dd>{view.hud.hum}%</dd></div>
                <div data-level={co2Level}><dt>CO₂</dt><dd>{view.hud.co2}</dd></div>
                <div data-level={power >= 2.4 ? 'bad' : power >= 1.4 ? 'warn' : 'good'}><dt>전력</dt><dd>{power.toFixed(1)}<small>kW</small></dd></div>
              </dl>

              {view.manual ? (
                <div className={styles.presets} role="group" aria-label="빠른 모드">
                  {PRESETS.map(preset => {
                    const Icon = preset.icon;
                    return <button key={preset.id} type="button" onClick={() => applyPreset(preset)}><Icon size={15} aria-hidden="true" />{preset.label}</button>;
                  })}
                </div>
              ) : (
                <ol className={styles.routine} aria-label={`${scene.label} 루틴`}>
                  {scene.routine.map((item, index) => (
                    <li key={item} data-done={index < view.done}><span aria-hidden="true">{index < view.done ? <Check size={10} strokeWidth={3} /> : index + 1}</span>{item}</li>
                  ))}
                </ol>
              )}

              <div className={styles.tiles} role="group" aria-label="IoT 기기 직접 조작">
                {IOT_DEVICES.map(device => {
                  const Icon = ICONS[device.id];
                  const isOn = isDeviceOn(device.id, c);
                  return (
                    <button key={device.id} type="button" className={styles.tile} data-on={isOn} data-active={active.has(device.id)} data-selected={view.selected === device.id}
                      aria-pressed={device.id === 'light' ? undefined : isOn} aria-label={tileLabel(device.id)} onClick={() => toggle(device.id)}>
                      <span className={styles.tileIcon}><Icon size={16} strokeWidth={2.2} aria-hidden="true" /></span>
                      <strong>{device.short}</strong>
                      <small>{notice(device.id)}</small>
                      <i className={styles.switch} aria-hidden="true" />
                    </button>
                  );
                })}
              </div>

              <div className={styles.sheet} aria-label={`${selectedDevice.label} 상세 조작`} role="group">
                <p className={styles.sheetHead}><b>{selectedDevice.label}</b><small>{notice(selectedDevice.id)}</small></p>
                <DeviceControls id={selectedDevice.id} controls={c} onToggle={toggle} onUpdate={update} onPlayScene={onPlayScene} />
              </div>

              <div className={styles.appFoot}>
                <button type="button" onClick={() => setAll(true)}><PartyPopper size={14} aria-hidden="true" />모두 켜기</button>
                <button type="button" onClick={() => setAll(false)}><PowerOff size={14} aria-hidden="true" />모두 끄기</button>
                {view.manual && onResume && <button type="button" data-resume onClick={resume}><Play size={12} fill="currentColor" aria-hidden="true" />자동 시연</button>}
              </div>
              <p className={styles.appNote}>작동 중 {onCount} / {IOT_DEVICES.length} · 방 안의 동그라미를 눌러도 돼요</p>
            </div>
          </div>
        </div>
      </div>
    </figure>
  );
}

type ControlsProps = {
  id: IotDeviceId;
  controls: IotControls;
  onToggle: (id: IotDeviceId) => void;
  onUpdate: (id: IotDeviceId, patch: Partial<IotControls>, jarvis: string) => void;
  onPlayScene?: (index: number) => void;
};

const SECURE_SCENE = 5;

function DeviceControls({ id, controls: c, onToggle, onUpdate, onPlayScene }: ControlsProps) {
  if (id === 'recliner') {
    return (
      <div className={styles.chips} role="group" aria-label="리클라이너 모드">
        {(['up', 'recline', 'bed'] as const).map(mode => (
          <button key={mode} type="button" aria-pressed={c.recliner === mode}
            onClick={() => onUpdate('recliner', { recliner: mode }, mode === 'up' ? '리클라이너를 세웁니다.' : mode === 'recline' ? '등받이를 눕히고 발받침을 올립니다.' : '리클라이너를 침대로 바꿉니다.')}>
            {mode === 'up' ? '세우기' : mode === 'recline' ? '눕히기' : '침대'}
          </button>
        ))}
      </div>
    );
  }
  if (id === 'camera') {
    return (
      <>
        <div className={styles.chips} role="group" aria-label="보안 카메라">
          <button type="button" aria-pressed={c.camera} onClick={() => { if (!c.camera) onToggle('camera'); }}>녹화 켜기</button>
          <button type="button" aria-pressed={!c.camera} onClick={() => { if (c.camera) onToggle('camera'); }}>끄기</button>
        </div>
        {onPlayScene && <button type="button" className={styles.scenario} onClick={() => onPlayScene(SECURE_SCENE)}><ShieldAlert size={14} aria-hidden="true" />침입 상황 시연 보기</button>}
      </>
    );
  }
  if (id === 'light') {
    return (
      <>
        <div className={styles.chips} role="group" aria-label="조명 모드">
          {(['warm', 'cool', 'rgb', 'party', 'off'] as const).map(mode => (
            <button key={mode} type="button" aria-pressed={c.light === mode} data-light-chip={mode}
              onClick={() => onUpdate('light', { light: mode }, mode === 'off' ? '조명을 끕니다.' : `${LIGHT_NAMES[mode]} 조명으로 바꿉니다.`)}>{LIGHT_NAMES[mode].split(' ')[0]}</button>
          ))}
        </div>
        <label className={styles.slider}>
          <span>밝기 {c.brightness}%</span>
          <input type="range" min={10} max={100} step={5} value={c.brightness} disabled={c.light === 'off'}
            onChange={event => onUpdate('light', { brightness: Number(event.target.value) }, `조명 밝기를 ${event.target.value}%로 맞춥니다.`)} />
        </label>
      </>
    );
  }
  if (id === 'ac') {
    return (
      <>
        <div className={styles.chips} role="group" aria-label="에어컨 모드">
          {(['cool', 'heat', 'off'] as const).map(mode => (
            <button key={mode} type="button" aria-pressed={c.ac === mode}
              onClick={() => onUpdate('ac', { ac: mode, acTemp: mode === 'heat' && c.acTemp < 25 ? 26 : mode === 'cool' && c.acTemp > 26 ? 24 : c.acTemp }, mode === 'off' ? '에어컨을 끕니다.' : mode === 'cool' ? '냉방으로 전환합니다.' : '난방(온풍)으로 전환합니다.')}>
              {mode === 'cool' ? '냉방' : mode === 'heat' ? '난방' : '끄기'}
            </button>
          ))}
        </div>
        <div className={styles.stepper}>
          <button type="button" aria-label="온도 내리기" disabled={c.ac === 'off'} onClick={() => onUpdate('ac', { acTemp: Math.max(18, c.acTemp - 1) }, `설정 온도 ${Math.max(18, c.acTemp - 1)}°C`)}><Minus size={14} /></button>
          <b>{c.acTemp}°C</b>
          <button type="button" aria-label="온도 올리기" disabled={c.ac === 'off'} onClick={() => onUpdate('ac', { acTemp: Math.min(30, c.acTemp + 1) }, `설정 온도 ${Math.min(30, c.acTemp + 1)}°C`)}><Plus size={14} /></button>
        </div>
      </>
    );
  }
  if (id === 'speaker') {
    return (
      <label className={styles.slider}>
        <span>볼륨 {c.volume}</span>
        <input type="range" min={0} max={100} step={5} value={c.volume} disabled={!c.speaker}
          onChange={event => onUpdate('speaker', { volume: Number(event.target.value) }, `볼륨을 ${event.target.value}으로 맞춥니다.`)} />
      </label>
    );
  }
  if (id === 'tv') {
    return (
      <div className={styles.chips} role="group" aria-label="TV 화면">
        {(['movie', 'game', 'off'] as const).map(mode => (
          <button key={mode} type="button" aria-pressed={c.tv === mode}
            onClick={() => onUpdate('tv', { tv: mode }, mode === 'off' ? 'TV를 끕니다.' : mode === 'movie' ? '영화를 재생합니다.' : '게임 화면으로 바꿉니다.')}>
            {mode === 'movie' ? '영화' : mode === 'game' ? '게임' : '끄기'}
          </button>
        ))}
      </div>
    );
  }
  const on = isDeviceOn(id, c);
  const labels: Partial<Record<IotDeviceId, [string, string]>> = {
    curtain: ['열기', '닫기'], vacuum: ['청소 시작', '충전대로'], recliner: ['눕히기', '세우기'], desk: ['스탠딩', '앉기'], fridge: ['문 열기', '문 닫기'],
  };
  const [onLabel, offLabel] = labels[id] ?? ['켜기', '끄기'];
  return (
    <div className={styles.chips} role="group" aria-label="전원">
      <button type="button" aria-pressed={on} onClick={() => { if (!on) onToggle(id); }}>{onLabel}</button>
      <button type="button" aria-pressed={!on} onClick={() => { if (on) onToggle(id); }}>{offLabel}</button>
    </div>
  );
}

function point(spot: { x: number; y: number }): CSSProperties {
  return { left: `${spot.x}%`, top: `${spot.y}%` };
}

function box(spot: { x: number; y: number; w: number; h: number }): CSSProperties {
  return { left: `${spot.x}%`, top: `${spot.y}%`, width: `${spot.w}%`, height: `${spot.h}%` };
}

// 방 전체 그림을 상자 크기에 맞춰 잘라 보여 준다.
function crop(spot: { x: number; y: number; w: number; h: number }): CSSProperties {
  return { left: `${(-spot.x / spot.w) * 100}%`, top: `${(-spot.y / spot.h) * 100}%`, width: `${(100 / spot.w) * 100}%`, height: `${(100 / spot.h) * 100}%` };
}
