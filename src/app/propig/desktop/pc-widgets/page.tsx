'use client';

import { DesktopSession } from '@/components/desktop/DesktopSession';
import { useSyncExternalStore } from 'react';
import PcWidgetBoard, { DeckLauncher, RetiredDeckNotice } from '../../pc-widgets/PcWidgetBoard';
import { findGeuttunDeck, isRetiredDeck } from '../../pc-widgets/pcSnapshot';
import { CalendarPanel } from '../../pc-widgets/ClockCalendar';
import { WeatherPanel } from '../../pc-widgets/WeatherPanel';
import styles from '../../pc-widgets/PcWidgetBoard.module.css';

const subscribe = () => () => {};
const readPanel = () => {
  const params = new URLSearchParams(window.location.search);
  const id = params.get('panel');
  if (isRetiredDeck(id)) return 'retired';
  const publicPanel = params.get('public');
  if (publicPanel === 'clock' || publicPanel === 'calendar') return publicPanel;
  return findGeuttunDeck(id)?.id ?? '';
};
const hydrating = () => null;

export default function DesktopPcWidgetsPage() {
  const panel = useSyncExternalStore<string | null>(subscribe, readPanel, hydrating);
  if (panel === null) return null;
  if (panel === 'retired') return <RetiredDeckNotice/>;
  if (panel === 'clock' || panel === 'calendar')
    return <main className={styles.board} data-compact>{panel === 'clock' ? <WeatherPanel externalLinks={false}/> : <CalendarPanel/>}</main>;
  const deck = findGeuttunDeck(panel);
  if (deck) return <main className={styles.board} data-compact><DeckLauncher deck={deck}/></main>;
  return <DesktopSession>{({requestId}) => <PcWidgetBoard requestId={requestId}/>}</DesktopSession>;
}
