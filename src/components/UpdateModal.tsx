import React, { useState, useEffect } from 'react';
import {
  Sparkles,
  X,
  ShieldCheck,
  CheckCircle2,
  Tag,
  RefreshCw,
  Search,
  ExternalLink
} from 'lucide-react';
import {
  UpdateInfo,
  checkForAppUpdates
} from '../utils/updateChecker';

interface UpdateModalProps {
  updateInfo: UpdateInfo | null;
  isOpen: boolean;
  onClose: () => void;
  onRecheck?: () => Promise<void> | void;
  isChecking?: boolean;
}

export const UpdateModal: React.FC<UpdateModalProps> = ({
  updateInfo,
  isOpen,
  onClose,
  onRecheck,
  isChecking = false,
}) => {
  const [internalChecking, setInternalChecking] = useState(false);
  const [currentInfo, setCurrentInfo] = useState<UpdateInfo | null>(updateInfo);

  useEffect(() => {
    setCurrentInfo(updateInfo);
  }, [updateInfo]);

  if (!isOpen || !currentInfo) return null;

  const isUpToDate = !currentInfo.hasUpdate;
  const loading = isChecking || internalChecking;

  const handleManualCheckNow = async () => {
    setInternalChecking(true);
    try {
      if (onRecheck) {
        await onRecheck();
      } else {
        const info = await checkForAppUpdates();
        setCurrentInfo(info);
      }
    } catch {
      // Handled internally
    } finally {
      setInternalChecking(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-slate-900/60 backdrop-blur-xs animate-fadeIn">
      <div className="bg-white rounded-2xl shadow-2xl border border-slate-200 w-full max-w-xl overflow-hidden animate-scaleIn">
        {/* Header */}
        <div className={`px-6 py-5 text-white flex items-center justify-between ${
          isUpToDate
            ? 'bg-gradient-to-r from-emerald-700 to-teal-800'
            : 'bg-gradient-to-r from-blue-700 via-indigo-700 to-blue-900'
        }`}>
          <div className="flex items-center gap-3">
            <div className="w-10 h-10 rounded-xl bg-white/10 flex items-center justify-center border border-white/20">
              {isUpToDate ? (
                <CheckCircle2 className="w-5 h-5 text-emerald-300" />
              ) : (
                <Sparkles className="w-5 h-5 text-amber-300 animate-pulse" />
              )}
            </div>
            <div>
              <h3 className="text-base sm:text-lg font-bold">
                {isUpToDate ? '최신 버전을 사용 중입니다' : '새 업데이트가 있습니다'}
              </h3>
              <p className="text-xs text-white/80">
                {isUpToDate
                  ? `현재 최신 버전(v${currentInfo.currentVersion})을 사용 중입니다.`
                  : `GitHub 릴리스 페이지에서 v${currentInfo.latestVersion} 설치 파일을 내려받을 수 있습니다.`}
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="p-1.5 rounded-lg text-white/80 hover:text-white hover:bg-white/10 transition-colors cursor-pointer"
            title="닫기"
          >
            <X className="w-5 h-5" />
          </button>
        </div>

        {/* Content */}
        <div className="p-6 space-y-4 max-h-[75vh] overflow-y-auto">
          {/* Version Comparison Card */}
          <div className="bg-slate-50 border border-slate-200/80 rounded-xl p-4 flex items-center justify-around text-center">
            <div>
              <span className="text-[11px] font-medium text-slate-500 block mb-0.5">내 현재 버전</span>
              <span className="text-sm font-bold text-slate-700 px-2.5 py-1 bg-white border border-slate-200 rounded-lg inline-block shadow-2xs font-mono">
                v{currentInfo.currentVersion}
              </span>
            </div>
            <div className="text-slate-300 text-lg font-bold">➔</div>
            <div>
              <span className="text-[11px] font-medium text-slate-500 block mb-0.5">최신 배포 버전</span>
              <span className={`text-sm font-bold px-2.5 py-1 rounded-lg inline-block shadow-2xs font-mono ${
                currentInfo.hasUpdate
                  ? 'bg-blue-50 text-blue-700 border border-blue-200 ring-2 ring-blue-500/20'
                  : 'bg-emerald-50 text-emerald-700 border border-emerald-200'
              }`}>
                v{currentInfo.latestVersion}
              </span>
            </div>
          </div>

          {/* Interactive Manual Update Check Toolbar */}
          <div className="p-3.5 bg-sky-50/70 border border-sky-200 rounded-xl flex flex-col sm:flex-row items-center justify-between gap-3 shadow-2xs">
            <div className="text-left w-full sm:w-auto">
              <span className="text-xs font-bold text-sky-950 flex items-center gap-1.5">
                <Search className="w-3.5 h-3.5 text-sky-600" />
                <span>최신 배포 버전 실시간 검사</span>
              </span>
              <p className="text-[11px] text-sky-800 mt-0.5">
                {loading
                  ? '최신 배포 정보를 실시간 조회하는 중입니다...'
                  : currentInfo.checkedAt
                    ? `마지막 확인: ${currentInfo.checkedAt}`
                    : '버튼을 눌러 최신 버전 여부를 다시 검사할 수 있습니다.'}
              </p>
            </div>
            <button
              type="button"
              onClick={handleManualCheckNow}
              disabled={loading}
              className="w-full sm:w-auto inline-flex items-center justify-center gap-2 px-3.5 py-2 bg-sky-600 hover:bg-sky-700 disabled:bg-sky-400 text-white rounded-lg text-xs font-bold shadow-xs hover:shadow transition-all cursor-pointer shrink-0"
            >
              <RefreshCw className={`w-3.5 h-3.5 ${loading ? 'animate-spin' : ''}`} />
              <span>{loading ? '검사 중...' : '지금 수동 확인'}</span>
            </button>
          </div>

          {/* Source Badge & Checked Timestamp */}
          <div className="flex items-center justify-between text-[11px] px-1 text-slate-500">
            <span className="flex items-center gap-1">
              <Tag className="w-3.5 h-3.5 text-slate-400" />
              감지 출처: <strong className="text-slate-700">
                {currentInfo.detectionSource === 'release_latest' && '공식 릴리스 채널 (/releases/latest)'}
                {currentInfo.detectionSource === 'releases_list' && '릴리스 목록 채널 (/releases)'}
                {currentInfo.detectionSource === 'git_tags' && '버전 태그 채널 (/tags)'}
                {currentInfo.detectionSource === 'offline' && '오프라인 (캐시/기본값)'}
                {!currentInfo.detectionSource && '배포 API'}
              </strong>
            </span>
            {currentInfo.checkedAt && (
              <span className="text-slate-400">확인: {currentInfo.checkedAt}</span>
            )}
          </div>

          {/* Release Highlights / Notes */}
          {currentInfo.hasUpdate && (
            <div className="space-y-2">
              <div className="flex items-center justify-between">
                <span className="text-xs font-bold text-slate-700 flex items-center gap-1.5">
                  <ShieldCheck className="w-4 h-4 text-blue-600" />
                  주요 업데이트 내용 ({currentInfo.releaseName})
                </span>
                {currentInfo.publishedAt && (
                  <span className="text-[11px] text-slate-400">
                    배포일: {currentInfo.publishedAt}
                  </span>
                )}
              </div>
              <div className="bg-slate-900 text-slate-100 rounded-xl p-3.5 text-xs max-h-40 overflow-y-auto font-mono whitespace-pre-wrap leading-relaxed shadow-inner border border-slate-800">
                {currentInfo.releaseNotes}
              </div>
            </div>
          )}

          {isUpToDate && (
            <div className="bg-emerald-50 border border-emerald-200 rounded-xl p-4 text-xs text-emerald-800 space-y-1">
              <p className="font-bold flex items-center gap-1.5">
                <CheckCircle2 className="w-4 h-4 text-emerald-600" />
                최신 버전이 적용되어 있습니다.
              </p>
              <p className="text-emerald-700 pl-5.5">
                데스크톱(WPF) 버전에서는 앱 내부 자동 다운로드 및 무결성 검증 후 업데이트됩니다.
              </p>
            </div>
          )}
        </div>

        {/* Footer Actions */}
        <div className="px-6 py-4 bg-slate-50 border-t border-slate-200 flex flex-wrap items-center justify-between gap-2.5">
          <span className="text-[11px] text-slate-500">
            웹 환경에서는 GitHub 릴리스에서 직접 설치 파일을 내려받습니다.
          </span>

          <div className="flex items-center gap-2 ml-auto">
            <button
              type="button"
              onClick={onClose}
              className="px-4 py-2 text-xs font-semibold text-slate-600 hover:text-slate-800 hover:bg-slate-200/60 rounded-lg transition-colors cursor-pointer"
            >
              닫기
            </button>

            <a
              href={currentInfo.releaseUrl}
              target="_blank"
              rel="noopener noreferrer"
              className="inline-flex items-center gap-1.5 px-4 py-2 bg-emerald-600 hover:bg-emerald-700 text-white rounded-lg text-xs font-bold shadow-md hover:shadow-lg transition-all"
            >
              <ExternalLink className="w-3.5 h-3.5" />
              <span>{currentInfo.hasUpdate ? '릴리스에서 다운로드' : 'GitHub 릴리스 보기'}</span>
            </a>
          </div>
        </div>
      </div>
    </div>
  );
};
