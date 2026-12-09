'use client';

import { useEffect, useReducer, useRef, useState, useSyncExternalStore } from 'react';
import { doc, onSnapshot, setDoc } from 'firebase/firestore';
import { Droplet, MapPin, RefreshCw } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { db } from '@/firebase/config';
import { CalendarPanel, ClockFace } from './ClockCalendar';
import {
  describeForecast, forecastCacheKey, forecastCities, forecastHour, forecastIsFresh, koreanDate,
  loadForecast, readCachedForecast, startOfKoreanDay, type ForecastCity, type WeatherForecast, type WeatherIcon,
} from './forecast';
import styles from './WeatherPanel.module.css';

const preference = 'propig.pc-widgets.weather.station.v1';
const preferenceChanged = 'propig-weather-station';
const temporaryCities = new Map<string, ForecastCity>();
const serverCity = () => null;
function selectedCity(key: string) {
  const temporary = temporaryCities.get(key);
  if (temporary) return temporary;
  try {
    const station = window.localStorage.getItem(key);
    return forecastCities.find(city => city.station === station) ?? forecastCities[0];
  } catch { return forecastCities[0]; }
}
function storeCity(key: string, city: ForecastCity) {
  try {
    window.localStorage.setItem(key, city.station);
    temporaryCities.delete(key);
  } catch { temporaryCities.set(key, city); }
  window.dispatchEvent(new Event(preferenceChanged));
}
function subscribeCity(changed: () => void) {
  const stored = (event: StorageEvent) => {
    if (event.key === null || event.key.startsWith(preference)) changed();
  };
  window.addEventListener('storage', stored);
  window.addEventListener(preferenceChanged, changed);
  return () => {
    window.removeEventListener('storage', stored);
    window.removeEventListener(preferenceChanged, changed);
  };
}

type Status = 'loading' | 'ready' | 'offline' | 'error';
type Reading = { forecast: WeatherForecast | null; now: number | null; status: Status };
const initialReading: Reading = { forecast: null, now: null, status: 'loading' };

function useCityWeather(city: ForecastCity | null) {
  const [reading, setReading] = useState(initialReading);
  const [refreshCount, refresh] = useReducer((count: number) => count + 1, 0);
  useEffect(() => {
    if (!city) return;
    const station = city;
    let active = true;
    let running = false;
    let retry = false;
    let timer: number | undefined;
    async function update(manual = false) {
      window.clearTimeout(timer);
      if (!active || document.hidden || running) return;
      running = true;
      let forecast = readCachedForecast(station);
      let status: Status = 'ready';
      if (navigator.onLine === false) {
        status = 'offline';
      } else if (manual || retry || !forecast || !forecastIsFresh(forecast, Date.now())) {
        setReading({ forecast, now: Date.now(), status: 'loading' });
        try {
          forecast = await loadForecast(station, manual || retry);
          retry = false;
        } catch {
          retry = true;
          forecast = readCachedForecast(station);
          status = navigator.onLine ? 'error' : 'offline';
        }
      }
      running = false;
      if (!active) return;
      const now = Date.now();
      setReading({ forecast, now, status });
      if (document.hidden) return;
      const nextHour = (Math.floor(now / forecastHour) + 1) * forecastHour;
      const retryAt = status === 'ready' && forecast ? forecast.fetchedAt + forecastHour : now + 15 * 60_000;
      timer = window.setTimeout(recheck, Math.max(1_000, Math.min(nextHour, retryAt) - now));
    }
    function recheck() { void update(); }
    function stored(event: StorageEvent) {
      if (event.key === forecastCacheKey(station)) recheck();
    }
    queueMicrotask(() => { void update(refreshCount > 0); });
    document.addEventListener('visibilitychange', recheck);
    window.addEventListener('online', recheck);
    window.addEventListener('offline', recheck);
    window.addEventListener('storage', stored);
    return () => {
      active = false;
      window.clearTimeout(timer);
      document.removeEventListener('visibilitychange', recheck);
      window.removeEventListener('online', recheck);
      window.removeEventListener('offline', recheck);
      window.removeEventListener('storage', stored);
    };
  }, [city, refreshCount]);
  return { ...reading, refresh };
}

const symbols: Record<WeatherIcon | 'unknown', [label: string, artwork: string]> = {
  'clear-day': ['맑음', 'clear-day'], 'clear-night': ['맑음', 'clear-night'],
  'partly-cloudy-day': ['구름 조금', 'partly-cloudy-day'], 'partly-cloudy-night': ['구름 조금', 'partly-cloudy-night'],
  cloudy: ['흐림', 'overcast'], fog: ['안개', 'fog'], wind: ['바람', 'wind'], rain: ['비', 'rain'],
  sleet: ['진눈깨비', 'sleet'], snow: ['눈', 'snow'], hail: ['우박', 'hail'],
  thunderstorm: ['뇌우', 'thunderstorms-rain'], unknown: ['예보 없음', 'not-available'],
};
function Sky({ code }: { code?: WeatherIcon | null }) {
  const [label, artwork] = symbols[code ?? 'unknown'];
  return <span className={styles.sky} role="presentation" title={label}>
    <img src={`/widgets/weather/${artwork}.png`} alt={label} width={32} height={32} />
  </span>;
}
const degrees = (value: number | null) => value === null ? '—' : Math.round(value) + '°';
const dateLabel = new Intl.DateTimeFormat('ko-KR', { timeZone: 'Asia/Seoul', year: 'numeric', month: 'long', day: 'numeric', weekday: 'long' });
const dayLabel = new Intl.DateTimeFormat('ko-KR', { timeZone: 'Asia/Seoul', weekday: 'short' });
const stamp = new Intl.DateTimeFormat('ko-KR', {
  timeZone: 'Asia/Seoul', year: 'numeric', month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
});

