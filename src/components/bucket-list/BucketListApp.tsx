'use client';

import React, { useEffect, useMemo, useRef, useState } from 'react';
import styled, { css } from 'styled-components';
import { toast } from 'sonner';
import Swal from 'sweetalert2';
import {
  CalendarDays,
  Check,
  ChevronDown,
  ChevronUp,
  Circle,
  Compass,
  Edit3,
  Flag,
  HeartPulse,
  Hourglass,
  Loader2,
  LogIn,
  Map,
  Mountain,
  Palette,
  PartyPopper,
  PiggyBank,
  Plus,
  RefreshCcw,
  Settings2,
  Sparkles,
  Target,
  Trash2,
  TrendingUp,
  Trophy,
  Users,
  X,
  type LucideIcon,
} from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { auth, ensureFirestorePersistence } from '@/firebase/config';
import {
  bucketListService,
  type BucketCategory,
  type BucketCategoryOption,
  type BucketListDraft,
  type BucketListItem,
  type BucketStatus,
} from '@/services/bucketListService';

type FilterKey = 'all' | BucketStatus;
type CategoryFilterKey = 'all' | BucketCategory;

interface CategoryMeta {
  label: string;
  icon: LucideIcon;
  color: string;
}

interface StatusMeta {
  label: string;
  hint: string;
  icon: LucideIcon;
}

const CATEGORY_META: Record<string, CategoryMeta> = {
  travel: { label: '여행', icon: Mountain, color: '#0284c7' },
  growth: { label: '성장', icon: Sparkles, color: '#ca8a04' },
  career: { label: '커리어', icon: TrendingUp, color: '#059669' },
  relationship: { label: '관계', icon: Users, color: '#e11d48' },
  wealth: { label: '자산', icon: PiggyBank, color: '#7c3aed' },
  health: { label: '건강', icon: HeartPulse, color: '#0891b2' },
  creative: { label: '창작', icon: Palette, color: '#ea580c' },
};

const CATEGORY_COLORS = ['#0284c7', '#059669', '#ca8a04', '#e11d48', '#7c3aed', '#0891b2', '#ea580c'];

const STATUS_META: Record<BucketStatus, StatusMeta> = {
  planned: { label: '계획', hint: '언젠가 현실로 만들 일', icon: Circle },
  progress: { label: '진행', hint: '지금 움직이는 목표', icon: Compass },
  done: { label: '달성', hint: '기록으로 남긴 순간', icon: Check },
};

interface ResolvedCategoryMeta extends CategoryMeta {
  ink: string;
}

interface Tone {
  dot: string;
  ink: string;
  soft: string;
  border: string;
}

/** 상태 색: 웹 카드와 그뚠뎃 위젯(NativeBucket.cs)이 같은 의미로 쓴다. 계획=회색, 진행=하늘, 달성=초록. */
const STATUS_TONE: Record<BucketStatus, Tone> = {
  planned: { dot: '#94a3b8', ink: '#cbd5e1', soft: 'rgba(148, 163, 184, 0.14)', border: 'rgba(148, 163, 184, 0.38)' },
  progress: { dot: '#38bdf8', ink: '#7dd3fc', soft: 'rgba(56, 189, 248, 0.15)', border: 'rgba(56, 189, 248, 0.45)' },
  done: { dot: '#22c55e', ink: '#86efac', soft: 'rgba(34, 197, 94, 0.15)', border: 'rgba(34, 197, 94, 0.45)' },
};

const STATUS_FLOW: BucketStatus[] = ['planned', 'progress', 'done'];
const STATUS_BAR_ORDER: BucketStatus[] = ['done', 'progress', 'planned'];
const STATUS_GROUP_ORDER: BucketStatus[] = ['progress', 'planned', 'done'];
const STATUS_GROUP_TITLE: Record<BucketStatus, string> = {
  progress: '진행 중',
  planned: '계획',
  done: '이룬 목표',
};

const FILTERS: { key: FilterKey; label: string }[] = [
  { key: 'all', label: '전체' },
  { key: 'planned', label: '계획' },
  { key: 'progress', label: '진행' },
  { key: 'done', label: '달성' },
];

function clamp01(value: number): number {
  return Math.min(1, Math.max(0, value));
}

function toHexChannel(value: number): string {
  return Math.round(Math.min(255, Math.max(0, value))).toString(16).padStart(2, '0');
}

function hslToRgb(hue: number, saturation: number, lightness: number): { r: number; g: number; b: number } {
  const chroma = (1 - Math.abs(2 * lightness - 1)) * saturation;
  const huePrime = hue / 60;
  const x = chroma * (1 - Math.abs((huePrime % 2) - 1));
  const match = lightness - chroma / 2;

  let r = 0;
  let g = 0;
  let b = 0;

  if (huePrime >= 0 && huePrime < 1) {
    r = chroma;
    g = x;
  } else if (huePrime < 2) {
    r = x;
    g = chroma;
  } else if (huePrime < 3) {
    g = chroma;
    b = x;
  } else if (huePrime < 4) {
    g = x;
    b = chroma;
  } else if (huePrime < 5) {
    r = x;
    b = chroma;
  } else {
    r = chroma;
    b = x;
  }

  return {
    r: (r + match) * 255,
    g: (g + match) * 255,
    b: (b + match) * 255,
  };
}

function strengthenCategoryColor(color: string): string {
  return toneCategoryColor(color, (saturation, lightness) => ({
    saturation: Math.max(saturation, 0.76),
    lightness: Math.min(Math.max(clamp01(lightness), 0.34), 0.46),
  }));
}

/** 어두운 카드 위 글자로 읽히도록 같은 색상을 밝게 만든다. */
function lightenCategoryColor(color: string): string {
  return toneCategoryColor(color, (saturation) => ({ saturation: Math.max(saturation, 0.7), lightness: 0.76 }));
}

function toneCategoryColor(
  color: string,
  adjust: (saturation: number, lightness: number) => { saturation: number; lightness: number },
): string {
  const match = /^#?([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(color.trim());
  if (!match) return color;

  const rawHex = match[1];
  const hex = rawHex.length === 3
    ? rawHex.split('').map((char) => `${char}${char}`).join('')
    : rawHex;
  const r = Number.parseInt(hex.slice(0, 2), 16) / 255;
  const g = Number.parseInt(hex.slice(2, 4), 16) / 255;
  const b = Number.parseInt(hex.slice(4, 6), 16) / 255;
  const max = Math.max(r, g, b);
  const min = Math.min(r, g, b);
  const delta = max - min;
  const lightness = (max + min) / 2;
  const saturation = delta === 0 ? 0 : delta / (1 - Math.abs(2 * lightness - 1));

  let hue = 0;
  if (delta !== 0) {
    if (max === r) {
      hue = 60 * (((g - b) / delta) % 6);
    } else if (max === g) {
      hue = 60 * ((b - r) / delta + 2);
    } else {
      hue = 60 * ((r - g) / delta + 4);
    }
  }
  if (hue < 0) hue += 360;

  const next = adjust(saturation, lightness);
  const { r: nextR, g: nextG, b: nextB } = hslToRgb(hue, next.saturation, next.lightness);

  return `#${toHexChannel(nextR)}${toHexChannel(nextG)}${toHexChannel(nextB)}`;
}

interface ResetConfirmOptions {
  title: string;
  html: string;
  inputText: string;
  confirmButtonText: string;
  confirmButtonColor?: string;
}

async function confirmResetAction({
  title,
  html,
  inputText,
  confirmButtonText,
  confirmButtonColor = '#ff7a59',
}: ResetConfirmOptions): Promise<boolean> {
  const result = await Swal.fire({
    title,
    html,
    icon: 'warning',
    input: 'text',
    inputLabel: `실행하려면 아래에 "${inputText}"를 입력하세요.`,
    inputPlaceholder: inputText,
    inputValidator: (value) => (value?.trim() === inputText ? undefined : `"${inputText}"라고 입력해야 실행됩니다.`),
    showCancelButton: true,
    confirmButtonText,
    cancelButtonText: '취소',
    background: '#101820',
    color: '#eef5f0',
    confirmButtonColor,
    cancelButtonColor: '#596774',
  });

  return result.isConfirmed;
}

function createEmptyDraft(category: BucketCategory = ''): BucketListDraft {
  return {
    title: '',
    note: '',
    category,
    priority: 'medium',
    targetDate: '',
  };
}

const emptyDraft: BucketListDraft = createEmptyDraft();

type DDayTone = 'none' | 'upcoming' | 'today' | 'overdue' | 'done';

const DDAY_TONE: Record<DDayTone, Omit<Tone, 'dot'>> = {
  none: { ink: 'rgba(203, 213, 225, 0.8)', soft: 'rgba(255, 255, 255, 0.05)', border: 'rgba(255, 255, 255, 0.14)' },
  upcoming: { ink: '#7dd3fc', soft: 'rgba(56, 189, 248, 0.14)', border: 'rgba(56, 189, 248, 0.42)' },
  today: { ink: '#fef3c7', soft: 'rgba(250, 204, 21, 0.2)', border: 'rgba(250, 204, 21, 0.6)' },
  overdue: { ink: '#fda4af', soft: 'rgba(251, 113, 133, 0.15)', border: 'rgba(251, 113, 133, 0.52)' },
  done: { ink: '#86efac', soft: 'rgba(52, 211, 153, 0.14)', border: 'rgba(52, 211, 153, 0.42)' },
};
const DAY_IN_MS = 24 * 60 * 60 * 1000;

function formatDate(value: string): string {
  if (!value) return '날짜 미정';
  const date = new Date(`${value}T00:00:00`);
  if (Number.isNaN(date.getTime())) return '날짜 미정';
  return new Intl.DateTimeFormat('ko-KR', { month: 'long', day: 'numeric' }).format(date);
}

function parseDateOnly(value: string): Date | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
  if (!match) return null;

  const [, year, month, day] = match;
  const parsed = new Date(Number(year), Number(month) - 1, Number(day));
  if (parsed.getFullYear() !== Number(year) || parsed.getMonth() !== Number(month) - 1 || parsed.getDate() !== Number(day)) {
    return null;
  }

  return parsed;
}

function getLocalDayIndex(date: Date): number {
  return Math.round(Date.UTC(date.getFullYear(), date.getMonth(), date.getDate()) / DAY_IN_MS);
}

function getDDayInfo(targetDate: string, status: BucketStatus): { label: string; tone: DDayTone; ariaLabel: string } {
  const parsedTargetDate = parseDateOnly(targetDate);
  if (!parsedTargetDate) {
    return { label: 'D-DAY 미정', tone: 'none', ariaLabel: 'D-DAY 날짜 미정' };
  }

  const today = new Date();
  const diffDays = getLocalDayIndex(parsedTargetDate) - getLocalDayIndex(today);
  const completed = status === 'done';

  if (diffDays === 0) {
    return {
      label: 'D-DAY',
      tone: completed ? 'done' : 'today',
      ariaLabel: completed ? '오늘 목표일, 달성 완료' : '오늘이 목표일',
    };
  }

  if (diffDays > 0) {
    return {
      label: `D-${diffDays}`,
      tone: completed ? 'done' : 'upcoming',
      ariaLabel: completed ? `목표일까지 ${diffDays}일 남은 상태로 달성 완료` : `목표일까지 ${diffDays}일 남음`,
    };
  }

  const overdueDays = Math.abs(diffDays);
  return {
    label: `D+${overdueDays}`,
    tone: completed ? 'done' : 'overdue',
    ariaLabel: completed ? `목표일에서 ${overdueDays}일 지난 뒤 달성 완료` : `목표일에서 ${overdueDays}일 지남`,
  };
}

