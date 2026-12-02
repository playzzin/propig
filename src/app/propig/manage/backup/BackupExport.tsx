'use client';

import { useState } from 'react';
import { Download } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { db } from '@/firebase/config';
import { backupFileName, buildGeuttunBackup, collectGeuttunBackup } from '@/lib/geuttunControl';
import { SignedOut } from '../devices/deviceUi';
import control from '../Control.module.css';
import styles from '../ManageShell.module.css';

export default function BackupExport() {
  const { currentUser, loading } = useAuth();
  const uid = currentUser?.uid ?? null;
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null);

  if (loading) return <div className={styles.skeleton} aria-busy="true" aria-label="불러오는 중" />;
  if (!uid) return <SignedOut />;

  async function download() {
    setBusy(true);
    setMessage(null);
    try {
      const now = new Date();
      const backup = buildGeuttunBackup(await collectGeuttunBackup(db, uid!, now));
      const blob = new Blob([JSON.stringify(backup, null, 2)], { type: 'application/json' });
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = backupFileName(now);
      document.body.appendChild(link);
      link.click();
      link.remove();
      window.setTimeout(() => URL.revokeObjectURL(url), 1000);
      setMessage({
        text: `백업 파일을 만들었습니다: 기기 ${backup.devices.length}대, 조합 ${backup.presets.length}개${backup.accountTheme ? ', 계정 테마' : ''}.`,
        error: false,
      });
    } catch (error) {
      const code = (error as { code?: string }).code;
      setMessage({
        text: code === 'permission-denied' ? '이 계정의 설정을 읽을 권한이 없습니다. 다시 로그인해 주세요.'
          : code === 'unavailable' ? '오프라인 상태라 백업을 만들지 못했습니다. 연결을 확인해 주세요.'
          : '백업을 만들지 못했습니다. 잠시 뒤 다시 시도해 주세요.',
        error: true,
      });
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className={control.optionsForm}>
      <p className={control.note}>
        기기 정보, 위젯 사본, 화면 정보, 조합, 계정 기본 테마를 JSON 파일 하나로 내려받습니다. 변경 요청 기록은 넣지 않습니다.
        각 문서는 정해진 설정 필드만 넣습니다. 인증 토큰·파일 경로·URL은 처음부터 저장하지 않으며, 내보낼 때도 한 번 더 걸러 냅니다. 글꼴은 기기마다 따로 정하는 설정이라 들어가지 않습니다.
      </p>
      <p className={control.note}>
        기기 이름·조합 이름처럼 직접 입력한 글자는 그대로 들어갑니다. 그 안의 주소(URL)·파일 경로·홈 폴더 경로·이메일·전화번호처럼 보이는 부분은 ‘[제외됨]’으로 가립니다.
      </p>
      <p className={control.note}>가져오기(복원)는 아직 지원하지 않습니다.</p>
      <div className={control.actions}>
        <button type="button" className={`${control.button} ${control.primary}`} onClick={() => void download()} disabled={busy}>
          <Download size={16} aria-hidden="true" /> {busy ? '만드는 중…' : 'JSON 백업 내려받기'}
        </button>
      </div>
      <p className={`${control.message} ${message?.error ? control.error : ''}`} role={message?.error ? 'alert' : 'status'}>{message?.text ?? ''}</p>
    </div>
  );
}