function forecastStatus(status: Status, saved: boolean) {
  switch (status) {
    case 'loading': return saved ? '예보를 갱신하는 중입니다.' : '예보를 불러오는 중입니다.';
    case 'offline': return saved ? '오프라인 · 저장된 예보' : '오프라인입니다. 저장된 예보가 없습니다.';
    case 'error': return saved ? '갱신 실패 · 저장된 예보' : '예보를 불러오지 못했습니다. 저장된 예보가 없습니다.';
    case 'ready': return '';
  }
}

function ForecastUpdate({ forecast, status, refresh }: { forecast: WeatherForecast | null; status: Status; refresh: () => void }) {
  const message = forecastStatus(status, !!forecast);
  const retry = status === 'offline' || status === 'error';
  const action = retry ? '예보 다시 시도' : '날씨 새로고침';
  return (
    <div className={`${styles.forecastUpdate} ${styles.weatherInfo}`}>
      <p className={styles.status} role="status">
        {message && <span>{message}</span>}
        {forecast && <span>마지막 갱신 <time dateTime={new Date(forecast.fetchedAt).toISOString()}>{stamp.format(forecast.fetchedAt)}</time> KST</span>}
      </p>
      <button type="button" className={styles.refresh} aria-disabled={status === 'loading'}
        aria-label={action} title={action} onClick={status === 'loading' ? undefined : refresh}>
        <RefreshCw size={15} aria-hidden="true" />
        {retry && '다시 시도'}
      </button>
    </div>
  );
}

const readingNames = { high: '최고 기온', low: '최저 기온', rain: '최대 강수확률' };

function ForecastValue({ kind, value }: { kind: keyof typeof readingNames; value: number | null }) {
  const reading = value === null ? '—' : Math.round(value) + (kind === 'rain' ? '%' : '°');
  const description = readingNames[kind] + ' ' + (value === null ? '자료 없음' : reading);
  return <span className={styles[kind]} title={description}>
    <span className={styles.srOnly}>{description}</span>
    {kind === 'rain' && <Droplet aria-hidden="true" />}
    <span data-reading={kind} aria-hidden="true">{reading}</span>
  </span>;
}