function getProgress(items: BucketListItem[]): number {
  if (items.length === 0) return 0;
  return Math.round((items.filter((item) => item.status === 'done').length / items.length) * 100);
}

function sortItems(items: BucketListItem[]): BucketListItem[] {
  const statusWeight: Record<BucketStatus, number> = { progress: 0, planned: 1, done: 2 };

  return [...items].sort((a, b) => {
    if (statusWeight[a.status] !== statusWeight[b.status]) return statusWeight[a.status] - statusWeight[b.status];
    return new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime();
  });
}

export function BucketListApp() {
  const { currentUser } = useAuth();
  return <BucketListAccount key={currentUser?.uid ?? 'guest'} />;
}

function BucketListAccount() {
  const { currentUser, loading: authLoading, loginWithGoogle, isConfigured } = useAuth();
  const [items, setItems] = useState<BucketListItem[]>([]);
  const [categories, setCategories] = useState<BucketCategoryOption[]>([]);
  const [draft, setDraft] = useState<BucketListDraft>(emptyDraft);
  const [filter, setFilter] = useState<FilterKey>('all');
  const [categoryFilter, setCategoryFilter] = useState<CategoryFilterKey>('all');
  const [editingId, setEditingId] = useState<string | null>(null);
  const [editDraft, setEditDraft] = useState<BucketListDraft>(emptyDraft);
  const [newCategoryName, setNewCategoryName] = useState('');
  const [newCategoryColor, setNewCategoryColor] = useState(CATEGORY_COLORS[0]);
  const [editingCategoryId, setEditingCategoryId] = useState<string | null>(null);
  const [editingCategoryName, setEditingCategoryName] = useState('');
  const [editingCategoryColor, setEditingCategoryColor] = useState(CATEGORY_COLORS[0]);
  const [isLoading, setIsLoading] = useState(true);
  const [isSaving, setIsSaving] = useState(false);
  const [isComposerOpen, setIsComposerOpen] = useState(false);
  const [isManageOpen, setIsManageOpen] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const readyRef = useRef({ items: false, categories: false });
  const mountedRef = useRef(false);
  useEffect(() => {
    mountedRef.current = true;
    return () => { mountedRef.current = false; };
  }, []);
  const canMutate = () => mountedRef.current && !authLoading &&
    !!currentUser && auth.currentUser?.uid === currentUser.uid &&
    readyRef.current.items && readyRef.current.categories;

  useEffect(() => {
    if (authLoading) return;
    if (!currentUser) {
      setItems([]);
      setCategories([]);
      setIsLoading(false);
      return;
    }

    let unsubscribeItems: (() => void) | undefined;
    let unsubscribeCategories: (() => void) | undefined;
    let didCancel = false;
    readyRef.current = { items: false, categories: false };

    const connect = async () => {
      try {
        setIsLoading(true);
        await ensureFirestorePersistence();
        if (didCancel || auth.currentUser?.uid !== currentUser.uid) return;
        await bucketListService.ensureDefaultCategories(currentUser.uid);
        if (didCancel || auth.currentUser?.uid !== currentUser.uid) return;

        unsubscribeItems = bucketListService.subscribe(
          currentUser.uid,
          (nextItems) => {
            if (didCancel) return;
            readyRef.current.items = true;
            setItems(nextItems);
            setError(null);
            setIsLoading(false);
          },
          (nextError) => {
            if (didCancel) return;
            readyRef.current = { items: false, categories: false };
            setError(nextError.message);
            setIsLoading(false);
          },
        );
        unsubscribeCategories = bucketListService.subscribeCategories(
          currentUser.uid,
          (nextCategories) => {
            if (didCancel) return;
            readyRef.current.categories = true;
            setCategories(nextCategories);
            setDraft((prev) => (nextCategories.some((category) => category.id === prev.category) ? prev : { ...prev, category: nextCategories[0]?.id ?? '' }));
            setEditDraft((prev) =>
              !prev.category || nextCategories.some((category) => category.id === prev.category)
                ? prev
                : { ...prev, category: nextCategories[0]?.id ?? '' },
            );
            setCategoryFilter((prev) => (prev === 'all' || nextCategories.some((category) => category.id === prev) ? prev : 'all'));
            setError(null);
            setIsLoading(false);
          },
          (nextError) => {
            if (didCancel) return;
            readyRef.current = { items: false, categories: false };
            setError(nextError.message);
            setIsLoading(false);
          },
        );
      } catch (nextError) {
        if (didCancel) return;
        setError(nextError instanceof Error ? nextError.message : String(nextError));
        setIsLoading(false);
      }
    };

    connect();

    return () => {
      didCancel = true;
      unsubscribeItems?.();
      unsubscribeCategories?.();
    };
  }, [authLoading, currentUser]);

  const statusFilteredItems = useMemo(() => {
    const nextItems = filter === 'all' ? items : items.filter((item) => item.status === filter);
    return nextItems;
  }, [filter, items]);

  const filteredItems = useMemo(() => {
    const nextItems = categoryFilter === 'all' ? statusFilteredItems : statusFilteredItems.filter((item) => item.category === categoryFilter);
    return sortItems(nextItems);
  }, [categoryFilter, statusFilteredItems]);

  const categoryCounts = useMemo(
    () =>
      statusFilteredItems.reduce<Record<string, number>>((acc, item) => {
        acc[item.category] = (acc[item.category] ?? 0) + 1;
        return acc;
      }, {}),
    [statusFilteredItems],
  );

  const stats = useMemo(() => {
    const done = items.filter((item) => item.status === 'done').length;
    const progress = items.filter((item) => item.status === 'progress').length;
    const planned = items.filter((item) => item.status === 'planned').length;
    return { done, progress, planned, progressRate: getProgress(items) };
  }, [items]);
  const hasItemRecords = items.some((item) => item.status !== 'planned' || Boolean(item.completedAt));
  const hasWorkspaceData = items.length > 0 || categories.length > 0;
  const controlsDisabled = isSaving || isLoading || !!error;

  const handleCreate = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!currentUser || !canMutate() || isSaving) return;

    try {
      setIsSaving(true);
      const selectedCategory = categories.some((category) => category.id === draft.category) ? draft.category : categories[0]?.id ?? '';
      await bucketListService.create(currentUser.uid, { ...draft, category: selectedCategory });
      setDraft(createEmptyDraft(selectedCategory));
      setIsComposerOpen(false);
      toast.success('버킷리스트가 추가되었습니다.');
    } catch (nextError) {
      toast.error(nextError instanceof Error ? nextError.message : '추가에 실패했습니다.');
    } finally {
      setIsSaving(false);
    }
  };

  const updateStatus = async (item: BucketListItem, nextStatus: BucketStatus) => {
    if (!currentUser || !canMutate()) return;
    if (item.status === nextStatus) return;
    try {
      await bucketListService.update(currentUser.uid, item.id, { status: nextStatus });
      toast.success(`상태가 '${STATUS_META[nextStatus].label}'로 변경되었습니다.`);
    } catch {
      toast.error('상태 변경에 실패했습니다.');
    }
  };

  const removeItem = async (item: BucketListItem) => {
    if (!currentUser || !canMutate()) return;
    const ok = window.confirm(`'${item.title}' 항목을 삭제할까요?`);
    if (!ok || !canMutate()) return;

    try {
      await bucketListService.remove(currentUser.uid, item.id);
      toast.success('삭제되었습니다.');
    } catch {
      toast.error('삭제에 실패했습니다.');
    }
  };

  const startEdit = (item: BucketListItem) => {
    setEditingId(item.id);
    setEditDraft({
      title: item.title,
      note: item.note,
      category: item.category,
      priority: item.priority,
      targetDate: item.targetDate,
    });
  };

  const saveEdit = async (item: BucketListItem) => {
    if (!currentUser || !canMutate()) return;
    try {
      await bucketListService.update(currentUser.uid, item.id, editDraft);
      setEditingId(null);
      toast.success('수정되었습니다.');
    } catch (nextError) {
      toast.error(nextError instanceof Error ? nextError.message : '수정에 실패했습니다.');
    }
  };

  const createCategory = async () => {
    if (!currentUser || !canMutate()) return;
    try {
      const categoryId = await bucketListService.createCategory(currentUser.uid, newCategoryName, newCategoryColor);
      setDraft((prev) => ({ ...prev, category: categoryId }));
      setNewCategoryName('');
      setNewCategoryColor(CATEGORY_COLORS[0]);
      toast.success('분류가 추가되었습니다.');
    } catch (nextError) {
      toast.error(nextError instanceof Error ? nextError.message : '분류 추가에 실패했습니다.');
    }
  };

  const startCategoryEdit = (category: BucketCategoryOption) => {
    setEditingCategoryId(category.id);
    setEditingCategoryName(category.label);
    setEditingCategoryColor(category.color);
  };

  const saveCategoryEdit = async (categoryId: string) => {
    if (!currentUser || !canMutate()) return;
    try {
      await bucketListService.updateCategory(currentUser.uid, categoryId, {
        label: editingCategoryName,
        color: editingCategoryColor,
      });
      setEditingCategoryId(null);
      toast.success('분류가 수정되었습니다.');
    } catch (nextError) {
      toast.error(nextError instanceof Error ? nextError.message : '분류 수정에 실패했습니다.');
    }
  };

  const removeCategory = async (category: BucketCategoryOption) => {
    if (!currentUser || !canMutate()) return;
    const inUse = items.some((item) => item.category === category.id);
    if (inUse) {
      toast.error('사용 중인 분류는 삭제할 수 없습니다.');
      return;
    }

    const ok = window.confirm(`'${category.label}' 분류를 삭제할까요?`);
    if (!ok || !canMutate()) return;

    try {
      await bucketListService.removeCategory(currentUser.uid, category.id);
      toast.success('분류가 삭제되었습니다.');
    } catch {
      toast.error('분류 삭제에 실패했습니다.');
    }
  };

  const resetItemRecords = async () => {
    if (!currentUser || !canMutate() || controlsDisabled) return;

    if (!hasItemRecords) {
      toast.info('초기화할 진행 기록이 없습니다.');
      return;
    }

    const confirmed = await confirmResetAction({
      title: '버킷리스트 진행 기록을 초기화할까요?',
      html: `
        <div style="text-align:left;display:grid;gap:10px;color:#b8c4cf;font-size:13px;line-height:1.55;">
          <p style="margin:0;"><strong style="color:#ffe9a6;">분류와 목표 항목은 유지</strong>하고 진행/달성 상태만 계획 상태로 되돌립니다.</p>
          <p style="margin:0;">현재 기록: 진행 ${stats.progress}개 · 달성 ${stats.done}개</p>
          <p style="margin:0;color:#ffb19d;">초기화 후에는 화면에서 되돌릴 수 없습니다.</p>
        </div>
      `,
      inputText: '기록 초기화',
      confirmButtonText: '기록만 초기화',
      confirmButtonColor: '#f8c64e',
    });
    if (!confirmed || !canMutate()) return;

    try {
      setIsSaving(true);
      await bucketListService.resetItemRecords(currentUser.uid);
      toast.success('진행 기록을 초기화했습니다.');
    } catch {
      toast.error('진행 기록 초기화에 실패했습니다.');
    } finally {
      setIsSaving(false);
    }
  };

  const resetItems = async () => {
    if (!currentUser || !canMutate() || controlsDisabled) return;

    if (items.length === 0) {
      toast.info('초기화할 목표 항목이 없습니다.');
      return;
    }

    const confirmed = await confirmResetAction({
      title: '버킷리스트 목표 항목을 모두 초기화할까요?',
      html: `
        <div style="text-align:left;display:grid;gap:10px;color:#b8c4cf;font-size:13px;line-height:1.55;">
          <p style="margin:0;"><strong style="color:#ffe9a6;">분류 ${categories.length}개는 유지</strong>하고 목표 항목 ${items.length}개를 모두 삭제합니다.</p>
          <p style="margin:0;color:#ffb19d;">삭제한 목표 항목과 진행 상태는 복구할 수 없습니다.</p>
        </div>
      `,
      inputText: '항목 초기화',
      confirmButtonText: '항목 초기화',
    });
    if (!confirmed || !canMutate()) return;

    try {
      setIsSaving(true);
      await bucketListService.removeAllItems(currentUser.uid);
      setEditingId(null);
      setFilter('all');
      toast.success('목표 항목을 모두 초기화했습니다.');
    } catch {
      toast.error('목표 항목 초기화에 실패했습니다.');
    } finally {
      setIsSaving(false);
    }
  };

  const resetWorkspace = async () => {
    if (!currentUser || !canMutate() || controlsDisabled) return;

    if (!hasWorkspaceData) {
      toast.info('초기화할 버킷리스트 데이터가 없습니다.');
      return;
    }

    const confirmed = await confirmResetAction({
      title: '버킷리스트 데이터를 모두 초기화할까요?',
      html: `
        <div style="text-align:left;display:grid;gap:10px;color:#b8c4cf;font-size:13px;line-height:1.55;">
          <p style="margin:0;">이 작업은 <strong style="color:#ffd2c5;">목표 항목 ${items.length}개와 분류 ${categories.length}개</strong>를 모두 비웁니다.</p>
          <p style="margin:0;">초기화 후에는 기본 분류를 다시 생성합니다.</p>
          <p style="margin:0;color:#ffb19d;">초기화 후에는 화면에서 되돌릴 수 없습니다.</p>
        </div>
      `,
      inputText: '초기화',
      confirmButtonText: '전체 초기화',
    });
    if (!confirmed || !canMutate()) return;

    try {
      setIsSaving(true);
      await bucketListService.resetWorkspace(currentUser.uid);
      setDraft(createEmptyDraft());
      setEditDraft(createEmptyDraft());
      setEditingId(null);
      setEditingCategoryId(null);
      setFilter('all');
      setCategoryFilter('all');
      toast.success('버킷리스트 데이터를 초기화했습니다.');
    } catch {
      toast.error('버킷리스트 초기화에 실패했습니다.');
    } finally {
      setIsSaving(false);
    }
  };

  const getCategoryMeta = (categoryId: string): ResolvedCategoryMeta => {
    const customCategory = categories.find((category) => category.id === categoryId);
    const defaultMeta = CATEGORY_META[categoryId];
    const color = customCategory?.color ?? defaultMeta?.color ?? CATEGORY_COLORS[0];
    return {
      label: customCategory?.label ?? defaultMeta?.label ?? '분류 없음',
      color: strengthenCategoryColor(color),
      ink: lightenCategoryColor(color),
      icon: defaultMeta?.icon ?? Sparkles,
    };
  };

  const activeCategoryMeta = categoryFilter === 'all' ? null : getCategoryMeta(categoryFilter);
  const boardHint = categoryFilter === 'all'
    ? filter === 'all'
      ? '진행 중인 목표부터 보여드려요.'
      : STATUS_META[filter].hint
    : `${activeCategoryMeta?.label ?? '선택한 분류'} 목표만 보고 있어요.`;
  const statusCounts: Record<FilterKey, number> = {
    all: items.length,
    planned: stats.planned,
    progress: stats.progress,
    done: stats.done,
  };
  const nextGoal = items
    .filter((item) => item.status !== 'done' && parseDateOnly(item.targetDate))
    .map((item) => ({ item, dDay: getDDayInfo(item.targetDate, item.status) }))
    .filter(({ dDay }) => dDay.tone === 'upcoming' || dDay.tone === 'today')
    .sort((a, b) => a.item.targetDate.localeCompare(b.item.targetDate))[0];
  const cardGroups: { key: BucketStatus | 'all'; items: BucketListItem[] }[] = filter === 'all'
    ? STATUS_GROUP_ORDER.map((status) => ({ key: status, items: filteredItems.filter((item) => item.status === status) })).filter((group) => group.items.length > 0)
    : [{ key: 'all', items: filteredItems }];

  const renderCard = (item: BucketListItem, index: number) => {
    const category = getCategoryMeta(item.category);
    const CategoryIcon = category.icon;
    const isEditing = editingId === item.id;
    const dDayInfo = getDDayInfo(item.targetDate, item.status);
    const completedLabel = item.status === 'done' && item.completedAt ? formatDate(item.completedAt.slice(0, 10)) : '';

    return (
      <BucketCard
        key={item.id}
        $status={item.status}
        $accent={category.color}
        style={{ animationDelay: `${Math.min(index, 8) * 40}ms` }}
      >
        <CardHeader>
          <CategoryChip $accent={category.color} $ink={category.ink}>
            <CategoryIcon size={13} />
            <span>{category.label}</span>
          </CategoryChip>
          {item.priority === 'high' && item.status !== 'done' ? (
            <PriorityMark title="우선순위 높음">
              <Flag size={12} />
              중요
            </PriorityMark>
          ) : null}
          {item.status === 'done' ? (
            <DoneStamp aria-label={completedLabel ? `${completedLabel} 달성` : '달성'}>
              <PartyPopper size={13} />
              {completedLabel ? `${completedLabel} 달성` : '달성'}
            </DoneStamp>
          ) : null}
        </CardHeader>

        {isEditing ? (
          <EditForm>
            <TitleInput
              value={editDraft.title}
              aria-label="목표 제목 수정"
              onChange={(event) => setEditDraft((prev) => ({ ...prev, title: event.target.value }))}
              maxLength={70}
            />
            <NoteInput
              value={editDraft.note}
              aria-label="목표 메모 수정"
              onChange={(event) => setEditDraft((prev) => ({ ...prev, note: event.target.value }))}
              rows={3}
              maxLength={180}
            />
            <FieldRow>
              <FieldGroup>
                <FieldLabel>분류</FieldLabel>
                <Select
                  value={editDraft.category}
                  aria-label="목표 분류 수정"
                  onChange={(event) => setEditDraft((prev) => ({ ...prev, category: event.target.value as BucketCategory }))}
                >
                  {categories.map((option) => (
                    <option key={option.id} value={option.id}>
                      {option.label}
                    </option>
                  ))}
                </Select>
              </FieldGroup>
              <FieldGroup>
                <FieldLabel>목표일</FieldLabel>
                <DateInput
                  type="date"
                  aria-label="목표일 수정"
                  value={editDraft.targetDate}
                  onChange={(event) => setEditDraft((prev) => ({ ...prev, targetDate: event.target.value }))}
                />
                <DateHint>{getDDayInfo(editDraft.targetDate, item.status).label}</DateHint>
              </FieldGroup>
            </FieldRow>
          </EditForm>
        ) : (
          <CardBody>
            <h3>
              {item.status === 'done' ? <Check size={17} aria-hidden="true" /> : null}
              <span>{item.title}</span>
            </h3>
            <p data-empty={item.note ? undefined : 'true'}>{item.note || '메모가 비어 있어요. 이유와 첫 행동을 적어 보세요.'}</p>
          </CardBody>
        )}

        <DateMeta data-widget-part="dates">
          <DDayBadge $tone={dDayInfo.tone} aria-label={dDayInfo.ariaLabel}>
            {dDayInfo.tone === 'none' ? '날짜 미정' : dDayInfo.label}
          </DDayBadge>
          {dDayInfo.tone !== 'none' ? (
            <MetaText>
              <CalendarDays size={14} />
              {formatDate(item.targetDate)}
            </MetaText>
          ) : null}
        </DateMeta>

        <CardFooter>
          <StatusStepper role="group" aria-label={`${item.title} 상태`}>
            {STATUS_FLOW.map((status) => {
              const StatusIcon = STATUS_META[status].icon;
              const active = item.status === status;
              return (
                <StatusStep
                  key={status}
                  type="button"
                  $status={status}
                  $active={active}
                  aria-pressed={active}
                  title={`${STATUS_META[status].label}(으)로 바꾸기`}
                  onClick={() => void updateStatus(item, status)}
                >
                  <StatusIcon size={13} />
                  <span>{STATUS_META[status].label}</span>
                </StatusStep>
              );
            })}
          </StatusStepper>
          <CardActions>
            {isEditing ? (
              <>
                <TextAction type="button" onClick={() => void saveEdit(item)}>
                  저장
                </TextAction>
                <IconButton type="button" onClick={() => setEditingId(null)} title="취소" aria-label="수정 취소">
                  <X size={16} />
                </IconButton>
              </>
            ) : (
              <IconButton type="button" onClick={() => startEdit(item)} title="수정" aria-label={`${item.title} 수정`}>
                <Edit3 size={16} />
              </IconButton>
            )}
            <IconButton type="button" $danger onClick={() => void removeItem(item)} title="삭제" aria-label={`${item.title} 삭제`}>
              <Trash2 size={16} />
            </IconButton>
          </CardActions>
        </CardFooter>
      </BucketCard>
    );
  };

  if (authLoading) {
    return (
      <CenteredPanel>
        <Loader2 className="spin" size={24} />
        <span>버킷리스트를 준비하는 중입니다.</span>
      </CenteredPanel>
    );
  }

  if (!currentUser) {
    return (
      <Gate>
        <GateVisual>
          <Map size={54} />
          <span />
        </GateVisual>
        <h1>나만의 버킷리스트를 시작하세요</h1>
        <p>로그인하면 목표가 계정에 저장되고, 웹과 그뚠뎃 위젯에서 같은 목록을 이어서 볼 수 있어요.</p>
        <GateButton type="button" disabled={!isConfigured} onClick={() => void loginWithGoogle()}>
          <LogIn size={18} />
          Google로 시작하기
        </GateButton>
      </Gate>
    );
  }

  return (
    <Shell>
      <Hero>
        <HeroCopy>
          <Eyebrow>
            <Target size={15} />
            Bucket List
          </Eyebrow>
          <h1>하고 싶은 일, 하나씩 이루기</h1>
          <p>적어 두고, 진행 중인 목표를 앞으로 당기고, 이룬 순간을 남겨요.</p>
          <HeroActions>
            <ManageToggleButton
              type="button"
              $active={isManageOpen}
              onClick={() => setIsManageOpen((prev) => !prev)}
              aria-expanded={isManageOpen}
              aria-controls="bucket-management-panel"
            >
              <Settings2 size={16} />
              관리
            </ManageToggleButton>
          </HeroActions>
        </HeroCopy>
        <ProgressPanel aria-label="버킷리스트 진행 현황">
          <ProgressTop>
            <ProgressRing data-widget-part="progress" $value={stats.progressRate} aria-hidden="true">
              <svg className="bucket-ring" viewBox="0 0 64 64">
                <circle cx="32" cy="32" r="27" />
                <circle cx="32" cy="32" r="27" pathLength={100} strokeDasharray={`${stats.progressRate} 100`} />
              </svg>
              <Trophy size={20} />
            </ProgressRing>
            <ProgressHeader>
              <span>달성률</span>
              <strong>{stats.progressRate}%</strong>
              <small>{items.length === 0 ? '첫 목표를 적어 보세요' : `${items.length}개 중 ${stats.done}개 이뤘어요`}</small>
            </ProgressHeader>
          </ProgressTop>
          <ProgressTrack data-widget-part="progress" role="img" aria-label={`계획 ${stats.planned}개, 진행 ${stats.progress}개, 달성 ${stats.done}개`}>
            {STATUS_BAR_ORDER.map((status) =>
              statusCounts[status] > 0 ? <ProgressSegment key={status} $status={status} style={{ flexGrow: statusCounts[status] }} /> : null,
            )}
          </ProgressTrack>
          <StatGrid>
            {STATUS_FLOW.map((status) => (
              <StatItem
                key={status}
                type="button"
                $status={status}
                $active={filter === status}
                aria-pressed={filter === status}
                onClick={() => setFilter((prev) => (prev === status ? 'all' : status))}
              >
                <span>
                  <StatusDot $status={status} />
                  {STATUS_META[status].label}
                </span>
                <strong>{statusCounts[status]}</strong>
              </StatItem>
            ))}
          </StatGrid>
          {nextGoal ? (
            <NextGoal>
              <Hourglass size={14} />
              <span>다가오는 목표</span>
              <strong>{nextGoal.item.title}</strong>
              <DDayBadge $tone={nextGoal.dDay.tone} aria-label={nextGoal.dDay.ariaLabel}>
                {nextGoal.dDay.label}
              </DDayBadge>
            </NextGoal>
          ) : null}
        </ProgressPanel>
      </Hero>

      {isManageOpen ? (
        <ManagementPanel id="bucket-management-panel" aria-label="버킷리스트 관리">
          <CategoryManager>
            <CategoryManagerHeader>
              <FieldLabel>분류 관리</FieldLabel>
              <span>분류 {categories.length}개</span>
            </CategoryManagerHeader>
            <CategoryCreateRow>
              <CategoryNameInput
                value={newCategoryName}
                onChange={(event) => setNewCategoryName(event.target.value)}
                placeholder="새 분류"
                maxLength={18}
              />
              <ColorInput
                type="color"
                value={newCategoryColor}
                onChange={(event) => setNewCategoryColor(event.target.value)}
                aria-label="분류 색상"
              />
              <SmallButton type="button" onClick={() => void createCategory()} disabled={!newCategoryName.trim() || controlsDisabled}>
                추가
              </SmallButton>
            </CategoryCreateRow>
            <CategoryList>
              {categories.length === 0 ? (
                <CategoryEmpty>분류를 추가하면 목표를 등록할 수 있습니다.</CategoryEmpty>
              ) : null}
              {categories.map((category) => {
                const isEditing = editingCategoryId === category.id;
                return (
                  <CategoryRow key={category.id} $editing={isEditing}>
                    {isEditing ? (
                      <>
                        <CategoryNameInput
                          value={editingCategoryName}
                          onChange={(event) => setEditingCategoryName(event.target.value)}
                          maxLength={18}
                        />
                        <ColorInput
                          type="color"
                          value={editingCategoryColor}
                          onChange={(event) => setEditingCategoryColor(event.target.value)}
                          aria-label="분류 색상 수정"
                        />
                        <SmallButton type="button" onClick={() => void saveCategoryEdit(category.id)} disabled={controlsDisabled}>
                          저장
                        </SmallButton>
                        <IconButton type="button" onClick={() => setEditingCategoryId(null)} title="취소" disabled={controlsDisabled}>
                          <X size={15} />
                        </IconButton>
                      </>
                    ) : (
                      <>
                        <CategoryDot $color={category.color} />
                        <CategoryName>{category.label}</CategoryName>
                        <IconButton type="button" onClick={() => startCategoryEdit(category)} title="분류 수정" disabled={controlsDisabled}>
                          <Edit3 size={15} />
                        </IconButton>
                        <IconButton type="button" onClick={() => void removeCategory(category)} title="분류 삭제" disabled={controlsDisabled}>
                          <Trash2 size={15} />
                        </IconButton>
                      </>
                    )}
                  </CategoryRow>
                );
              })}
            </CategoryList>
          </CategoryManager>

          <DangerResetPanel>
            <div>
              <strong>
                <Trash2 size={16} />
                버킷리스트 초기화
              </strong>
              <span>
                진행 기록만 되돌리거나, 목표 항목 {items.length}개와 분류 {categories.length}개까지 초기화할 수 있습니다.
              </span>
            </div>
            <DangerResetActions>
              <ResetActionButton type="button" $tone="warm" onClick={() => void resetItemRecords()} disabled={controlsDisabled || !hasItemRecords}>
                <CalendarDays size={16} />
                기록만 초기화
              </ResetActionButton>
              <ResetActionButton type="button" $tone="danger" onClick={() => void resetItems()} disabled={controlsDisabled || items.length === 0}>
                <Trash2 size={16} />
                항목 초기화
              </ResetActionButton>
              <ResetActionButton type="button" $tone="danger" onClick={() => void resetWorkspace()} disabled={controlsDisabled || !hasWorkspaceData}>
                <RefreshCcw size={16} />
                전체 초기화
              </ResetActionButton>
            </DangerResetActions>
          </DangerResetPanel>
        </ManagementPanel>
      ) : null}

      <Content>
        <Composer onSubmit={handleCreate} $open={isComposerOpen}>
          <ComposerTop>
            <div>
              <h2>새 목표</h2>
              <p>짧게 적어도 충분합니다. 날짜와 상태는 나중에 바꿀 수 있습니다.</p>
            </div>
            <ComposerActions>
              <MobileComposerToggle
                type="button"
                aria-controls="bucket-composer-body"
                aria-expanded={isComposerOpen}
                onClick={() => setIsComposerOpen((prev) => !prev)}
              >
                {isComposerOpen ? <ChevronUp size={16} /> : <ChevronDown size={16} />}
                <span>{isComposerOpen ? '접기' : '열기'}</span>
              </MobileComposerToggle>
              <SubmitButton type="submit" $formOpen={isComposerOpen} disabled={isSaving || !draft.title.trim() || categories.length === 0} title="추가">
                <ButtonIcon>{isSaving ? <Loader2 className="spin" size={18} /> : <Plus size={18} />}</ButtonIcon>
                <span>추가</span>
              </SubmitButton>
            </ComposerActions>
          </ComposerTop>
          <ComposerBody id="bucket-composer-body" $open={isComposerOpen}>
            <TitleInput
              name="bucket-title"
              aria-label="새 목표 제목"
              value={draft.title}
              onChange={(event) => setDraft((prev) => ({ ...prev, title: event.target.value }))}
              placeholder="예: 아이슬란드 오로라 보기"
              maxLength={70}
            />
            <NoteInput
              name="bucket-note"
              aria-label="새 목표 메모"
              value={draft.note}
              onChange={(event) => setDraft((prev) => ({ ...prev, note: event.target.value }))}
              placeholder="왜 하고 싶은지, 첫 행동은 무엇인지 기록하세요."
              rows={3}
              maxLength={180}
            />
            <FieldGroup>
              <FieldLabel>분류</FieldLabel>
              {categories.length === 0 ? (
                <CategoryEmpty>분류를 먼저 추가하세요.</CategoryEmpty>
              ) : (
                <CategoryChoiceGrid aria-label="새 목표 분류 선택">
                  {categories.map((category) => {
                    const categoryMeta = getCategoryMeta(category.id);
                    const CategoryIcon = categoryMeta.icon;
                    const isSelected = draft.category === category.id;

                    return (
                      <CategoryChoiceButton
                        key={category.id}
                        type="button"
                        $active={isSelected}
                        $accent={categoryMeta.color}
                        $ink={categoryMeta.ink}
                        aria-pressed={isSelected}
                        onClick={() => setDraft((prev) => ({ ...prev, category: category.id }))}
                      >
                        <CategoryIcon size={16} />
                        <span>{category.label}</span>
                      </CategoryChoiceButton>
                    );
                  })}
                </CategoryChoiceGrid>
              )}
            </FieldGroup>

            <FieldRow>
              <FieldGroup>
                <FieldLabel>목표일</FieldLabel>
                <DateInput
                  name="bucket-target-date"
                  aria-label="새 목표 목표일"
                  type="date"
                  value={draft.targetDate}
                  onChange={(event) => setDraft((prev) => ({ ...prev, targetDate: event.target.value }))}
                />
                <DateHint>{getDDayInfo(draft.targetDate, 'planned').label}</DateHint>
              </FieldGroup>
            </FieldRow>
          </ComposerBody>

        </Composer>

        <Board>
          <BoardToolbar>
            <div>
              <h2>{activeCategoryMeta ? `${activeCategoryMeta.label} 목표` : '나의 목표'}</h2>
              <p>{boardHint}</p>
            </div>
            <FilterRail aria-label="상태 필터">
              {FILTERS.map((item) => (
                <FilterButton
                  key={item.key}
                  type="button"
                  $active={filter === item.key}
                  aria-pressed={filter === item.key}
                  onClick={() => setFilter(item.key)}
                >
                  {item.key === 'all' ? null : <StatusDot $status={item.key} />}
                  {item.label}
                  <small>{statusCounts[item.key]}</small>
                </FilterButton>
              ))}
            </FilterRail>
          </BoardToolbar>

          <CategoryFilterSection>
            <CategoryFilterHeader>
              <span>분류</span>
              <strong>{filteredItems.length}개 표시</strong>
            </CategoryFilterHeader>
            <CategoryFilterRail aria-label="분류 필터">
              <CategoryFilterButton
                type="button"
                $active={categoryFilter === 'all'}
                $accent="#facc15"
                $ink="#fde68a"
                aria-pressed={categoryFilter === 'all'}
                onClick={() => setCategoryFilter('all')}
              >
                <span>전체</span>
                <strong>{statusFilteredItems.length}</strong>
              </CategoryFilterButton>
              {categories.map((category) => {
                const isActive = categoryFilter === category.id;
                const categoryMeta = getCategoryMeta(category.id);

                return (
                  <CategoryFilterButton
                    key={category.id}
                    type="button"
                    $active={isActive}
                    $accent={categoryMeta.color}
                    $ink={categoryMeta.ink}
                    aria-pressed={isActive}
                    onClick={() => setCategoryFilter(category.id)}
                  >
                    <CategoryDot $color={categoryMeta.color} />
                    <span>{category.label}</span>
                    <strong>{categoryCounts[category.id] ?? 0}</strong>
                  </CategoryFilterButton>
                );
              })}
            </CategoryFilterRail>
          </CategoryFilterSection>

          {isLoading ? (
            <EmptyState>
              <Loader2 className="spin" size={24} />
              <strong>목록을 불러오는 중이에요.</strong>
            </EmptyState>
          ) : error ? (
            <EmptyState>
              <Flag size={26} />
              <strong>데이터를 불러오지 못했어요.</strong>
              <span>{error}</span>
            </EmptyState>
          ) : filteredItems.length === 0 ? (
            <EmptyState>
              <EmptyIcon>
                <Compass size={26} />
              </EmptyIcon>
              <strong>{items.length === 0 ? '아직 적어 둔 목표가 없어요.' : '이 조건에 맞는 목표가 없어요.'}</strong>
              <span>{items.length === 0 ? '새 목표 칸에 하고 싶은 일을 하나 적어 보세요.' : '다른 상태나 분류를 골라 보세요.'}</span>
            </EmptyState>
          ) : (
            <GroupStack>
              {cardGroups.map((group) => (
                <section key={group.key} aria-label={group.key === 'all' ? '목표 목록' : `${STATUS_META[group.key].label} 목표`}>
                  {group.key === 'all' ? null : (
                    <GroupHeader $status={group.key}>
                      <StatusDot $status={group.key} />
                      <h3>{STATUS_GROUP_TITLE[group.key]}</h3>
                      <span>{group.items.length}</span>
                    </GroupHeader>
                  )}
                  <CardGrid>{group.items.map((item, index) => renderCard(item, index))}</CardGrid>
                </section>
              ))}
            </GroupStack>
          )}
        </Board>
      </Content>
    </Shell>
  );
}

