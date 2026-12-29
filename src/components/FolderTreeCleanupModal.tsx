import React, { useState, useEffect, useMemo } from 'react';
import {
  Check,
  FileWarning,
  FolderCheck,
  FolderMinus,
  FolderSearch,
  RefreshCw,
  ShieldCheck,
  Sparkles,
  Trash2,
  X,
} from 'lucide-react';
import { CertificateItem, SearchPath } from '../types';
import {
  CleanupItemKind,
  executeDirectoryHandleCleanup,
  FolderTreeCleanupResult,
  FolderTreeScanResult,
  RealFsCleanupPlan,
  scanDirectoryHandleForCleanup,
  scanVirtualFolderTree,
  VirtualFolderCleanupState,
} from '../utils/folderTreeCleanup';

interface FolderTreeCleanupModalProps {
  isOpen: boolean;
  onClose: () => void;
  certificates: CertificateItem[];
  searchPaths: SearchPath[];
  virtualCleanupState: VirtualFolderCleanupState;
  onExecuteVirtualCleanup: (
    scanResult: FolderTreeScanResult,
    selectedIds: Set<string>
  ) => FolderTreeCleanupResult;
  onRealFsCleanupDone?: (result: FolderTreeCleanupResult) => void;
}

function formatBytes(bytes: number): string {
  if (bytes <= 0) return '0 B';
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

export const FolderTreeCleanupModal: React.FC<FolderTreeCleanupModalProps> = ({
  isOpen,
  onClose,
  certificates,
  searchPaths,
  virtualCleanupState,
  onExecuteVirtualCleanup,
  onRealFsCleanupDone,
}) => {
  const [scanResult, setScanResult] = useState<FolderTreeScanResult | null>(null);
  const [realFsPlan, setRealFsPlan] = useState<RealFsCleanupPlan | null>(null);
  const [selectedIds, setSelectedIds] = useState<Set<string>>(new Set());
  const [lastResult, setLastResult] = useState<FolderTreeCleanupResult | null>(null);
  const [isScanningDisk, setIsScanningDisk] = useState(false);
  const [diskScanNotice, setDiskScanNotice] = useState<string | null>(null);

  const customPathStrings = useMemo(
    () => searchPaths.filter((p) => p.type === 'custom').map((p) => p.path),
    [searchPaths]
  );

  const runVirtualRescan = () => {
    const res = scanVirtualFolderTree(certificates, customPathStrings, virtualCleanupState);
    setRealFsPlan(null);
    setScanResult(res);
    setSelectedIds(new Set(res.items.map((i) => i.id)));
  };

  useEffect(() => {
    if (!isOpen) return;
    setLastResult(null);
    setDiskScanNotice(null);
    runVirtualRescan();
  }, [isOpen, certificates, customPathStrings, virtualCleanupState]);

  if (!isOpen) return null;

  const activeItems = scanResult?.items || [];

  const handleToggleItem = (id: string) => {
    setSelectedIds((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  };

  const handlePickDiskDirectory = async () => {
    const pickerFn = (window as unknown as {
      showDirectoryPicker?: (opts?: { mode?: 'read' | 'readwrite' }) => Promise<FileSystemDirectoryHandle>;
    }).showDirectoryPicker;

    if (typeof pickerFn !== 'function') {
      setDiskScanNotice(
        '현재 브라우저 보안 환경에서는 직접 디스크 쓰기 API가 지원되지 않습니다. 가상 작업 공간 정리를 이용하거나 Windows 데스크톱 버전을 사용해 주세요.'
      );
      return;
    }

    try {
      setIsScanningDisk(true);
      setDiskScanNotice(null);
      const handle = await pickerFn({ mode: 'readwrite' });
      const plan = await scanDirectoryHandleForCleanup(handle, handle.name);
      setRealFsPlan(plan);
      setScanResult(plan.scanResult);
      setSelectedIds(new Set(plan.scanResult.items.map((i) => i.id)));
      setLastResult(null);
      setDiskScanNotice(
        `실제 디스크 [${handle.name}] 트리 스캔 완료 · 정리 대상 ${plan.scanResult.items.length}건 감지`
      );
    } catch (err) {
      if ((err as { name?: string })?.name !== 'AbortError') {
        setDiskScanNotice('폴더 접근 권한이 거부되었거나 스캔 중 오류가 발생했습니다.');
      }
    } finally {
      setIsScanningDisk(false);
    }
  };

  const handleExecuteCleanup = async () => {
    if (!scanResult || selectedIds.size === 0) return;

    if (realFsPlan) {
      try {
        setIsScanningDisk(true);
        const cleanedRoot = realFsPlan.scanResult.scannedRoots[0] || '선택 폴더';
        const res = await executeDirectoryHandleCleanup(realFsPlan, selectedIds);
        setLastResult(res);
        onRealFsCleanupDone?.(res);
        setRealFsPlan(null);
        runVirtualRescan();
        setDiskScanNotice(
          res.errorCount > 0 || res.skippedCount > 0
            ? `실제 디스크 [${cleanedRoot}] 정리 완료 (건너뜀 ${res.skippedCount}건 · 오류 ${res.errorCount}건) · 가상 작업 공간 목록으로 전환되었습니다.`
            : `실제 디스크 [${cleanedRoot}] 정리 완료 · 가상 작업 공간 목록으로 전환되었습니다.`
        );
      } catch {
        setDiskScanNotice(
          '실제 디스크 폴더 정리 중 권한이 해제되었거나 오류가 발생했습니다. 폴더를 다시 선택해 주세요.'
        );
      } finally {
        setIsScanningDisk(false);
      }
      return;
    }

    const res = onExecuteVirtualCleanup(scanResult, selectedIds);
    setLastResult(res);
  };

  const getKindBadge = (kind: CleanupItemKind) => {
    if (kind === 'TEMP_FILE') {
      return {
        label: '임시 파일',
        color: '#D97706',
        bg: 'rgba(217, 119, 6, 0.14)',
        border: 'rgba(217, 119, 6, 0.35)',
        Icon: FileWarning,
      };
    }
    if (kind === 'NESTED_SHELL_FOLDER') {
      return {
        label: '중첩 껍데기',
        color: '#3B82F6',
        bg: 'rgba(59, 130, 246, 0.14)',
        border: 'rgba(59, 130, 246, 0.35)',
        Icon: FolderMinus,
      };
    }
    return {
      label: '빈 폴더',
      color: 'var(--wpf-text-secondary)',
      bg: 'var(--wpf-bg-dark)',
      border: 'var(--wpf-border)',
      Icon: FolderMinus,
    };
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/65 backdrop-blur-[2px] animate-fadeIn"
      role="dialog"
      aria-modal="true"
      aria-labelledby="tree-cleanup-modal-title"
    >
      <div
        className="wpf-native w-full max-w-4xl rounded-[10px] shadow-2xl overflow-hidden flex flex-col max-h-[90vh]"
        style={{
          backgroundColor: 'var(--wpf-bg-dark)',
          border: '1px solid var(--wpf-border)',
          color: 'var(--wpf-text-primary)',
        }}
      >
        {/* Header */}
        <div
          className="px-5 py-3.5 flex items-center justify-between gap-3 shrink-0"
          style={{
            backgroundColor: 'var(--wpf-bg-card)',
            borderBottom: '1px solid var(--wpf-border)',
          }}
        >
          <div className="flex items-center gap-2.5 min-w-0">
            <div
              className="w-8 h-8 rounded-[7px] flex items-center justify-center shrink-0"
              style={{
                backgroundColor: 'rgba(16, 185, 129, 0.14)',
                color: 'var(--wpf-accent-green)',
              }}
            >
              <Sparkles className="w-4.5 h-4.5" />
            </div>
            <div className="min-w-0">
              <h2 id="tree-cleanup-modal-title" className="text-[15px] font-bold truncate">
                인증서 폴더 트리 구조 안전 정리
              </h2>
              <p className="text-[11px] truncate" style={{ color: 'var(--wpf-text-secondary)' }}>
                이동·삭제 후 남겨진 빈 폴더, 중첩 껍데기 폴더(NPKI\NPKI), 임시 파일(.tmp)을 상향식으로 깨끗하게 정리합니다.
              </p>
            </div>
          </div>

          <button
            type="button"
            onClick={onClose}
            className="wpf-btn-secondary wpf-native p-1.5 cursor-pointer"
            aria-label="닫기"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        {/* Body */}
        <div className="flex-1 overflow-y-auto p-5 space-y-4">
          {/* Safety Guarantee Banner */}
          <div
            className="p-3.5 rounded-[8px] flex flex-col sm:flex-row sm:items-center justify-between gap-3"
            style={{
              backgroundColor: 'rgba(16, 185, 129, 0.08)',
              border: '1px solid rgba(16, 185, 129, 0.3)',
            }}
          >
            <div className="flex items-start gap-2.5 text-xs">
              <ShieldCheck className="w-4 h-4 shrink-0 mt-0.5" style={{ color: 'var(--wpf-accent-green)' }} />
              <div>
                <div className="font-bold" style={{ color: 'var(--wpf-accent-green)' }}>
                  루트 폴더 및 유효 인증서 절대 보호 원칙
                </div>
                <p className="text-[11.5px] mt-0.5" style={{ color: 'var(--wpf-text-secondary)' }}>
                  표준 루트(NPKI·GPKI·EPKI), CA/CRL/ROOT, 유효한 .der/.key/.pfx 또는 사용자 파일이 남아있는 폴더는 절대 삭제하지 않으며, 비어있음이 검증된 하위 폴더만 깊은 순서부터 정리합니다.
                </p>
              </div>
            </div>

            <div className="flex items-center gap-2 shrink-0">
              <button
                type="button"
                onClick={handlePickDiskDirectory}
                disabled={isScanningDisk}
                className="wpf-btn-secondary wpf-native px-3 py-1.5 text-[11.5px] font-semibold inline-flex items-center gap-1.5 cursor-pointer whitespace-nowrap"
              >
                <FolderSearch className="w-3.5 h-3.5" />
                <span>{isScanningDisk ? '스캔 중...' : '로컬/USB 폴더 직접 선택'}</span>
              </button>
              <button
                type="button"
                onClick={runVirtualRescan}
                className="wpf-btn-secondary wpf-native px-2.5 py-1.5 text-[11.5px] font-semibold inline-flex items-center gap-1 cursor-pointer whitespace-nowrap"
              >
                <RefreshCw className="w-3.5 h-3.5" />
                <span>다시 스캔</span>
              </button>
            </div>
          </div>

          {!realFsPlan && (
            <div
              className="px-3.5 py-2.5 rounded-[6px] text-xs leading-relaxed"
              style={{
                backgroundColor: 'rgba(245, 158, 11, 0.1)',
                border: '1px solid rgba(245, 158, 11, 0.35)',
                color: '#F59E0B',
              }}
            >
              <strong>가상 미리보기 모드:</strong> 현재 표시된 항목은 실제 PC 파일이 아닌 웹 작업 공간 기준 시뮬레이션 결과입니다. 실제 폴더를 정리하려면 오른쪽 위 <strong>[로컬/USB 폴더 직접 선택]</strong>을 사용하세요.
            </div>
          )}

          {diskScanNotice && (
            <div
              className="px-3.5 py-2 rounded-[6px] text-xs font-medium"
              style={{
                backgroundColor: 'var(--wpf-bg-card)',
                border: '1px solid var(--wpf-border)',
                color: 'var(--wpf-accent-text)',
              }}
            >
              {diskScanNotice}
            </div>
          )}

          {lastResult && (
            <div
              className="p-3.5 rounded-[8px] flex items-center gap-2.5 text-xs font-bold"
              style={{
                backgroundColor: 'rgba(16, 185, 129, 0.14)',
                border: '1px solid rgba(16, 185, 129, 0.45)',
                color: 'var(--wpf-accent-green)',
              }}
            >
              <FolderCheck className="w-4.5 h-4.5 shrink-0" />
              <span>{lastResult.summary}</span>
            </div>
          )}

          {/* Summary KPI Row */}
          <div className="grid grid-cols-2 sm:grid-cols-4 gap-2.5 tabular-nums">
            <div
              className="p-3 rounded-[8px]"
              style={{ backgroundColor: 'var(--wpf-bg-card)', border: '1px solid var(--wpf-border)' }}
            >
              <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>빈 폴더</div>
              <div className="text-base font-bold mt-0.5">{scanResult?.emptyFolderCount ?? 0}개</div>
            </div>
            <div
              className="p-3 rounded-[8px]"
              style={{ backgroundColor: 'var(--wpf-bg-card)', border: '1px solid var(--wpf-border)' }}
            >
              <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>중첩 껍데기 폴더</div>
              <div className="text-base font-bold mt-0.5" style={{ color: '#60A5FA' }}>
                {scanResult?.nestedShellCount ?? 0}개
              </div>
            </div>
            <div
              className="p-3 rounded-[8px]"
              style={{ backgroundColor: 'var(--wpf-bg-card)', border: '1px solid var(--wpf-border)' }}
            >
              <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>임시 파일 (.tmp)</div>
              <div className="text-base font-bold mt-0.5" style={{ color: '#FBBF24' }}>
                {scanResult?.tempFileCount ?? 0}개
              </div>
            </div>
            <div
              className="p-3 rounded-[8px]"
              style={{ backgroundColor: 'var(--wpf-bg-card)', border: '1px solid var(--wpf-border)' }}
            >
              <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>안전 보호 폴더</div>
              <div className="text-base font-bold mt-0.5" style={{ color: 'var(--wpf-accent-green)' }}>
                {scanResult?.protectedFolderCount ?? 0}개
              </div>
            </div>
          </div>

          {/* Controls */}
          {activeItems.length > 0 && (
            <div className="flex items-center justify-between gap-2 text-xs">
              <div className="flex items-center gap-2">
                <button
                  type="button"
                  onClick={() => setSelectedIds(new Set(activeItems.map((i) => i.id)))}
                  className="wpf-btn-secondary wpf-native px-2.5 py-1 text-[11px] font-semibold cursor-pointer"
                >
                  전체 선택
                </button>
                <button
                  type="button"
                  onClick={() => setSelectedIds(new Set())}
                  className="wpf-btn-secondary wpf-native px-2.5 py-1 text-[11px] font-semibold cursor-pointer"
                >
                  선택 해제
                </button>
              </div>
              <span className="tabular-nums" style={{ color: 'var(--wpf-text-secondary)' }}>
                예상 정리 용량: <strong>{formatBytes(scanResult?.estimatedReclaimBytes ?? 0)}</strong>
              </span>
            </div>
          )}

          {/* Items List */}
          {activeItems.length === 0 ? (
            <div
              className="py-12 px-6 text-center rounded-[8px]"
              style={{
                backgroundColor: 'var(--wpf-bg-card)',
                border: '1px solid var(--wpf-border)',
              }}
            >
              <FolderCheck className="w-10 h-10 mx-auto mb-2.5" style={{ color: 'var(--wpf-accent-green)' }} />
              <p className="text-sm font-bold">인증서 폴더 트리가 이미 깨끗한 상태입니다.</p>
              <p className="text-xs mt-1" style={{ color: 'var(--wpf-text-secondary)' }}>
                비어있는 잔여 폴더나 중첩 껍데기 폴더, 임시 스테이징 파일(.tmp)이 발견되지 않았습니다.
              </p>
            </div>
          ) : (
            <div
              className="rounded-[8px] divide-y overflow-hidden"
              style={{
                backgroundColor: 'var(--wpf-bg-card)',
                border: '1px solid var(--wpf-border)',
              }}
            >
              {activeItems.map((item) => {
                const badge = getKindBadge(item.kind);
                const checked = selectedIds.has(item.id);
                const Icon = badge.Icon;

                return (
                  <label
                    key={item.id}
                    className="px-4 py-3 flex items-start gap-3 cursor-pointer hover:bg-white/[0.02]"
                    style={{ borderColor: 'var(--wpf-border)' }}
                  >
                    <input
                      type="checkbox"
                      checked={checked}
                      onChange={() => handleToggleItem(item.id)}
                      className="wpf-native w-4 h-4 mt-0.5 accent-[#2563EB] cursor-pointer shrink-0"
                    />
                    <div className="min-w-0 flex-1">
                      <div className="flex flex-wrap items-center gap-2">
                        <span
                          className="inline-flex items-center gap-1 px-2 py-0.5 rounded-[4px] text-[10.5px] font-bold border"
                          style={{
                            backgroundColor: badge.bg,
                            borderColor: badge.border,
                            color: badge.color,
                          }}
                        >
                          <Icon className="w-3 h-3" />
                          <span>{badge.label}</span>
                        </span>
                        <span className="text-xs font-bold truncate">{item.name}</span>
                        {item.sizeBytes > 0 && (
                          <span
                            className="text-[11px] font-mono tabular-nums"
                            style={{ color: 'var(--wpf-text-secondary)' }}
                          >
                            ({formatBytes(item.sizeBytes)})
                          </span>
                        )}
                      </div>
                      <div
                        className="text-[11px] font-mono truncate mt-1"
                        style={{ color: 'var(--wpf-accent-text)' }}
                        title={item.path}
                      >
                        {item.path}
                      </div>
                      <div className="text-[11px] mt-0.5" style={{ color: 'var(--wpf-text-secondary)' }}>
                        {item.reason}
                      </div>
                    </div>
                  </label>
                );
              })}
            </div>
          )}
        </div>

        {/* Footer */}
        <div
          className="px-5 py-3.5 flex flex-wrap items-center justify-between gap-3 shrink-0"
          style={{
            backgroundColor: 'var(--wpf-bg-card)',
            borderTop: '1px solid var(--wpf-border)',
          }}
        >
          <span className="text-xs tabular-nums" style={{ color: 'var(--wpf-text-secondary)' }}>
            선택된 정리 대상 <strong>{selectedIds.size}건</strong> / 전체 {activeItems.length}건
          </span>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={onClose}
              className="wpf-btn-secondary wpf-native px-4 py-2 text-xs font-semibold cursor-pointer"
            >
              닫기
            </button>
            <button
              type="button"
              disabled={selectedIds.size === 0}
              onClick={handleExecuteCleanup}
              className="px-4 py-2 rounded-[6px] bg-[#059669] hover:bg-[#047857] disabled:opacity-45 disabled:cursor-not-allowed text-white text-xs font-bold inline-flex items-center gap-1.5 cursor-pointer"
            >
              {selectedIds.size > 0 ? <Trash2 className="w-3.5 h-3.5" /> : <Check className="w-3.5 h-3.5" />}
              <span>
                {realFsPlan
                  ? `선택 항목 실제 정리 실행 (${selectedIds.size})`
                  : `가상 정리 미리보기 실행 (${selectedIds.size})`}
              </span>
            </button>
          </div>
        </div>
      </div>
    </div>
  );
};