function WeatherCard({ city, externalLinks, choose, syncMessage }: {
  city: ForecastCity | null; externalLinks: boolean; choose: (station: string) => void; syncMessage: string;
}) {
  const { forecast, now, status, refresh } = useCityWeather(city);
  const view = now === null ? null : describeForecast(forecast, now);
  const current = view?.current;
  const today = now === null ? null : startOfKoreanDay(now);
  const weekLabel = view?.archived ? '저장된 7일 예보' : '7일 예보';
  const currentLabel = !current || now === null ? '현재 날씨' : current.time > now ? '다음 예보'
    : now - current.time >= forecastHour ? '마지막 예보' : '현재 시각 예보';
  return (
    <section className={styles.panel} aria-label="시계와 날씨">
      <div className={styles.overview}>
        <ClockFace />
        <div className={styles.weatherHead}>
          <div className={styles.controls}>
            <label className={styles.cityPicker}>
              <MapPin aria-hidden="true" />
              <select className={styles.city} aria-label="예보 지역" value={(city ?? forecastCities[0]).station}
                onChange={event => choose(event.target.value)}>
                {forecastCities.map(item => <option key={item.station} value={item.station}>{item.name}</option>)}
              </select>
            </label>
          </div>
          <div className={styles.current} data-widget-part="weather" role="group" aria-label={currentLabel}>
            <Sky code={current?.icon} />
            <div className={styles.conditions}>
              <strong className={styles.temperature} aria-label={'예보 기온 ' + (current?.temperature == null ? '자료 없음' : degrees(current.temperature))}>
                {degrees(current?.temperature ?? null)}
              </strong>
              <span aria-hidden="true">{symbols[current?.icon ?? 'unknown'][0]}</span>
            </div>
          </div>
          {current && currentLabel !== '현재 시각 예보' &&
            <small className={styles.stale} data-widget-part="weather">{currentLabel}</small>}
        </div>
      </div>
      <section className={styles.forecast} data-widget-part="forecast" aria-label="주간 날씨">
        <div className={styles.weekHeading}>
          <h3>{weekLabel}</h3><span>최고 / 최저 · °C</span>
        </div>
        <ol className={styles.week} aria-label={weekLabel} aria-busy={!view}>
          {view?.days.map(entry => {
            const iso = koreanDate(entry.date);
            const isToday = entry.date === today;
            return <li key={iso} className={styles.day} data-today={isToday || undefined}>
              <time dateTime={iso} aria-current={isToday ? 'date' : undefined} aria-label={dateLabel.format(entry.date)}>
                <b>{isToday ? '오늘' : dayLabel.format(entry.date)}</b>
                <span className={styles.dayDate}><span className={styles.month}>{Number(iso.slice(5, 7))}/</span>{Number(iso.slice(8))}</span>
              </time>
              <Sky code={entry.icon} />
              <div className={styles.extremes}>
                <ForecastValue kind="high" value={entry.high} /><span className={styles.slash} aria-hidden="true">/</span>
                <ForecastValue kind="low" value={entry.low} />
              </div>
              <ForecastValue kind="rain" value={entry.rain} />
            </li>;
          })}
        </ol>
      </section>
      {syncMessage && <p className={styles.status} role="status">{syncMessage}</p>}
      <footer className={styles.weatherInfo}>
        <ForecastUpdate forecast={forecast} status={status} refresh={refresh} />
        <details className={styles.info}>
          <summary>예보 정보</summary>
          {current && <p data-widget-part="weather">{currentLabel} <time dateTime={new Date(current.time).toISOString()}>{stamp.format(current.time)}</time> KST</p>}
          <p data-widget-part="forecast">낮 예보는 정오에 가장 가까운 시각 기준입니다. 최고·최저는 제공된 시간별 기온으로 계산했습니다. 강수확률은 1·6시간 예보 중 가장 높은 값입니다.</p>
          <p>{externalLinks ? <>
            <a href="https://www.dwd.de/EN/service/legal_notice/legal_notice.html" target="_blank" rel="noreferrer">독일 기상청(DWD)</a>
            {' · '}<a href="https://brightsky.dev/" target="_blank" rel="noreferrer">Bright Sky</a>
            {' · '}<a href="https://creativecommons.org/licenses/by/4.0/" target="_blank" rel="noreferrer">CC BY 4.0</a>
          </> : '독일 기상청(DWD) · Bright Sky · CC BY 4.0 (creativecommons.org/licenses/by/4.0/)'}</p>
        </details>
      </footer>
    </section>
  );
}

function CityPreference({ uid, externalLinks }: { uid?: string; externalLinks: boolean }) {
  const key = uid ? preference + '.user.' + encodeURIComponent(uid) : preference;
  const city = useSyncExternalStore<ForecastCity | null>(subscribeCity, () => selectedCity(key), serverCity);
  const pending = useRef<{ city: ForecastCity; previous: ForecastCity; failed: boolean } | null>(null);
  const [syncMessage, setSyncMessage] = useState('');

  useEffect(() => {
    if (!uid) return;
    let active = true;
    const ref = doc(db, 'users', uid, 'pcWidgetSettings', 'weather');
    const unsubscribe = onSnapshot(ref, snapshot => {
      if (!active) return;
      const station = snapshot.get('station');
      const remote = forecastCities.find(item => item.station === station);
      if (!remote) return;
      const intent = pending.current;
      if (intent && !intent.failed) {
        if (remote !== intent.city) intent.previous = remote;
        return;
      }
      // Firestore can emit the previous value when a write fails. Keep the local choice
      // in that case, but still accept a subsequent change made on another device.
      if (intent && remote === intent.previous) return;
      pending.current = null;
      storeCity(key, remote);
      setSyncMessage('');
    }, () => {
      if (active) setSyncMessage('계정의 예보 지역을 불러오지 못했습니다. 이 기기의 설정을 사용합니다.');
    });
    return () => {
      active = false;
      pending.current = null;
      unsubscribe();
    };
  }, [uid, key]);

  function choose(station: string) {
    const choice = forecastCities.find(item => item.station === station);
    if (!choice) return;
    const previous = selectedCity(key);
    storeCity(key, choice);
    if (!uid) return;
    setSyncMessage('');
    const intent = { city: choice, previous, failed: false };
    pending.current = intent;
    const ref = doc(db, 'users', uid, 'pcWidgetSettings', 'weather');
    void setDoc(ref, { station }, { merge: true }).then(() => {
      if (pending.current === intent) pending.current = null;
    }).catch(() => {
      if (pending.current === intent) {
        intent.failed = true;
        setSyncMessage('계정에 예보 지역을 저장하지 못했습니다. 이 기기에서는 선택한 지역을 사용합니다.');
      }
    });
  }
  return <WeatherCard key={city?.station ?? 'initial'} city={city} externalLinks={externalLinks} choose={choose} syncMessage={syncMessage} />;
}

export function WeatherPanel({ externalLinks = true }: { externalLinks?: boolean }) {
  const { currentUser } = useAuth();
  const uid = currentUser?.uid;
  return (
    <section className={styles.widget} aria-label="시계·날씨·달력">
      <CityPreference key={uid ? 'user.' + uid : 'guest'} uid={uid} externalLinks={externalLinks} />
      <CalendarPanel integrated />
    </section>
  );
}