const Shell = styled.main`
  height: 100%;
  min-height: 0;
  overflow: auto;
  background: #09100f;
  background-attachment: fixed;
  color: var(--text-main);

  body[data-propig-design='codeit'] & {
    background: var(--codeit-bg);
    color: var(--text-main);
  }

  .spin {
    animation: spin 1s linear infinite;
  }

  @keyframes spin {
    to {
      transform: rotate(360deg);
    }
  }

  @media (prefers-reduced-motion: reduce) {
    *,
    *::before,
    *::after {
      animation-duration: 0.01ms !important;
      animation-iteration-count: 1 !important;
      scroll-behavior: auto !important;
      transition-duration: 0.01ms !important;
    }
  }
`;

const Hero = styled.section`
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(320px, 420px);
  align-items: end;
  gap: 22px;
  padding: 28px 32px 20px;
  animation: riseIn 0.62s cubic-bezier(0.2, 0.8, 0.2, 1) both;

  @keyframes riseIn {
    from {
      opacity: 0;
      transform: translateY(18px);
    }
    to {
      opacity: 1;
      transform: translateY(0);
    }
  }

  @media (max-width: 900px) {
    grid-template-columns: 1fr;
    gap: 16px;
    padding: 20px 16px 14px;
  }
`;

const HeroCopy = styled.div`
  min-width: 0;

  h1 {
    max-width: 720px;
    margin: 10px 0 8px;
    color: var(--text-bright);
    font-size: clamp(1.9rem, 3.4vw, 3.25rem);
    line-height: 1.08;
    letter-spacing: 0;
    word-break: keep-all;
    text-wrap: balance;
  }

  body[data-propig-design='codeit'] & h1 {
    color: var(--codeit-text);
  }

  p {
    max-width: 560px;
    margin: 0;
    color: rgba(230, 237, 243, 0.76);
    font-size: 1rem;
    line-height: 1.65;
    word-break: keep-all;
  }

  body[data-propig-design='codeit'] & p {
    color: var(--codeit-muted);
  }
`;

