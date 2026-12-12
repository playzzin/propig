import styled from 'styled-components';
import { MEMO_CATEGORY_COLORS } from '@/utils/memoCategories';

export const Workspace = styled.section<{ $editing?: boolean }>`
  height: 100%; min-height: 0; min-width: 0; display: flex; flex-direction: column;
  border: 1px solid var(--border-subtle); border-radius: 12px; overflow: hidden;
  background: var(--bg-card); color: var(--text-main);
  button, input, select, textarea { font: inherit; }
  button { touch-action: manipulation; }
  button:focus-visible, input:focus-visible, select:focus-visible, textarea:focus-visible {
    outline: 2px solid var(--primary-light); outline-offset: 2px;
  }
  button:disabled { cursor: not-allowed; opacity: .5; }
  input, textarea, select { color: var(--text-main); background: var(--bg-card); border: 1px solid var(--border-subtle); border-radius: 8px; min-width: 0; }
  input, select { min-height: 34px; padding: 5px 9px; }
  option { background: var(--bg-card); }
  input::placeholder, textarea::placeholder { color: var(--text-muted); opacity: .9; }
  @media(max-width: 720px) {
    > [data-memo-controls] { display: ${({ $editing }) => $editing ? 'none' : undefined}; }
  }
`;
/** The one row above the list: new memo, search, checklist, options. */
export const Toolbar = styled.div`
  display: flex; align-items: center; gap: 6px; padding: 7px 8px; flex-shrink: 0;
  border-bottom: 1px solid var(--border-subtle);
  @media(max-width: 720px) { padding: 6px; }
`;
export const Search = styled.label`
  flex: 1 1 140px; min-width: 0; position: relative; display: flex; align-items: center;
  > svg { position: absolute; left: 9px; color: var(--text-muted); pointer-events: none; }
  input { width: 100%; padding-left: 30px; }
`;
export const Button = styled.button<{ $primary?: boolean; $danger?: boolean }>`
  min-height: 34px; padding: 5px 10px; border-radius: 8px; display: inline-flex;
  gap: 5px; align-items: center; justify-content: center; cursor: pointer; flex-shrink: 0;
  border: 1px solid ${({ $primary }) => $primary ? 'var(--primary-light)' : 'var(--border-subtle)'}; font-size: .82rem !important; font-weight: 700 !important;
  color: ${({ $primary, $danger }) => $primary ? 'var(--bg-card)' : $danger ? 'var(--danger, #ef4444)' : 'var(--text-main)'};
  background: ${({ $primary }) => $primary ? 'var(--primary-light)' : 'transparent'};
  &:hover { filter: brightness(1.12); border-color: var(--primary-light); }
  &[aria-pressed='true'], &[aria-expanded='true'] { border-color: var(--primary-light); color: var(--primary-light); background: var(--bg-card); }
`;
export const IconButton = styled(Button)`
  width: 34px; padding: 0;
`;
/** List options (sort, type, pinned, tags, multi-select), folded away until asked for. */
export const Options = styled.div`
  display: flex; flex-wrap: wrap; align-items: center; gap: 6px; padding: 6px 8px; flex-shrink: 0;
  border-bottom: 1px solid var(--border-subtle); background: var(--bg-main, var(--bg-card));
  select { max-width: 160px; }
  @media(max-width: 720px) { select { flex: 1; max-width: none; } }
`;
/** Category chips: a memo's colour is its category. */
export const Categories = styled.div`
  display: flex; gap: 4px; align-items: center; padding: 5px 8px; overflow-x: auto; flex-shrink: 0;
  border-bottom: 1px solid var(--border-subtle); scrollbar-width: thin;
`;
export const Chip = styled.button`
  min-height: 28px; padding: 2px 9px; border-radius: 999px; display: inline-flex; align-items: center; gap: 5px;
  flex-shrink: 0; white-space: nowrap; cursor: pointer; font-size: .78rem !important; font-weight: 700 !important;
  border: 1px solid transparent; background: transparent; color: var(--text-main);
  small { color: var(--text-muted); font-size: .72rem; font-weight: 600; }
  &:hover { background: var(--bg-main, var(--bg-card)); }
  &[aria-pressed='true'] { border-color: var(--primary-light); background: var(--bg-main, var(--bg-card)); }
`;
export const Dot = styled.span<{ $color: string; $size?: number }>`
  width: ${({ $size }) => $size ?? 9}px; height: ${({ $size }) => $size ?? 9}px; border-radius: 50%; flex-shrink: 0;
  background: ${({ $color }) => $color}; box-shadow: inset 0 0 0 1px rgba(0, 0, 0, .12);
`;
export const CategoryEditor = styled.div`
  display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 6px 10px; padding: 8px; flex-shrink: 0;
  border-bottom: 1px solid var(--border-subtle); background: var(--bg-main, var(--bg-card));
  label { display: flex; align-items: center; gap: 7px; min-width: 0; }
  input { flex: 1; width: 0; }
  > p { grid-column: 1 / -1; margin: 0; display: flex; align-items: center; gap: 8px; font-size: .76rem; color: var(--text-muted); }
  > p span { flex: 1; }
`;
export const Body = styled.div<{ $editing: boolean }>`
  display: grid; grid-template-columns: minmax(220px, 30%) minmax(0, 1fr); flex: 1; min-height: 0;
  @media(max-width: 720px) {
    display: flex; flex-direction: column;
    > [data-smart-memo-list] { display: ${({ $editing }) => $editing ? 'none' : 'flex'}; }
    > [data-smart-memo-editor] { display: ${({ $editing }) => $editing ? 'flex' : 'none'}; }
  }
`;
export const List = styled.div`
  min-width: 0; overflow-y: auto; border-right: 1px solid var(--border-subtle);
  display: flex; flex-direction: column; padding: 4px; gap: 1px;
  > button { margin: 2px 2px 4px; align-self: flex-start; min-height: 28px; }
  @media(max-width: 720px) { border-right: 0; flex: 1; }
`;
/** One line per memo: category dot, title (the first line), pin. */
export const ListRow = styled.div<{ $active: boolean }>`
  flex-shrink: 0; display: flex; gap: 4px; align-items: center; padding: 0 4px; min-height: 34px;
  content-visibility: auto; contain-intrinsic-size: auto 34px; border-radius: 7px;
  background: ${({ $active }) => $active ? 'var(--bg-main, var(--bg-card))' : 'transparent'};
  box-shadow: ${({ $active }) => $active ? 'inset 0 0 0 1px var(--primary-light)' : 'none'};
  &:hover { background: var(--bg-main, var(--bg-card)); }
  input { min-height: 18px; width: 16px; height: 16px; margin: 0 2px; padding: 0; accent-color: var(--primary-light); }
  > button { min-width: 0; flex: 1; display: flex; align-items: center; gap: 8px; min-height: 34px; padding: 0 6px;
    text-align: left; background: none; color: inherit; border: 0; cursor: pointer; }
  > button > strong { flex: 1; min-width: 0; font-size: .88rem; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  > button > svg { flex-shrink: 0; color: var(--text-muted); }
  > button > small { flex-shrink: 0; color: var(--text-muted); font-size: .72rem; }
  @media(max-width: 720px) { min-height: 42px; > button { min-height: 42px; } > button > strong { font-size: .95rem; } }
`;
export const Editor = styled.div`
  display: flex; flex-direction: column; min-width: 0; min-height: 0; overflow-y: auto;
  padding: 10px 16px 12px; gap: 10px; flex: 1;
  @media(max-width: 720px) { padding: 8px 10px; }
`;
export const EditorHeader = styled.div`
  display: flex; align-items: center; gap: 4px; flex-wrap: wrap;
  > small { color: var(--text-muted); font-size: .74rem; margin-right: auto; }
`;
export const Swatches = styled.div`
  display: flex; align-items: center; gap: 2px; margin-right: auto; flex-wrap: wrap;
`;
export const Swatch = styled.button<{ $color: string }>`
  width: 28px; height: 28px; border-radius: 50%; border: 2px solid transparent; padding: 0; cursor: pointer;
  background: transparent; display: inline-flex; align-items: center; justify-content: center;
  &::before { content: ''; width: 16px; height: 16px; border-radius: 50%; background: ${({ $color }) => $color}; box-shadow: inset 0 0 0 1px rgba(0, 0, 0, .15); }
  &[aria-pressed='true'] { border-color: ${({ $color }) => $color}; }
  &:hover::before { transform: scale(1.12); }
`;
export const BackButton = styled(Button)`
  display: none; @media(max-width: 720px) { display: inline-flex; }
`;
export const Title = styled.input`
  width: 100%; font-size: 1.15rem !important; font-weight: 800 !important; padding: 6px 0 !important;
  border: 0 !important; border-radius: 0 !important; border-bottom: 1px solid var(--border-subtle) !important;
`;
export const Content = styled.textarea`
  width: 100%; min-height: 260px; resize: none; padding: 10px 12px; line-height: 1.75; flex: 1;
  @media(max-width: 720px) { min-height: 220px; }
`;
export const Meta = styled.div`
  display: flex; flex-wrap: wrap; gap: 8px; align-items: center; padding: 8px; border-radius: 8px;
  border: 1px solid var(--border-subtle);
  label { display: flex; align-items: center; gap: 6px; font-size: .8rem; color: var(--text-muted); }
`;
export const Tags = styled.div`
  display: flex; flex-wrap: wrap; align-items: center; gap: 6px; flex: 1 1 260px;
  button { min-height: 30px; max-width: 100%; overflow-wrap: anywhere; }
  form { display: flex; flex: 1 1 160px; gap: 6px; }
  input { width: 130px; flex: 1; }
`;
export const Checklist = styled.div`
  display: flex; flex-direction: column; gap: 8px;
  > p { margin: 0; color: var(--text-muted); font-size: .82rem; }
  progress { width: 100%; height: 5px; accent-color: var(--primary-light); border: 0; }
  progress::-webkit-progress-bar { background: var(--border-subtle); border-radius: 4px; }
  progress::-webkit-progress-value { background: var(--primary-light); border-radius: 4px; }
  progress::-moz-progress-bar { background: var(--primary-light); border-radius: 4px; }
`;
export const CheckRow = styled.div`
  display: flex; align-items: center; gap: 6px;
  input[type='checkbox'] { width: 20px; height: 20px; min-height: 20px; accent-color: var(--primary-light); flex-shrink: 0; }
  input[type='text'] { width: 0; flex: 1; }
  button { width: 34px; min-height: 34px; padding: 5px; }
`;
export const CommentArea = styled.div`
  margin: 5px 0 10px 28px; padding-left: 10px; border-left: 2px solid var(--border-subtle);
  p { display: flex; align-items: center; gap: 6px; font-size: .8rem; color: var(--text-muted); overflow-wrap: anywhere; }
  p span { flex: 1; min-width: 0; white-space: pre-wrap; }
  form { display: flex; gap: 6px; } input { width: 0; flex: 1; }
`;
export const Notice = styled.div`
  padding: 6px 10px; font-size: .8rem; line-height: 1.5; color: var(--text-muted);
  border-bottom: 1px solid var(--border-subtle); display: flex; gap: 6px; align-items: center; flex-wrap: wrap;
  span { flex: 1; min-width: 160px; overflow-wrap: anywhere; }
`;
export const Empty = styled.div`
  display: flex; flex: 1; min-height: 180px; flex-direction: column; align-items: center; justify-content: center;
  gap: 10px; padding: 20px; text-align: center; color: var(--text-muted);
  strong { color: var(--text-main); } p { margin: 0; font-size: .85rem; line-height: 1.6; }
`;
export const COLORS = MEMO_CATEGORY_COLORS;
