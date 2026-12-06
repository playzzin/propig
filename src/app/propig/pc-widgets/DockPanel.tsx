import {
  Activity, AppWindow, ArrowUpRight, Blocks, Bot, ChartNoAxesCombined, Cloud, Download, ExternalLink, Folder, FolderOpen,
  Globe, Grid2X2, Keyboard, LayoutGrid, MessageCircle, Monitor, PanelBottom, Settings, Sparkles, SquareTerminal, type LucideIcon,
} from 'lucide-react';
import type { PcDockItem } from './pcSnapshot';
import { PanelHeading } from './DevicePanelControls';
import styles from './DevicePanels.module.css';

type ActionProps = { onAction?: (id: string) => void };
type Shortcut = { id: string; label: string; icon: LucideIcon; url?: string; part?: PcDockItem['part'] };
const drive: Shortcut = { id: 'drive', label: 'Google Drive', icon: Cloud, url: 'https://drive.google.com/drive/my-drive' };
const webShortcuts: Shortcut[] = [
  { id: 'chatgpt', label: 'ChatGPT', icon: Bot, url: 'https://chatgpt.com/' },
  { id: 'gemini', label: 'Gemini', icon: Sparkles, url: 'https://gemini.google.com/' },
];
const appShortcuts: Shortcut[] = [
  { id: 'chrome', label: 'Chrome', icon: Globe },
  { id: 'codex', label: 'Codex', icon: SquareTerminal },
  { id: 'claude', label: 'Claude', icon: MessageCircle },
  { id: 'antigravity', label: 'Antigravity', icon: Blocks },
  { id: 'kakaotalk', label: '카카오톡', icon: MessageCircle },
];
const pcShortcuts: Shortcut[] = [
  { id: 'explorer', label: '파일 탐색기', icon: Folder },
  { id: 'workspace', label: '작업 폴더', icon: FolderOpen },
  { id: 'downloads', label: '다운로드', icon: Download },
  { id: 'ai-panel', label: 'AI 사용량 패널', icon: ChartNoAxesCombined },
  { id: 'task-manager', label: '작업 관리자', icon: Activity },
  { id: 'windows-settings', label: 'Windows 설정', icon: Settings },
  { id: 'taskbar', label: '작업 표시줄 자동 숨김 전환', icon: PanelBottom },
  { id: 'taskbar-all', label: '작업 표시줄 항상 표시', icon: Monitor },
  { id: 'mira-controls', label: 'MiraBox 컨트롤', icon: Keyboard },
];

const dockIcons = new Map([...webShortcuts, drive, ...appShortcuts, ...pcShortcuts].map(item => [item.id, item.icon]));
const kindIcons = {web: Globe, app: AppWindow, folder: Folder, tool: Settings};

function ShortcutGrid({ items, onAction, desktop = false }: { items: Shortcut[]; desktop?: boolean } & ActionProps) {
  return (
    <div className={styles.shortcutGrid}>
      {items.map(({ id, label, icon: Icon, url, part }) => {
        const content = <><Icon size={17} aria-hidden="true" /><span>{label}</span></>;
        return url && !desktop ? (
          <a key={id} className={styles.shortcut} href={url} target="_blank" rel="noopener noreferrer" aria-label={`${label} 새 창에서 열기`}>
            {content}<ExternalLink className={styles.external} size={12} aria-hidden="true" />
          </a>
        ) : (
          <button key={id} type="button" className={styles.shortcut} data-widget-part={part} disabled={!onAction} onClick={() => onAction?.(id)}>{content}</button>
        );
      })}
    </div>
  );
}

export function DockPanel({ onAction, desktop = false, waiting, result, items, onEdit }: ActionProps & {
  desktop?: boolean; waiting?: boolean; result?: string; items?: PcDockItem[] | null; onEdit?: () => void;
}) {
  const launch = waiting ? undefined : onAction;
  const ordered = desktop && items ? items.map(item => ({
    ...item, icon: dockIcons.get(item.id) ?? kindIcons[item.kind],
  })) : null;
  const web = desktop ? webShortcuts : [...webShortcuts, drive];
  const tools = desktop ? [drive, ...pcShortcuts] : pcShortcuts;
  return (
    <section className={styles.panel} aria-label="바로가기">
      <div className={styles.headingRow}>
        <PanelHeading icon={LayoutGrid} title="바로가기" />
        {desktop && onEdit
          ? <button type="button" className={styles.textButton} disabled={waiting} onClick={onEdit}>바로가기 편집</button>
          : <button type="button" className={styles.textButton} disabled={!launch} onClick={() => launch?.('dock-controls')}>
              PC 도크 열기 <ArrowUpRight size={14} aria-hidden="true" />
            </button>}
      </div>
      {(waiting || result) && <p className={styles.notice} role="status">{result || 'Windows에 요청하는 중…'}</p>}
      {ordered ? <ShortcutGrid items={ordered} desktop onAction={launch && (id => launch('dock-item/' + id))} /> : <>
      <div className={styles.block} data-widget-part="web-shortcuts">
        <div className={styles.blockHeading}><h3>웹 서비스</h3></div>
        <ShortcutGrid items={web} onAction={launch} desktop={desktop} />
      </div>
      <div className={styles.block} data-widget-part="app-shortcuts">
        <div className={styles.blockHeading}><h3><AppWindow size={15} aria-hidden="true" /> Windows 앱</h3></div>
        {!desktop && <p className={styles.notice}>PC 바로가기는 설치한 ProPig Windows 앱에서 실행 여부를 확인합니다.</p>}
        <ShortcutGrid items={appShortcuts} onAction={launch} />
      </div>
      <div className={styles.block} data-widget-part="tool-shortcuts">
        <div className={styles.blockHeading}><h3><Grid2X2 size={15} aria-hidden="true" /> 폴더와 도구</h3></div>
        <ShortcutGrid items={tools} onAction={launch} desktop={desktop} />
      </div>
      </>}
    </section>
  );
}