const HeroActions = styled.div`
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin-top: 16px;
`;

const ManageToggleButton = styled.button<{ $active: boolean }>`
  min-height: 40px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
  padding: 0 14px;
  border: 1px solid ${({ $active }) => ($active ? 'rgba(250, 204, 21, 0.56)' : 'rgba(250, 204, 21, 0.24)')};
  border-radius: 8px;
  background: ${({ $active }) => ($active ? 'rgba(250, 204, 21, 0.2)' : 'rgba(250, 204, 21, 0.1)')};
  color: #fef3c7;
  font-weight: 950;
  cursor: pointer;
  transition:
    transform 0.18s ease,
    border-color 0.18s ease,
    background-color 0.18s ease;

  &:hover {
    transform: translateY(-1px);
    border-color: rgba(250, 204, 21, 0.62);
    background: rgba(250, 204, 21, 0.18);
  }

  &:focus-visible {
    outline: 2px solid #facc15;
    outline-offset: 2px;
  }

  body[data-propig-design='codeit'] & {
    border-color: ${({ $active }) => ($active ? 'transparent' : 'var(--codeit-primary-border)')};
    background: ${({ $active }) => ($active ? 'var(--codeit-primary)' : 'var(--codeit-primary-soft)')};
    color: ${({ $active }) => ($active ? '#ffffff' : 'var(--codeit-primary)')};
  }
`;

