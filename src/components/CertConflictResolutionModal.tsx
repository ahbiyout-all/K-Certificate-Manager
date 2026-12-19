import React, { useState, useEffect } from 'react';
import {
  AlertTriangle,
  ArrowRight,
  CheckCircle2,
  FolderSync,
  KeyRound,
  ShieldCheck,
  Trash2,
  X,
} from 'lucide-react';
import {
  ExistingCertConflictDecision,
  InteractiveConflictItem,
} from '../utils/certDiagnostics';

interface CertConflictResolutionModalProps {
  isOpen: boolean;
  conflictItems: InteractiveConflictItem[];
  currentIndex: number;
  onDecide: (decision: ExistingCertConflictDecision, applyToRemaining: boolean) => void;
  onCancel: () => void;
}

export const CertConflictResolutionModal: React.FC<CertConflictResolutionModalProps> = ({
  isOpen,
  conflictItems,
  currentIndex,
  onDecide,
  onCancel,
}) => {
  const [applyToRemaining, setApplyToRemaining] = useState(false);

  useEffect(() => {
    if (isOpen) {
      setApplyToRemaining(false);
    }
  }, [isOpen, currentIndex]);

  if (!isOpen || conflictItems.length === 0) return null;
  const activeItem = conflictItems[currentIndex] || conflictItems[0];
  if (!activeItem) return null;

  const { candidate, existingCert, isIdentical } = activeItem;
  const srcCert = candidate.cert;
  const remainingCount = conflictItems.length - currentIndex - 1;

  return (
    <div
      className="fixed inset-0 z-[70] flex items-center justify-center p-4 bg-black/70 backdrop-blur-[2px] animate-fadeIn"
      role="dialog"
      aria-modal="true"
      aria-labelledby="conflict-modal-title"
    >
      <div
        className="wpf-native w-full max-w-3xl rounded-[10px] shadow-2xl overflow-hidden flex flex-col max-h-[92vh]"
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
                backgroundColor: isIdentical
                  ? 'rgba(37, 99, 235, 0.14)'
                  : 'rgba(217, 119, 6, 0.14)',
                color: isIdentical ? 'var(--wpf-accent-text)' : 'var(--wpf-badge-expiring-text)',
              }}
            >
              <AlertTriangle className="w-4.5 h-4.5" />
            </div>
            <div className="min-w-0">
              <h2 id="conflict-modal-title" className="text-[14.5px] font-bold truncate">
                {isIdentical
                  ? '원래 표준 위치에 동일한 인증서가 이미 존재합니다'
                  : '원래 표준 위치에 다른 기존 인증서가 이미 존재합니다'}
              </h2>
              <p className="text-[11px] truncate" style={{ color: 'var(--wpf-text-secondary)' }}>
                사용자 확인 필요 ({currentIndex + 1} / {conflictItems.length}건) · 처리 방법을 선택해 주세요.
              </p>
            </div>
          </div>

          <button
            type="button"
            onClick={onCancel}
            className="wpf-btn-secondary wpf-native p-1.5 cursor-pointer shrink-0"
            aria-label="닫기"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        {/* Body */}
        <div className="p-5 overflow-y-auto space-y-4">
          <div
            className="p-3.5 rounded-[8px] text-xs leading-relaxed flex items-start gap-2.5"
            style={{
              backgroundColor: isIdentical
                ? 'rgba(37, 99, 235, 0.08)'
                : 'rgba(217, 119, 6, 0.09)',
              border: isIdentical
                ? '1px solid rgba(59, 130, 246, 0.35)'
                : '1px solid rgba(217, 119, 6, 0.35)',
            }}
          >
            <ShieldCheck
              className="w-4 h-4 shrink-0 mt-0.5"
              style={{
                color: isIdentical ? 'var(--wpf-accent-text)' : 'var(--wpf-badge-expiring-text)',
              }}
            />
            <div>
              <p className="font-bold">
                {isIdentical
                  ? '동일 인증서 확인 (SHA-256 / 일련번호 일치)'
                  : `기존 인증서 충돌 확인 (${existingCert.name})`}
              </p>
              <p className="mt-1 text-[11.5px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                {isIdentical
                  ? '이동하려는 비표준 경로 인증서와 동일한 인증서가 이미 표준 위치에 정상 보관되어 있습니다. 기존 인증서를 그대로 유지하고 중복된 비표준 사본만 휴지통으로 제거하거나, 기존본을 백업한 뒤 비표준본으로 덮어쓸 수 있습니다.'
                  : '표준 경로에 다른 인증서가 이미 배치되어 있습니다. 기존 인증서를 유지하고 비표준본을 휴지통으로 정리하거나, 기존본을 안전 백업 보관한 뒤 비표준본을 표준 위치로 덮어쓸 수 있습니다.'}
              </p>
            </div>
          </div>

          {/* Side-by-side comparison */}
          <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
            {/* Existing Target Card */}
            <div
              className="p-3.5 rounded-[8px] space-y-2.5"
              style={{
                backgroundColor: 'var(--wpf-bg-card)',
                border: '1px solid var(--wpf-accent-green)',
              }}
            >
              <div className="flex items-center justify-between gap-2">
                <span
                  className="text-[11px] font-bold flex items-center gap-1"
                  style={{ color: 'var(--wpf-accent-green)' }}
                >
                  <CheckCircle2 className="w-3.5 h-3.5" />
                  <span>표준 위치 기존 인증서 (현재 유지됨)</span>
                </span>
              </div>
              <div className="text-[13px] font-bold truncate" title={existingCert.name}>
                {existingCert.name}
              </div>
              <div className="space-y-1.5 text-[11.5px]">
                <div className="flex justify-between gap-2">
                  <span style={{ color: 'var(--wpf-text-secondary)' }}>발급기관</span>
                  <span className="font-semibold truncate">{existingCert.issuer}</span>
                </div>
                <div className="flex justify-between gap-2">
                  <span style={{ color: 'var(--wpf-text-secondary)' }}>만료일</span>
                  <span className="font-mono font-semibold tabular-nums">{existingCert.validTo}</span>
                </div>
                <div className="flex justify-between gap-2">
                  <span style={{ color: 'var(--wpf-text-secondary)' }}>개인키 / KM쌍</span>
                  <span className="font-semibold inline-flex items-center gap-1">
                    <KeyRound className="w-3 h-3" style={{ color: existingCert.files?.hasKey ? 'var(--wpf-accent-green)' : 'var(--wpf-accent-rose)' }} />
                    {existingCert.files?.hasKey ? '개인키 보유' : '개인키 누락'} ·{' '}
                    {existingCert.files?.kmCertName ? 'KM 보유' : 'KM 없음'}
                  </span>
                </div>
                <div>
                  <div className="text-[10.5px]" style={{ color: 'var(--wpf-text-secondary)' }}>표준 경로</div>
                  <div className="font-mono text-[10.5px] break-all mt-0.5" style={{ color: 'var(--wpf-accent-green)' }}>
                    {existingCert.sourceLocation}
                  </div>
                </div>
                <div>
                  <div className="text-[10.5px]" style={{ color: 'var(--wpf-text-secondary)' }}>SHA-256 지문</div>
                  <div className="font-mono text-[10.5px] truncate" title={existingCert.files?.sha256 || ''}>
                    {existingCert.files?.sha256 || existingCert.serialNumber || '-'}
                  </div>
                </div>
              </div>
            </div>

            {/* Source Non-Standard Card */}
            <div
              className="p-3.5 rounded-[8px] space-y-2.5"
              style={{
                backgroundColor: 'var(--wpf-bg-card)',
                border: '1px solid var(--wpf-badge-expiring-border)',
              }}
            >
              <div className="flex items-center justify-between gap-2">
                <span
                  className="text-[11px] font-bold flex items-center gap-1"
                  style={{ color: 'var(--wpf-badge-expiring-text)' }}
                >
                  <FolderSync className="w-3.5 h-3.5" />
                  <span>비표준 위치 인증서 (원본 대상)</span>
                </span>
              </div>
              <div className="text-[13px] font-bold truncate" title={srcCert.name}>
                {srcCert.name}
              </div>
              <div className="space-y-1.5 text-[11.5px]">
                <div className="flex justify-between gap-2">
                  <span style={{ color: 'var(--wpf-text-secondary)' }}>발급기관</span>
                  <span className="font-semibold truncate">{srcCert.issuer}</span>
                </div>
                <div className="flex justify-between gap-2">
                  <span style={{ color: 'var(--wpf-text-secondary)' }}>만료일</span>
                  <span className="font-mono font-semibold tabular-nums">{srcCert.validTo}</span>
                </div>
                <div className="flex justify-between gap-2">
                  <span style={{ color: 'var(--wpf-text-secondary)' }}>개인키 / KM쌍</span>
                  <span className="font-semibold inline-flex items-center gap-1">
                    <KeyRound className="w-3 h-3" style={{ color: srcCert.files?.hasKey ? 'var(--wpf-accent-green)' : 'var(--wpf-accent-rose)' }} />
                    {srcCert.files?.hasKey ? '개인키 보유' : '개인키 누락'} ·{' '}
                    {srcCert.files?.kmCertName ? 'KM 보유' : 'KM 없음'}
                  </span>
                </div>
                <div>
                  <div className="text-[10.5px]" style={{ color: 'var(--wpf-text-secondary)' }}>현재 비표준 경로</div>
                  <div className="font-mono text-[10.5px] break-all mt-0.5" style={{ color: 'var(--wpf-badge-expiring-text)' }}>
                    {candidate.sourcePath}
                  </div>
                </div>
                <div>
                  <div className="text-[10.5px]" style={{ color: 'var(--wpf-text-secondary)' }}>SHA-256 지문</div>
                  <div className="font-mono text-[10.5px] truncate" title={srcCert.files?.sha256 || ''}>
                    {srcCert.files?.sha256 || srcCert.serialNumber || '-'}
                  </div>
                </div>
              </div>
            </div>
          </div>

          {remainingCount > 0 && (
            <label
              className="flex items-center gap-2 px-3 py-2 rounded-[6px] text-xs cursor-pointer"
              style={{
                backgroundColor: 'var(--wpf-bg-card)',
                border: '1px solid var(--wpf-border)',
              }}
            >
              <input
                type="checkbox"
                checked={applyToRemaining}
                onChange={(e) => setApplyToRemaining(e.target.checked)}
                className="wpf-native w-4 h-4 accent-[#2563EB] cursor-pointer"
              />
              <span>
                남은 동일/충돌 항목 <strong>{remainingCount}건</strong>에도 지금 선택한 방식을 일괄 적용
              </span>
            </label>
          )}
        </div>

        {/* Footer Actions */}
        <div
          className="px-5 py-3.5 flex flex-wrap items-center justify-between gap-2 shrink-0"
          style={{
            backgroundColor: 'var(--wpf-bg-card)',
            borderTop: '1px solid var(--wpf-border)',
          }}
        >
          <button
            type="button"
            onClick={() => onDecide('cancel', false)}
            className="wpf-btn-secondary wpf-native px-3.5 py-2 text-xs font-semibold cursor-pointer whitespace-nowrap"
          >
            {remainingCount > 0 ? '이 항목 건너뛰기' : '취소'}
          </button>

          <div className="flex flex-wrap items-center gap-2">
            <button
              type="button"
              onClick={() => onDecide('backup_existing_overwrite', applyToRemaining)}
              className="px-3.5 py-2 rounded-[6px] bg-[#D97706] hover:bg-[#B45309] text-white text-xs font-bold inline-flex items-center gap-1.5 cursor-pointer whitespace-nowrap"
              title="기존 표준 위치 인증서를 휴지통(충돌 백업)으로 안전 보관한 뒤 비표준 위치 인증서를 표준 위치에 덮어씁니다."
            >
              <ArrowRight className="w-3.5 h-3.5" />
              <span>기존 인증서 백업 후 비표준본으로 덮어쓰기</span>
            </button>

            <button
              type="button"
              onClick={() => onDecide('keep_existing_remove_source', applyToRemaining)}
              className="px-3.5 py-2 rounded-[6px] bg-[#059669] hover:bg-[#047857] text-white text-xs font-bold inline-flex items-center gap-1.5 cursor-pointer whitespace-nowrap"
              title="표준 위치의 기존 인증서는 그대로 두고, 비표준 위치의 중복/임시본만 휴지통으로 안전 제거합니다."
            >
              <Trash2 className="w-3.5 h-3.5" />
              <span>기존 인증서 유지 후 비표준본 제거 (권장)</span>
            </button>
          </div>
        </div>
      </div>
    </div>
  );
};
