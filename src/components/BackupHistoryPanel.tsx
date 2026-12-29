import React from 'react';
import { History, CheckCircle2, AlertTriangle, Clock } from 'lucide-react';
import { BackupHistoryItem } from '../types';

interface BackupHistoryPanelProps {
  history: BackupHistoryItem[];
  onClearHistory: () => void;
}

export const BackupHistoryPanel: React.FC<BackupHistoryPanelProps> = ({
  history,
  onClearHistory,
}) => {
  if (history.length === 0) {
    return (
      <div
        className="wpf-card wpf-native p-6 text-center"
        style={{
          backgroundColor: 'var(--wpf-bg-card)',
          border: '1px solid var(--wpf-border)',
          borderRadius: '8px',
        }}
      >
        <History className="w-8 h-8 mx-auto mb-2 opacity-60" style={{ color: 'var(--wpf-text-muted)' }} />
        <h3 className="text-sm font-bold" style={{ color: 'var(--wpf-text-primary)' }}>
          아직 수행된 백업 및 복사 이력이 없습니다
        </h3>
        <p className="text-xs mt-1" style={{ color: 'var(--wpf-text-secondary)' }}>
          인증서를 USB 메모리나 다른 드라이브로 복사하면 이력과 SHA-256 무결성 검증 기록이 여기에 표시됩니다.
        </p>
      </div>
    );
  }

  return (
    <div className="bg-white rounded-xl border border-slate-200 shadow-sm p-5">
      <div className="flex items-center justify-between mb-4">
        <div className="flex items-center gap-2">
          <div className="w-8 h-8 rounded-lg bg-emerald-100 text-emerald-700 flex items-center justify-center">
            <History className="w-4 h-4" />
          </div>
          <div>
            <h3 className="text-sm font-bold text-slate-800">
              최근 디스크 복사 및 백업 이력 ({history.length}건)
            </h3>
            <p className="text-xs text-slate-500">
              수행된 디스크 복사 세션과 SHA-256 무결성 검증 기록입니다.
            </p>
          </div>
        </div>

        <button
          type="button"
          onClick={onClearHistory}
          className="text-xs text-slate-400 hover:text-slate-600 transition-colors cursor-pointer"
        >
          기록 지우기
        </button>
      </div>

      <div className="divide-y divide-slate-100">
        {history.map((item, index) => {
          const isSuccess = item.status !== 'failed';
          const isVerified = isSuccess && Boolean(item.hashCheckPassed);
          const badgeClass = !isSuccess
            ? 'bg-rose-100 text-rose-800'
            : isVerified
              ? 'bg-emerald-100 text-emerald-800'
              : 'bg-amber-100 text-amber-800';
          const badgeLabel = !isSuccess
            ? '복사 실패'
            : isVerified
              ? 'SHA-256 검증 통과'
              : '무결성 미검증';

          return (
            <div key={item.id} className="py-3 flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 text-xs group">
              <div className="flex items-start gap-2.5">
                <span className="mt-1.5 w-5 text-center font-mono font-bold text-[10px] text-slate-400 shrink-0">{index + 1}</span>
                <div
                  className={`w-7 h-7 rounded-full flex items-center justify-center shrink-0 mt-0.5 border ${
                    !isSuccess
                      ? 'bg-rose-50 text-rose-600 border-rose-200'
                      : isVerified
                        ? 'bg-emerald-50 text-emerald-600 border-emerald-200'
                        : 'bg-amber-50 text-amber-600 border-amber-200'
                  }`}
                >
                  {isVerified ? (
                    <CheckCircle2 className="w-4 h-4" />
                  ) : (
                    <AlertTriangle className="w-4 h-4" />
                  )}
                </div>
                <div>
                  <div className="font-semibold text-slate-900 flex items-center gap-2">
                    <span>{item.targetDisk}</span>
                    <span className={`text-[11px] font-normal px-2 py-0.2 rounded ${badgeClass}`}>
                      {badgeLabel}
                    </span>
                  </div>
                  <div className="text-slate-500 mt-0.5">
                    포함된 사용자 ({item.certificatesCount}명): <span className="font-medium text-slate-700">{item.certNames.join(', ')}</span>
                  </div>
                </div>
              </div>

              <div className="flex items-center gap-2 text-slate-400 text-[11px] shrink-0 sm:self-center">
                <Clock className="w-3.5 h-3.5" />
                <span>{item.timestamp}</span>
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
};