const Eyebrow = styled.div`
  display: inline-flex;
  align-items: center;
  gap: 8px;
  color: #facc15;
  font-size: 0.8rem;
  font-weight: 900;
  letter-spacing: 0.06em;
  text-transform: uppercase;

  body[data-propig-design='codeit'] & {
    color: var(--codeit-primary);
  }
`;

const ProgressPanel = styled.aside`
  position: relative;
  align-self: end;
  display: grid;
  gap: 14px;
  overflow: hidden;
  padding: 18px;
  border: 1px solid rgba(255, 226, 157, 0.17);
  border-radius: 12px;
  background:
    radial-gradient(120% 90% at 100% 0%, rgba(250, 204, 21, 0.1), transparent 60%),
    rgba(15, 23, 42, 0.78);
  box-shadow: 0 28px 70px rgba(0, 0, 0, 0.34), inset 0 1px 0 rgba(255, 255, 255, 0.08);
  backdrop-filter: blur(18px);

  body[data-propig-design='codeit'] & {
    background: var(--codeit-surface);
    border-color: var(--codeit-border);
    border-radius: var(--codeit-radius);
    box-shadow: var(--codeit-shadow-md);
    backdrop-filter: none;
  }
`;

const ProgressTop = styled.div`
  display: flex;
  align-items: center;
  gap: 14px;
  min-width: 0;
`;

const ProgressRing = styled.div<{ $value: number }>`
  position: relative;
  flex: 0 0 auto;
  display: grid;
  place-items: center;
  width: 64px;
  height: 64px;
  color: ${({ $value }) => ($value >= 100 ? '#facc15' : '#86efac')};

  .bucket-ring {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    transform: rotate(-90deg);
  }

  .bucket-ring circle {
    fill: none;
    stroke-width: 7;
  }

  .bucket-ring circle:first-child {
    stroke: rgba(255, 255, 255, 0.1);
  }

  .bucket-ring circle:last-child {
    stroke: #22c55e;
    stroke-linecap: round;
    transition: stroke-dasharray 0.6s cubic-bezier(0.2, 0.8, 0.2, 1);
  }
`;

const ProgressHeader = styled.div`
  display: grid;
  min-width: 0;
  gap: 2px;

  span {
    color: var(--text-muted);
    font-size: 0.82rem;
    font-weight: 800;
  }

  strong {
    color: var(--text-bright);
    font-size: 2.3rem;
    line-height: 1;
    font-variant-numeric: tabular-nums;
  }

  small {
    color: rgba(203, 213, 225, 0.78);
    font-size: 0.8rem;
  }
`;

const ProgressTrack = styled.div`
  display: flex;
  gap: 3px;
  width: 100%;
  height: 10px;
  border-radius: 999px;
  background: rgba(255, 255, 255, 0.08);
  overflow: hidden;
`;

const ProgressSegment = styled.span<{ $status: BucketStatus }>`
  flex-basis: 0;
  min-width: 6px;
  height: 100%;
  background: ${({ $status }) => STATUS_TONE[$status].dot};
  transition: flex-grow 0.55s cubic-bezier(0.2, 0.8, 0.2, 1);

  &:first-child {
    border-radius: 999px 0 0 999px;
  }

  &:last-child {
    border-radius: 0 999px 999px 0;
  }

  &:only-child {
    border-radius: 999px;
  }
`;

const StatusDot = styled.i<{ $status: BucketStatus }>`
  flex: 0 0 auto;
  display: inline-block;
  width: 8px;
  height: 8px;
  border-radius: 999px;
  background: ${({ $status }) => STATUS_TONE[$status].dot};
  box-shadow: 0 0 0 3px ${({ $status }) => STATUS_TONE[$status].soft};
`;

const StatGrid = styled.div`
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 8px;
`;

const StatItem = styled.button<{ $status: BucketStatus; $active: boolean }>`
  min-width: 0;
  display: grid;
  gap: 4px;
  padding: 10px 11px;
  border: 1px solid ${({ $status, $active }) => ($active ? STATUS_TONE[$status].border : 'rgba(255, 255, 255, 0.08)')};
  border-radius: 10px;
  background: ${({ $status, $active }) => ($active ? STATUS_TONE[$status].soft : 'rgba(0, 0, 0, 0.22)')};
  color: inherit;
  font: inherit;
  text-align: left;
  cursor: pointer;
  transition:
    border-color 0.18s ease,
    background-color 0.18s ease,
    transform 0.18s ease;

  span {
    display: inline-flex;
    align-items: center;
    gap: 7px;
    color: ${({ $status }) => STATUS_TONE[$status].ink};
    font-size: 0.78rem;
    font-weight: 900;
  }

  strong {
    color: var(--text-bright);
    font-size: 1.35rem;
    line-height: 1.1;
    font-variant-numeric: tabular-nums;
  }

  &:hover {
    transform: translateY(-1px);
    border-color: ${({ $status }) => STATUS_TONE[$status].border};
  }

  &:focus-visible {
    outline: 2px solid ${({ $status }) => STATUS_TONE[$status].dot};
    outline-offset: 2px;
  }
`;

const NextGoal = styled.div`
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
  padding: 9px 10px;
  border: 1px dashed rgba(125, 211, 252, 0.3);
  border-radius: 10px;
  color: #7dd3fc;
  font-size: 0.8rem;

  > span {
    flex: 0 0 auto;
    font-weight: 800;
  }

  strong {
    flex: 1 1 auto;
    min-width: 0;
    overflow: hidden;
    color: var(--text-bright);
    font-weight: 800;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
`;

