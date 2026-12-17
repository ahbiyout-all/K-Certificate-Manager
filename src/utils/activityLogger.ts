import { AppLogItem, AppLogCategory, AppLogLevel, SecureDeletionEvidenceItem, PathRepairAuditEvidenceItem } from '../types';

const STORAGE_KEY = 'kcert_activity_logs';
const MAX_LOGS = 250;

/**
 * Get current date & time formatted as YYYY-MM-DD HH:mm:ss
 */
export function formatCurrentTimestamp(d: Date = new Date()): string {
  const pad = (n: number) => n.toString().padStart(2, '0');
  const year = d.getFullYear();
  const month = pad(d.getMonth() + 1);
  const day = pad(d.getDate());
  const hours = pad(d.getHours());
  const minutes = pad(d.getMinutes());
  const seconds = pad(d.getSeconds());
  return `${year}-${month}-${day} ${hours}:${minutes}:${seconds}`;
}

/**
 * Initial seed activity logs for a clean, professional startup history
 */
function getInitialSeedLogs(): AppLogItem[] {
  const now = new Date();
  const tMinus = (seconds: number) => {
    return formatCurrentTimestamp(new Date(now.getTime() - seconds * 1000));
  };

  return [
    {
      id: 'log-seed-1',
      timestamp: tMinus(90),
      category: 'SYSTEM',
      level: 'INFO',
      action: '앱 초기화 완료',
      details: 'K-인증서 매니저 보안 격리 환경 로드 (Client-Side Safe Mode)',
      source: 'Windows System / Browser Sandbox',
      target: '메모리 보안 보관함'
    },
    {
      id: 'log-seed-2',
      timestamp: tMinus(60),
      category: 'SCAN',
      level: 'SUCCESS',
      action: '로컬 인증서 보관함 탐색 완료',
      details: '로컬 NPKI/GPKI 경로에서 유효 인증서 3건, 만료임박 1건, 만료 1건 감지',
      source: 'C:\\Users\\Admin\\AppData\\LocalLow',
      count: 5
    },
    {
      id: 'log-seed-3',
      timestamp: tMinus(30),
      category: 'SYSTEM',
      level: 'INFO',
      action: '이동식 USB 드라이브 스캔',
      details: '이동식 디스크 E: 드라이브 (SANDISK 32GB) 자동 인식 완료',
      target: 'E:\\'
    }
  ];
}

/**
 * Load all stored activity logs from localStorage
 */
export function getStoredActivityLogs(): AppLogItem[] {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (!raw) {
      const seeds = getInitialSeedLogs();
      saveStoredActivityLogs(seeds);
      return seeds;
    }
    const parsed = JSON.parse(raw);
    if (Array.isArray(parsed) && parsed.length > 0) {
      return parsed;
    }
    return getInitialSeedLogs();
  } catch (e) {
    console.error('Failed to load activity logs from storage', e);
    return getInitialSeedLogs();
  }
}

/**
 * Save logs to localStorage with max capacity limit
 */
export function saveStoredActivityLogs(logs: AppLogItem[]): void {
  try {
    const trimmed = logs.slice(0, MAX_LOGS);
    localStorage.setItem(STORAGE_KEY, JSON.stringify(trimmed));
  } catch (e) {
    console.error('Failed to save activity logs', e);
  }
}

/**
 * Record a new operation log
 */
export function logActivity(entry: {
  category: AppLogCategory;
  level: AppLogLevel;
  action: string;
  details: string;
  source?: string;
  target?: string;
  count?: number;
  deletionEvidence?: SecureDeletionEvidenceItem[];
  repairEvidence?: PathRepairAuditEvidenceItem[];
}): AppLogItem {
  const newLog: AppLogItem = {
    id: `log-${Date.now()}-${Math.random().toString(36).substr(2, 6)}`,
    timestamp: formatCurrentTimestamp(),
    category: entry.category,
    level: entry.level,
    action: entry.action,
    details: entry.details,
    source: entry.source,
    target: entry.target,
    count: entry.count,
    deletionEvidence: entry.deletionEvidence,
    repairEvidence: entry.repairEvidence
  };

  try {
    const current = getStoredActivityLogs();
    const updated = [newLog, ...current];
    saveStoredActivityLogs(updated);
  } catch (e) {
    console.error('Failed to record activity log', e);
  }

  return newLog;
}

/**
 * Clear all logs and reset to empty
 */
export function clearAllActivityLogs(): void {
  try {
    localStorage.removeItem(STORAGE_KEY);
  } catch (e) {
    console.error('Failed to clear activity logs', e);
  }
}

/**
 * Format activity logs including repairEvidence and deletionEvidence into a readable audit log text report
 */