const Content = styled.section`
  display: grid;
  grid-template-columns: minmax(320px, 390px) minmax(0, 1fr);
  gap: 18px;
  padding: 0 32px 32px;
  animation: contentIn 0.7s 0.08s cubic-bezier(0.2, 0.8, 0.2, 1) both;

  @keyframes contentIn {
    from {
      opacity: 0;
      transform: translateY(22px);
    }
    to {
      opacity: 1;
      transform: translateY(0);
    }
  }

  @media (max-width: 1020px) {
    grid-template-columns: 1fr;
  }

  @media (max-width: 720px) {
    padding: 0 12px 20px;
  }
`;

const surfaceStyles = css`
  border: 1px solid rgba(255, 226, 157, 0.14);
  border-radius: 8px;
  background: rgba(15, 23, 42, 0.72);
  box-shadow: 0 22px 54px rgba(0, 0, 0, 0.28), inset 0 1px 0 rgba(255, 255, 255, 0.055);
  backdrop-filter: blur(16px);

  body[data-propig-design='codeit'] & {
    background: var(--codeit-surface);
    border-color: var(--codeit-border);
    border-radius: var(--codeit-radius);
    box-shadow: var(--codeit-shadow-md);
    backdrop-filter: none;
  }
`;

const ManagementPanel = styled.section`
  ${surfaceStyles}
  display: grid;
  grid-template-columns: minmax(280px, 1fr) minmax(280px, 1fr);
  gap: 14px;
  margin: 0 32px 18px;
  padding: 16px;

  @media (max-width: 920px) {
    grid-template-columns: 1fr;
  }

  @media (max-width: 720px) {
    margin: 0 12px 14px;
    padding: 12px;
  }
`;

const Composer = styled.form<{ $open: boolean }>`
  ${surfaceStyles}
  align-self: start;
  position: sticky;
  top: 16px;
  padding: 20px;

  @media (max-width: 1020px) {
    position: static;
  }

  @media (max-width: 720px) {
    padding: ${({ $open }) => ($open ? '16px' : '14px')};
  }
`;

const ComposerTop = styled.div`
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 14px;

  h2,
  p {
    margin: 0;
  }

  h2 {
    color: var(--text-bright);
    font-size: 1.05rem;
  }

  p {
    margin-top: 5px;
    color: var(--text-muted);
    font-size: 0.84rem;
    line-height: 1.45;
  }

  @media (max-width: 520px) {
    align-items: stretch;
  }
`;

const ComposerActions = styled.div`
  display: inline-flex;
  align-items: center;
  justify-content: flex-end;
  gap: 8px;
  flex-shrink: 0;

  @media (max-width: 520px) {
    justify-content: space-between;
  }
`;

const MobileComposerToggle = styled.button`
  display: none;
  align-items: center;
  justify-content: center;
  gap: 7px;
  height: 40px;
  padding: 0 12px;
  border: 1px solid rgba(250, 204, 21, 0.28);
  border-radius: 8px;
  background: rgba(250, 204, 21, 0.1);
  color: #fef3c7;
  font-weight: 950;
  cursor: pointer;

  &:focus-visible {
    outline: 3px solid rgba(250, 204, 21, 0.24);
    outline-offset: 2px;
  }

  body[data-propig-design='codeit'] & {
    border-color: var(--codeit-primary-border);
    background: var(--codeit-primary-soft);
    color: var(--codeit-primary);
  }

  @media (max-width: 720px) {
    display: inline-flex;
  }
`;

const ComposerBody = styled.div<{ $open: boolean }>`
  @media (max-width: 720px) {
    display: ${({ $open }) => ($open ? 'block' : 'none')};
  }
`;

const inputStyles = css`
  width: 100%;
  min-width: 0;
  border: 1px solid rgba(255, 255, 255, 0.14);
  border-radius: 8px;
  background: rgba(4, 10, 17, 0.72);
  color: #f8fafc;
  outline: none;
  transition:
    border-color 0.2s ease,
    box-shadow 0.2s ease,
    background-color 0.2s ease,
    transform 0.2s ease;

  &:hover {
    border-color: rgba(250, 204, 21, 0.32);
    background: rgba(8, 15, 24, 0.86);
  }

  &:focus {
    border-color: rgba(250, 204, 21, 0.62);
    box-shadow: 0 0 0 3px rgba(250, 204, 21, 0.12);
    background: rgba(9, 17, 27, 0.95);
  }

  &::placeholder {
    color: rgba(180, 190, 205, 0.68);
  }

  body[data-propig-design='codeit'] & {
    background: #ffffff;
    border-color: var(--codeit-border-strong);
    color: var(--codeit-text);
    color-scheme: light;
  }

  body[data-propig-design='codeit'] &:hover {
    border-color: var(--codeit-primary-border);
    background: #ffffff;
  }

  body[data-propig-design='codeit'] &:focus {
    border-color: var(--codeit-primary);
    box-shadow: 0 0 0 3px rgba(52, 81, 209, 0.11);
    background: #ffffff;
  }
`;

const TitleInput = styled.input`
  ${inputStyles}
  height: 48px;
  padding: 0 14px;
  font-size: 0.96rem;
`;

const NoteInput = styled.textarea`
  ${inputStyles}
  resize: vertical;
  min-height: 92px;
  margin-top: 10px;
  padding: 12px 14px;
  line-height: 1.5;
`;

const FieldRow = styled.div`
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 10px;
  margin-top: 14px;

  @media (max-width: 620px) {
    grid-template-columns: 1fr;
  }
`;

const FieldGroup = styled.div`
  display: grid;
  min-width: 0;
  gap: 6px;
`;

const FieldLabel = styled.span`
  color: rgba(226, 232, 240, 0.82);
  font-size: 0.74rem;
  font-weight: 900;

  body[data-propig-design='codeit'] & {
    color: var(--codeit-muted);
  }
`;

const CategoryChoiceGrid = styled.div`
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 8px;

  @media (max-width: 420px) {
    grid-template-columns: 1fr;
  }
`;

const CategoryChoiceButton = styled.button<{ $active: boolean; $accent: string; $ink: string }>`
  min-width: 0;
  min-height: 42px;
  padding: 0 11px;
  border: 1px solid ${({ $active, $accent }) => ($active ? `${$accent}8f` : 'rgba(255, 255, 255, 0.12)')};
  border-radius: 8px;
  display: inline-flex;
  align-items: center;
  justify-content: flex-start;
  gap: 8px;
  background: ${({ $active, $accent }) => ($active ? `${$accent}24` : 'rgba(4, 10, 17, 0.56)')};
  color: ${({ $active, $ink }) => ($active ? '#fffdf5' : $ink)};
  font-size: 0.82rem;
  font-weight: 950;
  cursor: pointer;
  transition:
    transform 0.18s ease,
    border-color 0.18s ease,
    background-color 0.18s ease,
    color 0.18s ease;

  svg {
    flex: 0 0 auto;
  }

  span {
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &:hover {
    transform: translateY(-1px);
    border-color: ${({ $accent }) => `${$accent}80`};
    background: ${({ $accent }) => `${$accent}1f`};
    color: #fffdf5;
  }

  &:focus-visible {
    outline: 2px solid ${({ $ink }) => $ink};
    outline-offset: 2px;
  }

  body[data-propig-design='codeit'] & {
    border-color: ${({ $active, $accent }) => ($active ? `${$accent}70` : 'var(--codeit-border)')};
    background: ${({ $active, $accent }) => ($active ? `${$accent}18` : '#ffffff')};
    color: var(--codeit-text);
  }

  body[data-propig-design='codeit'] &:hover {
    background: ${({ $accent }) => `${$accent}15`};
    color: var(--codeit-text);
  }
`;

const Select = styled.select`
  ${inputStyles}
  height: 44px;
  padding: 0 34px 0 12px;
  color: #f8fafc;
  color-scheme: dark;
  appearance: none;
  background-image:
    linear-gradient(45deg, transparent 50%, #e2e8f0 50%),
    linear-gradient(135deg, #e2e8f0 50%, transparent 50%);
  background-position:
    calc(100% - 17px) 18px,
    calc(100% - 11px) 18px;
  background-size:
    6px 6px,
    6px 6px;
  background-repeat: no-repeat;

  option {
    background: #101820;
    color: #f8fafc;
  }

  body[data-propig-design='codeit'] & {
    color: var(--codeit-text);
    color-scheme: light;
    appearance: auto;
    background-image: none;
    padding-right: 12px;
  }

  body[data-propig-design='codeit'] & option {
    background: #ffffff;
    color: var(--codeit-text);
  }
`;

const DateInput = styled.input`
  ${inputStyles}
  height: 44px;
  padding: 0 12px;
  color-scheme: dark;

  &::-webkit-calendar-picker-indicator {
    cursor: pointer;
    filter: invert(1) sepia(0.4) saturate(1.4);
    opacity: 0.78;
  }

  body[data-propig-design='codeit'] & {
    color-scheme: light;
  }

  body[data-propig-design='codeit'] &::-webkit-calendar-picker-indicator {
    filter: none;
  }
`;

const DateHint = styled.span`
  min-height: 18px;
  color: #facc15;
  font-size: 0.76rem;
  font-weight: 900;

  body[data-propig-design='codeit'] & {
    color: #8a5a00;
  }
`;

const CategoryManager = styled.div`
  margin-top: 12px;
  padding: 12px;
  border: 1px solid rgba(255, 255, 255, 0.1);
  border-radius: 8px;
  background: rgba(255, 255, 255, 0.035);

  body[data-propig-design='codeit'] & {
    border-color: var(--codeit-border);
    background: var(--codeit-surface-soft);
  }
`;

const CategoryManagerHeader = styled.div`
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  margin-bottom: 10px;

  span:last-child {
    color: rgba(203, 213, 225, 0.58);
    font-size: 0.72rem;
    white-space: nowrap;
  }

  body[data-propig-design='codeit'] & span:last-child {
    color: var(--codeit-faint);
  }
`;

const CategoryCreateRow = styled.div`
  display: grid;
  grid-template-columns: minmax(0, 1fr) 42px 58px;
  gap: 8px;
`;

const CategoryList = styled.div`
  display: grid;
  gap: 7px;
  margin-top: 10px;
  max-height: 152px;
  overflow: auto;
`;

const CategoryRow = styled.div<{ $editing?: boolean }>`
  display: grid;
  grid-template-columns: ${({ $editing }) => ($editing ? 'minmax(0, 1fr) 42px 58px 34px' : '14px minmax(0, 1fr) auto auto')};
  align-items: center;
  gap: 8px;
  min-height: 34px;

  @media (max-width: 520px) {
    grid-template-columns: ${({ $editing }) => ($editing ? 'minmax(0, 1fr) 42px' : '14px minmax(0, 1fr) auto auto')};

    & > button:first-of-type {
      grid-column: ${({ $editing }) => ($editing ? '1 / -1' : 'auto')};
    }
  }
`;

const CategoryEmpty = styled.div`
  padding: 12px;
  border: 1px dashed rgba(255, 255, 255, 0.14);
  border-radius: 8px;
  color: rgba(203, 213, 225, 0.72);
  font-size: 0.8rem;
  text-align: center;

  body[data-propig-design='codeit'] & {
    border-color: var(--codeit-border);
    color: var(--codeit-muted);
  }
`;

const CategoryNameInput = styled.input`
  ${inputStyles}
  height: 34px;
  padding: 0 10px;
  font-size: 0.82rem;
`;

const ColorInput = styled.input`
  width: 42px;
  height: 34px;
  padding: 3px;
  border: 1px solid rgba(255, 255, 255, 0.14);
  border-radius: 8px;
  background: rgba(4, 10, 17, 0.72);
  cursor: pointer;

  body[data-propig-design='codeit'] & {
    border-color: var(--codeit-border);
    background: #ffffff;
  }
`;

const SmallButton = styled.button`
  height: 34px;
  padding: 0 10px;
  border: 1px solid rgba(226, 232, 240, 0.72);
  border-radius: 8px;
  background: #f8fafc;
  color: #111827;
  font-size: 0.78rem;
  font-weight: 950;
  cursor: pointer;
  box-shadow: 0 8px 18px rgba(0, 0, 0, 0.18);
  transition: transform 0.18s ease, background-color 0.18s ease, box-shadow 0.18s ease;

  &:hover:not(:disabled) {
    transform: translateY(-1px);
    background: #ffffff;
    box-shadow: 0 12px 24px rgba(0, 0, 0, 0.24);
  }

  &:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }
`;

const CategoryDot = styled.span<{ $color: string }>`
  width: 10px;
  height: 10px;
  border-radius: 999px;
  background: ${({ $color }) => $color};
  box-shadow: 0 0 14px ${({ $color }) => `${$color}80`};
`;

const CategoryName = styled.span`
  min-width: 0;
  color: #e2e8f0;
  font-size: 0.82rem;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;

  body[data-propig-design='codeit'] & {
    color: var(--codeit-text);
  }
`;

const DangerResetPanel = styled.div`
  display: grid;
  gap: 14px;
  padding: 14px;
  border: 1px solid rgba(255, 122, 89, 0.28);
  border-radius: 8px;
  background: rgba(127, 29, 29, 0.2);

  strong {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    color: #fff7ed;
    font-size: 0.95rem;
    font-weight: 950;
  }

  span {
    display: block;
    margin-top: 6px;
    color: rgba(254, 226, 226, 0.76);
    font-size: 0.8rem;
    line-height: 1.5;
  }

  body[data-propig-design='codeit'] & {
    background: rgba(255, 107, 107, 0.08);
    border-color: rgba(255, 107, 107, 0.24);
  }

  body[data-propig-design='codeit'] & strong {
    color: var(--codeit-text);
  }

  body[data-propig-design='codeit'] & span {
    color: var(--codeit-muted);
  }
`;

const DangerResetActions = styled.div`
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
`;

const ResetActionButton = styled.button<{ $tone: 'warm' | 'danger' }>`
  min-height: 36px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 7px;
  padding: 0 11px;
  border: 1px solid ${({ $tone }) => ($tone === 'warm' ? 'rgba(250, 204, 21, 0.38)' : 'rgba(255, 122, 89, 0.38)')};
  border-radius: 8px;
  background: ${({ $tone }) => ($tone === 'warm' ? 'rgba(250, 204, 21, 0.12)' : 'rgba(255, 122, 89, 0.14)')};
  color: ${({ $tone }) => ($tone === 'warm' ? '#fde68a' : '#fecaca')};
  font-size: 0.78rem;
  font-weight: 950;
  cursor: pointer;
  transition:
    transform 0.18s ease,
    border-color 0.18s ease,
    background-color 0.18s ease;

  &:hover:not(:disabled) {
    transform: translateY(-1px);
    border-color: ${({ $tone }) => ($tone === 'warm' ? 'rgba(250, 204, 21, 0.62)' : 'rgba(255, 122, 89, 0.62)')};
    background: ${({ $tone }) => ($tone === 'warm' ? 'rgba(250, 204, 21, 0.18)' : 'rgba(255, 122, 89, 0.2)')};
  }

  &:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }

  body[data-propig-design='codeit'] & {
    background: ${({ $tone }) => ($tone === 'warm' ? 'rgba(245, 159, 0, 0.12)' : 'rgba(255, 107, 107, 0.12)')};
    border-color: ${({ $tone }) => ($tone === 'warm' ? 'rgba(245, 159, 0, 0.32)' : 'rgba(255, 107, 107, 0.32)')};
    color: ${({ $tone }) => ($tone === 'warm' ? '#8a5a00' : '#b42318')};
  }
`;

const SubmitButton = styled.button<{ $formOpen?: boolean }>`
  position: relative;
  isolation: isolate;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 9px;
  min-width: 118px;
  height: 44px;
  padding: 0 16px 0 10px;
  border: 1px solid rgba(34, 197, 94, 0.72);
  border-radius: 8px;
  background: #22c55e;
  color: #04120a;
  font-weight: 950;
  cursor: pointer;
  overflow: hidden;
  box-shadow: 0 12px 28px rgba(34, 197, 94, 0.22);
  transition:
    transform 0.22s ease,
    opacity 0.2s ease,
    box-shadow 0.22s ease;

  &:hover {
    transform: translateY(-2px);
    background: #34d399;
    box-shadow: 0 18px 38px rgba(34, 197, 94, 0.24);
  }

  &:active {
    transform: translateY(0);
  }

  &:disabled {
    cursor: not-allowed;
    opacity: 0.48;
    transform: none;
    box-shadow: none;
  }

  span {
    white-space: nowrap;
  }

  @media (max-width: 720px) {
    display: ${({ $formOpen }) => ($formOpen ? 'inline-flex' : 'none')};
  }

  body[data-propig-design='codeit'] & {
    border-color: transparent;
    background: var(--codeit-primary);
    color: #ffffff;
    box-shadow: 0 12px 28px rgba(52, 81, 209, 0.18);
  }

  body[data-propig-design='codeit'] &:hover {
    background: var(--codeit-primary-hover);
    box-shadow: 0 18px 38px rgba(52, 81, 209, 0.2);
  }
`;

const ButtonIcon = styled.span`
  display: inline-grid;
  place-items: center;
  width: 28px;
  height: 28px;
  border-radius: 8px;
  background: rgba(4, 18, 10, 0.12);
`;

const Board = styled.div`
  ${surfaceStyles}
  min-width: 0;
  padding: 18px;
`;

const BoardToolbar = styled.div`
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 14px;
  margin-bottom: 16px;

  h2,
  p {
    margin: 0;
  }

  h2 {
    color: var(--text-bright);
    font-size: 1.05rem;
  }

  p {
    margin-top: 5px;
    color: var(--text-muted);
    font-size: 0.84rem;
  }

  @media (max-width: 720px) {
    flex-direction: column;
  }
`;

const CategoryFilterSection = styled.div`
  margin-bottom: 16px;
`;

const CategoryFilterHeader = styled.div`
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  margin-bottom: 8px;

  span {
    color: rgba(226, 232, 240, 0.82);
    font-size: 0.76rem;
    font-weight: 950;
  }

  strong {
    color: rgba(203, 213, 225, 0.62);
    font-size: 0.74rem;
    font-weight: 900;
  }

  body[data-propig-design='codeit'] & span {
    color: var(--codeit-text);
  }

  body[data-propig-design='codeit'] & strong {
    color: var(--codeit-muted);
  }
`;

const CategoryFilterRail = styled.div`
  display: flex;
  gap: 8px;
  padding: 2px 1px 5px;
  overflow-x: auto;
`;

const CategoryFilterButton = styled.button<{ $active: boolean; $accent: string; $ink: string }>`
  flex: 0 0 auto;
  min-height: 36px;
  max-width: 190px;
  padding: 0 6px 0 10px;
  border: 1px solid ${({ $active, $accent }) => ($active ? `${$accent}a8` : 'rgba(255, 255, 255, 0.12)')};
  border-radius: 999px;
  display: inline-flex;
  align-items: center;
  gap: 7px;
  background: ${({ $active, $accent }) => ($active ? `${$accent}33` : 'rgba(255, 255, 255, 0.035)')};
  color: ${({ $active }) => ($active ? '#fffdf5' : 'rgba(203, 213, 225, 0.82)')};
  font-size: 0.78rem;
  font-weight: 900;
  cursor: pointer;
  transition:
    transform 0.18s ease,
    border-color 0.18s ease,
    background-color 0.18s ease,
    color 0.18s ease;

  span {
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  strong {
    min-width: 24px;
    height: 24px;
    padding: 0 7px;
    border-radius: 999px;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    background: rgba(3, 7, 18, 0.42);
    color: ${({ $ink }) => $ink};
    font-size: 0.72rem;
    font-variant-numeric: tabular-nums;
  }

  &:hover {
    transform: translateY(-1px);
    border-color: ${({ $accent }) => `${$accent}a0`};
    color: #fffdf5;
  }

  &:focus-visible {
    outline: 2px solid ${({ $ink }) => $ink};
    outline-offset: 2px;
  }
`;

const FilterRail = styled.div`
  display: flex;
  gap: 4px;
  padding: 4px;
  border: 1px solid rgba(255, 255, 255, 0.1);
  border-radius: 10px;
  background: rgba(255, 255, 255, 0.04);

  @media (max-width: 720px) {
    width: 100%;
    overflow-x: auto;
  }
`;

const FilterButton = styled.button<{ $active: boolean }>`
  flex: 1 0 auto;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 7px;
  min-width: 64px;
  height: 34px;
  padding: 0 10px;
  border: 0;
  border-radius: 7px;
  background: ${({ $active }) => ($active ? 'rgba(250, 204, 21, 0.18)' : 'transparent')};
  color: ${({ $active }) => ($active ? '#fef3c7' : 'rgba(203, 213, 225, 0.8)')};
  font-weight: 900;
  cursor: pointer;
  transition:
    color 0.18s ease,
    background 0.18s ease;

  small {
    color: ${({ $active }) => ($active ? '#fde68a' : 'rgba(148, 163, 184, 0.9)')};
    font-size: 0.74rem;
    font-weight: 800;
    font-variant-numeric: tabular-nums;
  }

  &:hover {
    color: #f8fafc;
    background: ${({ $active }) => ($active ? 'rgba(250, 204, 21, 0.22)' : 'rgba(255, 255, 255, 0.06)')};
  }

  &:focus-visible {
    outline: 2px solid #facc15;
    outline-offset: 1px;
  }
`;

const GroupStack = styled.div`
  display: grid;
  gap: 22px;
`;