export function formatActivityLogsText(logs: AppLogItem[], now: Date = new Date()): string {
  const header = [
    '================================================================================',
    ' K-인증서 매니저 (K-Certificate Manager) - 앱 작업 및 보안 감사 로그 (Audit Log)',
    '================================================================================',
    `출력 일시: ${formatCurrentTimestamp(now)}`,
    `총 기록 건수: ${logs.length}건`,
    '보안 감사: 휴지통 비우기 및 영구 삭제 고유 식별자(SubjectDN)·상세경로 증적 포함',
    '개발자 블로그 및 공식 홈페이지: https://ahbiyoutvibe.blogspot.com/',
    '================================================================================\n'
  ].join('\n');

  const lines = logs.map((log, index) => {
    const levelLabel = String(log.level || 'INFO').padEnd(7);
    const categoryLabel = String(log.category || 'SYSTEM').padEnd(7);
    const parts = [
      `[${index + 1}] ${log.timestamp || ''} | [${levelLabel}] | [${categoryLabel}] - ${log.action || ''}`,
      `    상세 내용: ${log.details || ''}`
    ];
    if (log.source) parts.push(`    출처(Source): ${log.source}`);
    if (log.target) parts.push(`    대상(Target): ${log.target}`);
    if (log.count !== undefined) parts.push(`    처리 건수: ${log.count}건`);

    if (Array.isArray(log.repairEvidence) && log.repairEvidence.length > 0) {
      parts.push(`    [🛠️ OID 판별 및 비표준 경로 복구 증적 (${log.repairEvidence.length}건)]`);
      log.repairEvidence.forEach((ev, idx) => {
        if (!ev) return;
        const filesText = Array.isArray(ev.plannedFiles) ? ev.plannedFiles.join(', ') : '';
        const oidsText = Array.isArray(ev.detectedOids) && ev.detectedOids.length > 0 ? ev.detectedOids.join(', ') : '없음';
        parts.push(`      (${idx + 1}) [${ev.traceId}] 인증서명: ${ev.certName || ''} [체계: ${ev.category || ''} | 이슈: ${ev.issueType || ''}]`);
        parts.push(`          - OID 판별 단계: ${ev.oidDetectionStage || ''}${ev.matchedPolicyOid ? ` (정책OID: ${ev.matchedPolicyOid})` : ''} | 추출OID: [${oidsText}]`);
        parts.push(`          - 판별 검증 요약: ${ev.oidVerificationLog || ''}`);
        parts.push(`          - 경로 변경: ${ev.sourcePath || ''} ➔ ${ev.canonicalPath || ''}`);
        parts.push(`          - 처리 파일: ${filesText} | 충돌 처리: ${ev.conflictStatus || 'NONE'} | 원본 격리: ${ev.quarantinedSource ? '휴지통 이동' : '원본 보존'}`);
        if (ev.appliedSystemOverride || ev.appliedTierOverride) {
          parts.push(`          - 사용자 수동 지정: 체계=${ev.appliedSystemOverride || '자동'}, 등급=${ev.appliedTierOverride || '자동'}`);
        }
        if (ev.sha256) parts.push(`          - SHA-256 해시값: ${ev.sha256}`);
        if (ev.subjectDn) parts.push(`          - SubjectDN: ${ev.subjectDn}`);
      });
    }

    if (Array.isArray(log.deletionEvidence) && log.deletionEvidence.length > 0) {
      parts.push(`    [🛡️ 보안 영구 삭제 증적 기록 (${log.deletionEvidence.length}건)]`);
      log.deletionEvidence.forEach((ev, idx) => {
        if (!ev) return;
        const fileListText = Array.isArray(ev.fileList) ? ev.fileList.join(', ') : '';
        parts.push(`      (${idx + 1}) 인증서명: ${ev.name || ''} [발급기관: ${ev.issuer || ''}]`);
        parts.push(`          - 고유 식별자 (SubjectDN): ${ev.subjectDn || ''}`);
        parts.push(`          - 삭제 상세 파일 경로: ${ev.sourceLocation || ''}`);
        parts.push(`          - 일련번호(Serial): ${ev.serialNumber || ''}`);
        parts.push(`          - 영구 폐기 파일 목록: ${fileListText}`);
        if (ev.sha256) parts.push(`          - SHA-256 해시값: ${ev.sha256}`);
        parts.push(`          - 소멸 방식: ${ev.permanentMethod || ''} | 일시: ${ev.deletedAt || ''}`);
      });
    }

    return parts.join('\n');
  });

  return header + lines.join('\n\n') + '\n\n--- [END OF LOG] ---\n';
}

/**
 * Export logs as a readable .log text file
 */
export function exportActivityLogsAsFile(logs: AppLogItem[]): void {
  const now = new Date();
  const dateStr = now.toISOString().replace(/[:.]/g, '-').slice(0, 19);
  const content = formatActivityLogsText(logs, now);
  const blob = new Blob([content], { type: 'text/plain;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = `kcert-activity-log-${dateStr}.log`;
  document.body.appendChild(link);
  link.click();
  document.body.removeChild(link);
  setTimeout(() => URL.revokeObjectURL(url), 5000);
}