const GroupHeader = styled.div<{ $status: BucketStatus }>`
  display: flex;
  align-items: center;
  gap: 9px;
  margin: 0 2px 10px;

  h3 {
    margin: 0;
    color: ${({ $status }) => STATUS_TONE[$status].ink};
    font-size: 0.86rem;
    font-weight: 900;
  }

  span {
    min-width: 22px;
    height: 20px;
    padding: 0 6px;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    border-radius: 999px;
    background: ${({ $status }) => STATUS_TONE[$status].soft};
    color: ${({ $status }) => STATUS_TONE[$status].ink};
    font-size: 0.72rem;
    font-weight: 900;
    font-variant-numeric: tabular-nums;
  }

  &::after {
    content: '';
    flex: 1 1 auto;
    height: 1px;
    background: linear-gradient(90deg, ${({ $status }) => STATUS_TONE[$status].border}, transparent);
  }
`;

const CardGrid = styled.div`
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(268px, 1fr));
  gap: 12px;

  @media (max-width: 520px) {
    grid-template-columns: 1fr;
  }
`;

const BucketCard = styled.article<{ $status: BucketStatus; $accent: string }>`
  position: relative;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-height: 228px;
  padding: 16px 16px 14px 18px;
  border: 1px solid ${({ $status, $accent }) => ($status === 'done' ? STATUS_TONE.done.border : `${$accent}55`)};
  border-radius: 12px;
  background:
    linear-gradient(180deg, ${({ $accent }) => `${$accent}1f`}, transparent 92px),
    ${({ $status }) => ($status === 'done' ? 'rgba(20, 83, 45, 0.16)' : 'rgba(255, 255, 255, 0.045)')};
  overflow: hidden;
  animation: cardIn 0.46s cubic-bezier(0.2, 0.8, 0.2, 1) both;
  transition:
    transform 0.22s ease,
    border-color 0.22s ease,
    box-shadow 0.22s ease;

  &::before {
    content: '';
    position: absolute;
    inset: 0 auto 0 0;
    width: 4px;
    background: ${({ $accent }) => $accent};
  }

  &:hover {
    transform: translateY(-3px);
    border-color: ${({ $accent }) => `${$accent}99`};
    box-shadow: 0 18px 42px rgba(0, 0, 0, 0.3);
  }

  &:focus-within {
    border-color: ${({ $accent }) => `${$accent}aa`};
  }

  @keyframes cardIn {
    from {
      opacity: 0;
      transform: translateY(12px);
    }
    to {
      opacity: 1;
      transform: translateY(0);
    }
  }
`;

const CardHeader = styled.div`
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 6px;
  min-width: 0;
`;

const CategoryChip = styled.span<{ $accent: string; $ink: string }>`
  min-width: 0;
  max-width: 100%;
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 26px;
  padding: 0 10px 0 8px;
  border: 1px solid ${({ $accent }) => `${$accent}80`};
  border-radius: 999px;
  background: ${({ $accent }) => `${$accent}2e`};
  color: ${({ $ink }) => $ink};
  font-size: 0.76rem;
  font-weight: 900;

  svg {
    flex: 0 0 auto;
  }

  span {
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
`;

const PriorityMark = styled.span`
  display: inline-flex;
  align-items: center;
  gap: 4px;
  height: 26px;
  padding: 0 9px;
  border-radius: 999px;
  background: rgba(251, 146, 60, 0.16);
  color: #fdba74;
  font-size: 0.74rem;
  font-weight: 900;
`;

const DoneStamp = styled.span`
  margin-left: auto;
  display: inline-flex;
  align-items: center;
  gap: 5px;
  height: 26px;
  padding: 0 10px;
  border-radius: 999px;
  background: rgba(34, 197, 94, 0.2);
  color: #bbf7d0;
  font-size: 0.74rem;
  font-weight: 900;
  white-space: nowrap;
`;

const CardBody = styled.div`
  min-width: 0;

  h3 {
    display: flex;
    align-items: flex-start;
    gap: 6px;
    margin: 0 0 6px;
    color: var(--text-bright);
    font-size: 1.1rem;
    line-height: 1.38;
    overflow-wrap: anywhere;
    word-break: keep-all;
  }

  h3 svg {
    flex: 0 0 auto;
    margin-top: 4px;
    color: #4ade80;
  }

  p {
    display: -webkit-box;
    margin: 0;
    overflow: hidden;
    color: rgba(226, 232, 240, 0.74);
    font-size: 0.88rem;
    line-height: 1.58;
    overflow-wrap: anywhere;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 3;
  }

  p[data-empty='true'] {
    color: rgba(148, 163, 184, 0.82);
    font-style: italic;
  }
`;

const MetaText = styled.span`
  display: inline-flex;
  align-items: center;
  gap: 5px;
  min-width: 0;
  color: rgba(203, 213, 225, 0.8);
  font-size: 0.8rem;
`;

const DateMeta = styled.div`
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
  min-width: 0;
  margin-top: auto;
`;

const DDayBadge = styled.span<{ $tone: DDayTone }>`
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: 0 0 auto;
  min-height: 26px;
  padding: 0 10px;
  border: 1px solid ${({ $tone }) => DDAY_TONE[$tone].border};
  border-radius: 999px;
  background: ${({ $tone }) => DDAY_TONE[$tone].soft};
  color: ${({ $tone }) => DDAY_TONE[$tone].ink};
  font-size: 0.78rem;
  font-weight: 950;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
`;

const CardFooter = styled.div`
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding-top: 12px;
  border-top: 1px solid rgba(255, 255, 255, 0.07);
`;

const StatusStepper = styled.div`
  display: inline-flex;
  min-width: 0;
  padding: 3px;
  border: 1px solid rgba(255, 255, 255, 0.1);
  border-radius: 9px;
  background: rgba(2, 6, 23, 0.36);
`;

const StatusStep = styled.button<{ $status: BucketStatus; $active: boolean }>`
  display: inline-flex;
  align-items: center;
  gap: 4px;
  height: 28px;
  padding: 0 8px;
  border: 0;
  border-radius: 6px;
  background: ${({ $status, $active }) => ($active ? STATUS_TONE[$status].soft : 'transparent')};
  box-shadow: ${({ $status, $active }) => ($active ? `inset 0 0 0 1px ${STATUS_TONE[$status].border}` : 'none')};
  color: ${({ $status, $active }) => ($active ? STATUS_TONE[$status].ink : 'rgba(148, 163, 184, 0.92)')};
  font-size: 0.76rem;
  font-weight: 900;
  cursor: pointer;
  transition:
    color 0.18s ease,
    background-color 0.18s ease;

  &:hover {
    color: ${({ $status }) => STATUS_TONE[$status].ink};
  }

  &:focus-visible {
    outline: 2px solid ${({ $status }) => STATUS_TONE[$status].dot};
    outline-offset: 1px;
  }

  @media (max-width: 360px) {
    span {
      display: none;
    }
  }
`;

const CardActions = styled.div`
  display: flex;
  flex: 0 0 auto;
  justify-content: flex-end;
  gap: 6px;
`;

const IconButton = styled.button<{ $danger?: boolean }>`
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 34px;
  height: 34px;
  border: 1px solid rgba(226, 232, 240, 0.16);
  border-radius: 8px;
  background: rgba(15, 23, 42, 0.72);
  color: rgba(226, 232, 240, 0.9);
  cursor: pointer;
  box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.04);
  transition:
    transform 0.18s ease,
    background-color 0.18s ease,
    border-color 0.18s ease,
    color 0.18s ease;

  &:hover {
    transform: translateY(-1px);
    border-color: ${({ $danger }) => ($danger ? 'rgba(251, 113, 133, 0.5)' : 'rgba(34, 197, 94, 0.42)')};
    background: ${({ $danger }) => ($danger ? 'rgba(251, 113, 133, 0.14)' : 'rgba(34, 197, 94, 0.14)')};
    color: #ffffff;
  }

  &:focus-visible {
    outline: 2px solid #facc15;
    outline-offset: 2px;
  }

  &:disabled {
    opacity: 0.45;
    cursor: not-allowed;
    transform: none;
  }
`;

const TextAction = styled.button`
  height: 34px;
  padding: 0 12px;
  border: 1px solid rgba(52, 211, 153, 0.35);
  border-radius: 8px;
  background: rgba(52, 211, 153, 0.14);
  color: #a7f3d0;
  font-weight: 900;
  cursor: pointer;

  &:focus-visible {
    outline: 2px solid #34d399;
    outline-offset: 2px;
  }
`;

const EditForm = styled.div`
  position: relative;
`;

const EmptyState = styled.div`
  min-height: 260px;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  padding: 26px;
  border: 1px dashed rgba(255, 255, 255, 0.16);
  border-radius: 12px;
  color: var(--text-muted);
  text-align: center;
  word-break: keep-all;

  strong {
    color: var(--text-main);
  }
`;

const EmptyIcon = styled.span`
  display: grid;
  place-items: center;
  width: 56px;
  height: 56px;
  margin-bottom: 4px;
  border-radius: 16px;
  background: rgba(250, 204, 21, 0.12);
  color: #facc15;
`;

const CenteredPanel = styled.div`
  height: 100%;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 10px;
  background: var(--bg-base);
  color: var(--text-muted);

  .spin {
    animation: spin 1s linear infinite;
  }

  @keyframes spin {
    to {
      transform: rotate(360deg);
    }
  }
`;

const Gate = styled(CenteredPanel)`
  flex-direction: column;
  padding: 24px;
  text-align: center;
  background: var(--bg-base);

  body[data-propig-design='codeit'] & {
    background: var(--codeit-surface);
    color: var(--codeit-muted);
    border-radius: var(--codeit-radius);
    box-shadow: var(--codeit-shadow-md);
  }

  h1 {
    margin: 8px 0 0;
    max-width: 620px;
    color: var(--text-bright);
    font-size: clamp(1.8rem, 6vw, 3.2rem);
    line-height: 1.16;
    letter-spacing: 0;
    word-break: keep-all;
  }

  body[data-propig-design='codeit'] & h1 {
    color: var(--codeit-text);
  }

  p {
    max-width: 540px;
    margin: 4px 0 12px;
    line-height: 1.7;
  }
`;

const GateVisual = styled.div`
  position: relative;
  display: grid;
  place-items: center;
  width: 118px;
  height: 118px;
  border-radius: 28px;
  background: rgba(52, 211, 153, 0.18);
  color: #facc15;
  animation: floatBadge 3.8s ease-in-out infinite;

  span {
    position: absolute;
    inset: 12px;
    border: 1px solid rgba(255, 255, 255, 0.15);
    border-radius: 22px;
  }

  body[data-propig-design='codeit'] & {
    background: var(--codeit-primary-soft);
    color: var(--codeit-primary);
  }

  body[data-propig-design='codeit'] & span {
    border-color: var(--codeit-primary-border);
  }

  @keyframes floatBadge {
    0%,
    100% {
      transform: translateY(0);
    }
    50% {
      transform: translateY(-7px);
    }
  }
`;

const GateButton = styled.button`
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
  height: 44px;
  padding: 0 18px;
  border: 0;
  border-radius: 8px;
  background: var(--text-bright);
  color: #101318;
  font-weight: 900;
  cursor: pointer;

  &:disabled {
    opacity: 0.5;
    cursor: not-allowed;
  }

  body[data-propig-design='codeit'] & {
    background: var(--codeit-primary);
    color: #ffffff;
    box-shadow: 0 12px 28px rgba(52, 81, 209, 0.18);
  }
`;
