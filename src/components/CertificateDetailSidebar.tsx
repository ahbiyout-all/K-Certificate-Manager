import React, { useState, useRef, useEffect } from 'react';
import {
  FileText,
  Copy,
  X,
  Check,
  Save,
  Search,
  KeyRound,
  FolderOpen,
  Clock,
  ShieldCheck,
  UserCheck,
  Landmark,
  GraduationCap,
  Building2,
  AlertTriangle,
  FolderSync,
  Trash2,
} from 'lucide-react';
import { CertificateItem } from '../types';
import { getDriveColorInfo } from '../utils/driveColors';
import { isUsbCertificate } from '../utils/driveFilter';
import {
  analyzeCertLocationMismatch,
  isClass1Certificate,
  isInstitutionalOrClass1,
} from '../utils/certPathUtils';
import { getAccurateIssuerInfo } from '../utils/issuerUtils';
import { buildCanonicalCertPath, extractDriveLetterFromPathOrLabel } from '../utils/certDiagnostics';
import { getCryptoPostureMeta } from '../utils/certParser';

interface CertificateDetailSidebarProps {
  cert: CertificateItem | null;
  width: number;
  onClose: () => void;
  onCopySingle: (cert: CertificateItem) => void;
  onOpenFullDetailModal: (cert: CertificateItem) => void;
  onNotifyCopy?: (message: string) => void;
  onMoveToStandard?: (cert: CertificateItem) => void;
  onDeleteSingle?: (cert: CertificateItem) => void;
}

export const CertificateDetailSidebar: React.FC<CertificateDetailSidebarProps> = ({
  cert,
  width,
  onClose,
  onCopySingle,
  onOpenFullDetailModal,
  onNotifyCopy,
  onMoveToStandard,
  onDeleteSingle,
}) => {
  const [copiedKey, setCopiedKey] = useState<string | null>(null);
  const copyTimerRef = useRef<number | null>(null);

  useEffect(() => {
    return () => {
      if (copyTimerRef.current !== null) window.clearTimeout(copyTimerRef.current);
    };
  }, []);

  const handleCopyText = async (key: string, value: string, label: string) => {
    if (!value) return;
    try {
      if (navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(value);
        setCopiedKey(key);
        onNotifyCopy?.(`📋 ${label}이(가) 클립보드에 복사되었습니다.`);
        if (copyTimerRef.current !== null) window.clearTimeout(copyTimerRef.current);
        copyTimerRef.current = window.setTimeout(() => setCopiedKey(null), 1500);
      }
    } catch {
      // ignore clipboard error in restricted iframe
    }
  };

  const handleCopyAllDetails = () => {
    if (!cert) return;
    const issuerInfo = getAccurateIssuerInfo(cert.issuer, cert.caSignatureName, cert.subjectDn);
    const cryptoMeta = getCryptoPostureMeta(cert);
    const fullText = [
      `인증서 명칭 (CN): ${cert.name}`,
      `카테고리: ${cert.category}`,
      `발급기관: ${issuerInfo.officialOrgName} (${issuerInfo.centerName})`,
      `소유자 전체 식별명 (Subject DN): ${cert.subjectDn}`,
      `일련번호 (Serial Number): ${cert.serialNumber}`,
      `유효기간: ${cert.validFrom} ~ ${cert.validTo} (잔여 ${cert.daysRemaining}일)`,
      `공개키/서명 규격: ${cryptoMeta.specText}`,
      `2027.02 보안강도: ${cryptoMeta.badgeText}`,
      `정책/용도: ${cert.policy}`,
      `저장 경로: ${cert.sourceLocation}`,
      `SHA-256 지문: ${cert.files.sha256}`,
    ].join('\n');
    handleCopyText('all', fullText, '인증서 전체 상세 규격');
  };

  const getCategoryShort = (cat: CertificateItem['category']) => {
    if (cat === 'GPKI_GOV') return 'GPKI 행정';
    if (cat === 'EPKI_EDU') return 'EPKI 교육';
    if (cat === 'NPKI_CORP') return 'NPKI 법인';
    if (cat === 'NPKI_BANK') return 'NPKI 금융';
    return '기타/미분류';
  };

  return (
    <aside
      className="wpf-card wpf-native w-full xl:w-[var(--detail-w)] flex flex-col shrink-0 overflow-hidden"
      style={{
        ['--detail-w' as string]: `${width}px`,
        backgroundColor: 'var(--wpf-bg-card)',
        border: '1px solid var(--wpf-border)',
        borderRadius: '8px',
      }}
    >
      {/* Header (Matches WPF MainWindow.xaml lines 1015-1038) */}
      <div
        className="px-3.5 py-2.5 flex items-center justify-between gap-2 shrink-0"
        style={{
          backgroundColor: 'var(--wpf-bg-dark)',
          borderBottom: '1px solid var(--wpf-border)',
        }}
      >
        <div className="flex items-center gap-1.5 min-w-0">
          <FileText className="w-4 h-4 shrink-0" style={{ color: 'var(--wpf-accent-text)' }} />
          <span
            className="text-[13.5px] font-bold truncate"
            style={{ color: 'var(--wpf-text-primary)' }}
          >
            인증서 상세 내용
          </span>
        </div>

        <div className="flex items-center gap-1.5 shrink-0">
          {cert && (
            <button
              type="button"
              onClick={handleCopyAllDetails}
              className="wpf-btn-secondary wpf-native px-2 py-1 text-[11px] flex items-center gap-1 cursor-pointer whitespace-nowrap"
              title="인증서의 전체 상세 텍스트를 클립보드에 복사합니다."
            >
              {copiedKey === 'all' ? (
                <Check className="w-3 h-3" style={{ color: 'var(--wpf-accent-green)' }} />
              ) : (
                <Copy className="w-3 h-3" />
              )}
              <span>전체 복사</span>
            </button>
          )}
          <button
            type="button"
            onClick={onClose}
            className="wpf-btn-secondary wpf-native px-2 py-1 text-xs cursor-pointer"
            title="상세 사이드바 닫기"
          >
            <X className="w-3.5 h-3.5" />
          </button>
        </div>
      </div>

      {/* Scrollable Detail Content (Matches WPF lines 1040-1235) */}
      <div className="flex-1 overflow-y-auto p-3.5 space-y-3">
        {cert ? (
          (() => {
            const isUsb = isUsbCertificate(cert);
            const driveLetter =
              extractDriveLetterFromPathOrLabel(cert.sourceLocation) ||
              extractDriveLetterFromPathOrLabel(cert.sourceDrive) ||
              'C:';
            const dColor = getDriveColorInfo(driveLetter);
            const pathMismatch = analyzeCertLocationMismatch(cert);
            const isNonStandard = Boolean(cert.isCustomPath) || !pathMismatch.isStandard;
            const recommendedPathInfo = isNonStandard ? buildCanonicalCertPath(cert) : null;
            const isClass1 = isClass1Certificate(cert);
            const isInstitutional = isInstitutionalOrClass1(cert);
            const issuerInfo = getAccurateIssuerInfo(cert.issuer, cert.caSignatureName, cert.subjectDn);
            const cryptoMeta = getCryptoPostureMeta(cert);

            const statusBadgeStyle =
              cert.status === 'expired'
                ? {
                    bg: 'var(--wpf-badge-expired-bg)',
                    border: 'var(--wpf-badge-expired-border)',
                    text: 'var(--wpf-badge-expired-text)',
                    label: '만료됨',
                  }
                : cert.status === 'expiring'
                ? {
                    bg: 'var(--wpf-badge-expiring-bg)',
                    border: 'var(--wpf-badge-expiring-border)',
                    text: 'var(--wpf-badge-expiring-text)',
                    label: `만료 임박 (D-${cert.daysRemaining})`,
                  }
                : {
                    bg: 'var(--wpf-badge-valid-bg)',
                    border: 'var(--wpf-badge-valid-border)',
                    text: 'var(--wpf-badge-valid-text)',
                    label: '정상 유효',
                  };

            return (
              <>
                {/* 1. Top Certificate Card Header */}
                <div className="wpf-well wpf-native p-3 space-y-2">
                  <div className="flex flex-wrap items-center gap-1.5">
                    <span
                      className="text-[11px] font-bold px-2 py-0.5 rounded-[4px]"
                      style={{
                        backgroundColor: 'var(--wpf-badge-cat-bg)',
                        color: 'var(--wpf-badge-cat-text)',
                      }}
                    >
                      {getCategoryShort(cert.category)}
                    </span>
                    <span
                      className="text-[11px] font-bold px-2 py-0.5 rounded-[4px] border"
                      style={{
                        backgroundColor: dColor.bgHex,
                        borderColor: dColor.borderHex,
                        color: dColor.textHex,
                      }}
                    >
                      {isUsb ? 'USB' : '컴퓨터'} [{dColor.letter}]
                    </span>
                    {isInstitutional && (() => {
                      const isEpkiInst =
                        cert.category === 'EPKI_EDU' ||
                        (cert.category === 'UNKNOWN' && /[\\/]epki(?:$|[\\/])/i.test(cert.sourceLocation || ''));
                      const isGpkiInst =
                        !isEpkiInst &&
                        (cert.category === 'GPKI_GOV' || /[\\/]gpki(?:$|[\\/])/i.test(cert.sourceLocation || ''));
                      const badge = isEpkiInst
                        ? {
                            bg: 'var(--wpf-badge-epki-bg)',
                            border: 'var(--wpf-badge-epki-border)',
                            text: 'var(--wpf-badge-epki-text)',
                            Icon: GraduationCap,
                            label: isClass1 ? 'CLASS1 · 교육(EPKI)' : '교육(EPKI) 기관',
                            title: isClass1
                              ? '교육·학술기관(EPKI) · class1 개인키 쌍 보유 인증서'
                              : '교육·학술기관(EPKI) 인증서',
                          }
                        : isGpkiInst
                        ? {
                            bg: 'var(--wpf-badge-gpki-bg)',
                            border: 'var(--wpf-badge-gpki-border)',
                            text: 'var(--wpf-badge-gpki-text)',
                            Icon: Landmark,
                            label: isClass1 ? 'CLASS1 · 공무원(GPKI)' : '공무원(GPKI) 기관',
                            title: isClass1
                              ? '공무원·행정기관(GPKI) · class1 개인키 쌍 보유 인증서'
                              : '공무원·행정기관(GPKI) 인증서',
                          }
                        : {
                            bg: 'var(--wpf-badge-corp-bg)',
                            border: 'var(--wpf-badge-corp-border)',
                            text: 'var(--wpf-badge-corp-text)',
                            Icon: Building2,
                            label: isClass1 ? 'CLASS1 · 기관' : '기관용',
                            title: isClass1
                              ? '기관·전자관인·특수목적용(class1) 개인키 쌍 보유 인증서'
                              : '기관·법인·특수목적용 인증서',
                          };
                      const BadgeIcon = badge.Icon;
                      return (
                        <span
                          className="inline-flex items-center gap-1 text-[11px] font-bold px-2 py-0.5 rounded-[4px] border"
                          style={{
                            backgroundColor: badge.bg,
                            borderColor: badge.border,
                            color: badge.text,
                          }}
                          title={badge.title}
                        >
                          <BadgeIcon className="w-3 h-3 shrink-0" />
                          <span>{badge.label}</span>
                        </span>
                      );
                    })()}
                  </div>

                  <div
                    className="text-[15px] font-bold break-words leading-snug"
                    style={{ color: 'var(--wpf-text-primary)' }}
                  >
                    {cert.name}
                  </div>

                  <div className="flex items-center gap-2 flex-wrap">
                    <span
                      className="text-[11px] font-bold px-2 py-0.5 rounded-[4px] border"
                      style={{
                        backgroundColor: statusBadgeStyle.bg,
                        borderColor: statusBadgeStyle.border,
                        color: statusBadgeStyle.text,
                      }}
                    >
                      {statusBadgeStyle.label}
                    </span>
                    <span
                      className="text-[11px] tabular-nums"
                      style={{ color: 'var(--wpf-text-secondary)' }}
                    >
                      {cert.daysRemaining >= 0
                        ? `만료까지 ${cert.daysRemaining}일`
                        : `${Math.abs(cert.daysRemaining)}일 경과`}
                    </span>
                  </div>
                </div>

                {/* 2. Owner & Issuer Specs */}
                <div className="wpf-well wpf-native p-3 space-y-2.5">
                  <div
                    className="text-xs font-bold flex items-center gap-1.5"
                    style={{ color: 'var(--wpf-accent-text)' }}
                  >
                    <UserCheck className="w-3.5 h-3.5" />
                    <span>소유자 및 발급자 식별 정보</span>
                  </div>

                  <div>
                    <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                      인증서 명칭 (CN):
                    </div>
                    <div
                      className="text-[12.5px] font-semibold mt-0.5 break-words"
                      style={{ color: 'var(--wpf-text-primary)' }}
                    >
                      {cert.name}
                    </div>
                  </div>

                  <div>
                    <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                      발급기관 (Issuer):
                    </div>
                    <div
                      className="text-xs mt-0.5 break-words"
                      style={{ color: 'var(--wpf-text-primary)' }}
                    >
                      {issuerInfo.officialOrgName} · {issuerInfo.centerName}
                    </div>
                  </div>

                  <div className="flex items-start justify-between gap-2">
                    <div className="min-w-0 flex-1">
                      <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                        소유자 전체 식별명 (Subject DN):
                      </div>
                      <div
                        className="text-[11px] font-mono mt-0.5 break-all"
                        style={{ color: 'var(--wpf-text-primary)' }}
                      >
                        {cert.subjectDn}
                      </div>
                    </div>
                    <button
                      type="button"
                      onClick={() => handleCopyText('dn', cert.subjectDn, '소유자 DN')}
                      className="wpf-btn-secondary wpf-native px-1.5 py-0.5 text-[10.5px] flex items-center gap-1 shrink-0 cursor-pointer"
                    >
                      {copiedKey === 'dn' ? <Check className="w-3 h-3" style={{ color: 'var(--wpf-accent-green)' }} /> : <Copy className="w-3 h-3" />}
                      <span>복사</span>
                    </button>
                  </div>

                  <div className="flex items-start justify-between gap-2">
                    <div className="min-w-0 flex-1">
                      <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                        일련번호 (Serial Number):
                      </div>
                      <div
                        className="text-[11px] font-mono mt-0.5 break-all tabular-nums"
                        style={{ color: 'var(--wpf-accent-text)' }}
                      >
                        {cert.serialNumber}
                      </div>
                    </div>
                    <button
                      type="button"
                      onClick={() => handleCopyText('serial', cert.serialNumber, '일련번호')}
                      className="wpf-btn-secondary wpf-native px-1.5 py-0.5 text-[10.5px] flex items-center gap-1 shrink-0 cursor-pointer"
                    >
                      {copiedKey === 'serial' ? <Check className="w-3 h-3" style={{ color: 'var(--wpf-accent-green)' }} /> : <Copy className="w-3 h-3" />}
                      <span>복사</span>
                    </button>
                  </div>
                </div>

                {/* 3. Validity Period */}
                <div className="wpf-well wpf-native p-3 space-y-2">
                  <div
                    className="text-xs font-bold flex items-center gap-1.5"
                    style={{ color: 'var(--wpf-accent-text)' }}
                  >
                    <Clock className="w-3.5 h-3.5" />
                    <span>유효기간 현황</span>
                  </div>

                  <div className="grid grid-cols-2 gap-2">
                    <div>
                      <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                        발급 일자:
                      </div>
                      <div
                        className="text-[11.5px] font-mono tabular-nums mt-0.5"
                        style={{ color: 'var(--wpf-text-primary)' }}
                      >
                        {cert.validFrom}
                      </div>
                    </div>
                    <div>
                      <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                        만료 일자:
                      </div>
                      <div className="text-[11.5px] font-mono font-bold tabular-nums mt-0.5" style={{ color: 'var(--wpf-accent-rose)' }}>
                        {cert.validTo}
                      </div>
                    </div>
                  </div>
                </div>

                {/* 4. Security & Crypto Specs */}
                <div className="wpf-well wpf-native p-3 space-y-2">
                  <div
                    className="text-xs font-bold flex items-center gap-1.5"
                    style={{ color: 'var(--wpf-accent-text)' }}
                  >
                    <ShieldCheck className="w-3.5 h-3.5" />
                    <span>암호화 규격 및 정책</span>
                  </div>

                  <div>
                    <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                      공개키 · 서명 규격:
                    </div>
                    <div
                      className="text-[11.5px] font-mono font-semibold tabular-nums mt-0.5"
                      style={{ color: 'var(--wpf-text-primary)' }}
                    >
                      {cryptoMeta.specText}
                    </div>
                    <div
                      className="text-[11px] font-bold mt-1"
                      style={{
                        color:
                          cryptoMeta.posture === 'recommended_3072'
                            ? 'var(--wpf-accent-green)'
                            : cryptoMeta.posture === 'legacy_weak'
                            ? 'var(--wpf-accent-rose)'
                            : 'var(--wpf-badge-expiring-text)',
                      }}
                    >
                      {cryptoMeta.badgeText}
                    </div>
                    <div
                      className="text-[10.5px] leading-relaxed mt-0.5"
                      style={{ color: 'var(--wpf-text-secondary)' }}
                    >
                      {cryptoMeta.detailText}
                    </div>
                  </div>

                  <div>
                    <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                      개인키 암호화 체계 (PKCS#8):
                    </div>
                    <div
                      className="text-[11.5px] mt-0.5"
                      style={{ color: 'var(--wpf-text-primary)' }}
                    >
                      {cert.keyEncryptionAlgorithm || cert.files.keyEncryptionAlgorithm || 'sha256WithRSA · SEED-CBC'}
                    </div>
                  </div>

                  <div className="flex items-start justify-between gap-2">
                    <div className="min-w-0 flex-1">
                      <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                        정책 용도 및 구분:
                      </div>
                      <div
                        className="text-[11px] font-mono mt-0.5 break-words"
                        style={{ color: 'var(--wpf-accent-text)' }}
                      >
                        {cert.policy}
                      </div>
                    </div>
                    <button
                      type="button"
                      onClick={() => handleCopyText('policy', cert.policy, '정책 용도')}
                      className="wpf-btn-secondary wpf-native px-1.5 py-0.5 text-[10.5px] flex items-center gap-1 shrink-0 cursor-pointer"
                    >
                      {copiedKey === 'policy' ? <Check className="w-3 h-3" style={{ color: 'var(--wpf-accent-green)' }} /> : <Copy className="w-3 h-3" />}
                      <span>복사</span>
                    </button>
                  </div>

                  <div>
                    <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                      개인키(signPri.key) 상태:
                    </div>
                    <div
                      className="text-[11.5px] font-semibold flex items-center gap-1 mt-0.5"
                      style={{
                        color: cert.files?.hasKey
                          ? 'var(--wpf-accent-green)'
                          : 'var(--wpf-badge-expiring-text)',
                      }}
                    >
                      <KeyRound className="w-3.5 h-3.5 shrink-0" />
                      <span>
                        {cert.files?.hasKey ? '개인키 정상 보유 (사용 가능)' : '개인키 미포함 (CA 공개키 / 전자서명 불가)'}
                      </span>
                    </div>
                  </div>
                </div>

                {/* 5. Storage Directory & Files */}
                <div className="wpf-well wpf-native p-3 space-y-2">
                  <div
                    className="text-xs font-bold flex items-center gap-1.5"
                    style={{ color: 'var(--wpf-accent-text)' }}
                  >
                    <FolderOpen className="w-3.5 h-3.5" />
                    <span>저장 경로 및 보관 상태</span>
                  </div>

                  <div>
                    <span
                      className="inline-block text-[11px] font-bold px-2 py-0.5 rounded-[4px]"
                      style={{
                        backgroundColor: isNonStandard ? 'var(--wpf-badge-expiring-bg)' : 'var(--wpf-bg-card)',
                        border: `1px solid ${isNonStandard ? 'var(--wpf-badge-expiring-border)' : 'var(--wpf-border)'}`,
                        color: isNonStandard ? 'var(--wpf-badge-expiring-text)' : 'var(--wpf-accent-text)',
                      }}
                    >
                      {isNonStandard
                        ? pathMismatch.badgeText
                        : isClass1
                        ? '✓ 기관·특수목적용(class1) 표준 인증서 위치'
                        : '✓ 공식 표준 인증서 보관 위치'}
                    </span>
                  </div>

                  {isNonStandard && (
                    <div
                      className="p-2.5 rounded-[6px] space-y-2 text-[11px]"
                      style={{
                        backgroundColor: 'var(--wpf-badge-expiring-bg)',
                        border: '1px solid var(--wpf-badge-expiring-border)',
                      }}
                    >
                      <div
                        className="font-bold flex items-center gap-1.5"
                        style={{ color: 'var(--wpf-badge-expiring-text)' }}
                      >
                        <AlertTriangle className="w-3.5 h-3.5 shrink-0" />
                        <span>{pathMismatch.issueTitle}</span>
                      </div>
                      <p className="leading-relaxed" style={{ color: 'var(--wpf-text-primary)' }}>
                        {pathMismatch.reason}
                      </p>
                      {recommendedPathInfo && (
                        <div>
                          <div className="text-[10.5px] font-bold" style={{ color: 'var(--wpf-accent-green)' }}>
                            권장 표준 폴더:
                          </div>
                          <div className="font-mono text-[10.5px] break-all mt-0.5" style={{ color: 'var(--wpf-accent-text)' }}>
                            {recommendedPathInfo}
                          </div>
                        </div>
                      )}
                      <div className="flex flex-wrap items-center gap-1.5 pt-0.5">
                        {onMoveToStandard && (
                          <button
                            type="button"
                            onClick={() => onMoveToStandard(cert)}
                            className="px-2.5 py-1 rounded-[4px] bg-[#059669] hover:bg-[#047857] text-white text-[11px] font-bold flex items-center gap-1 cursor-pointer"
                          >
                            <FolderSync className="w-3 h-3" />
                            <span>표준 폴더로 이동</span>
                          </button>
                        )}
                        {onDeleteSingle && (
                          <button
                            type="button"
                            onClick={() => onDeleteSingle(cert)}
                            className="px-2.5 py-1 rounded-[4px] bg-[#B91C1C] hover:bg-[#991B1B] text-white text-[11px] font-bold flex items-center gap-1 cursor-pointer"
                          >
                            <Trash2 className="w-3 h-3" />
                            <span>삭제 (휴지통)</span>
                          </button>
                        )}
                      </div>
                    </div>
                  )}

                  <div>
                    <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                      폴더 전체 경로:
                    </div>
                    <div
                      className="text-[11px] font-mono break-all mt-0.5"
                      style={{ color: 'var(--wpf-text-primary)' }}
                    >
                      {cert.sourceLocation}
                    </div>
                  </div>

                  <div className="flex items-center gap-1.5">
                    <button
                      type="button"
                      onClick={() => handleCopyText('path', cert.sourceLocation, '저장 폴더 경로')}
                      className="wpf-btn-secondary wpf-native px-2.5 py-1 text-[11px] flex items-center gap-1 cursor-pointer"
                    >
                      {copiedKey === 'path' ? <Check className="w-3 h-3" style={{ color: 'var(--wpf-accent-green)' }} /> : <Copy className="w-3 h-3" />}
                      <span>경로 복사</span>
                    </button>
                  </div>

                  <div className="grid grid-cols-2 gap-2 pt-1 text-[11px] tabular-nums">
                    <div>
                      <div className="text-[10.5px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                        인증서 ({cert.files.certName}):
                      </div>
                      <div className="font-mono" style={{ color: 'var(--wpf-text-primary)' }}>
                        {cert.files.certSize.toLocaleString()} bytes
                      </div>
                    </div>
                    <div>
                      <div className="text-[10.5px]" style={{ color: 'var(--wpf-text-secondary)' }}>
                        개인키 ({cert.files.hasKey ? cert.files.keyName || '키 파일' : '없음'}):
                      </div>
                      <div
                        className="font-mono"
                        style={{ color: cert.files.hasKey ? 'var(--wpf-text-primary)' : 'var(--wpf-accent-amber, #d97706)' }}
                      >
                        {cert.files.hasKey
                          ? `${(cert.files.keySize ?? 0).toLocaleString()} bytes`
                          : '미포함 (0 bytes)'}
                      </div>
                    </div>
                  </div>
                </div>

                {/* 6. Quick Action Buttons */}
                <div className="flex items-center gap-2 pt-1">
                  <button
                    type="button"
                    onClick={() => onCopySingle(cert)}
                    className="wpf-btn-primary wpf-native flex-1 py-2 px-3 text-xs font-bold flex items-center justify-center gap-1.5 cursor-pointer"
                  >
                    <Save className="w-3.5 h-3.5" />
                    <span>이 인증서 복사</span>
                  </button>
                  <button
                    type="button"
                    onClick={() => onOpenFullDetailModal(cert)}
                    className="wpf-btn-secondary wpf-native py-2 px-3 text-xs font-medium flex items-center justify-center gap-1.5 cursor-pointer"
                  >
                    <Search className="w-3.5 h-3.5" />
                    <span>전문 규격 팝업</span>
                  </button>
                </div>
              </>
            );
          })()
        ) : (
          <div className="flex flex-col items-center justify-center text-center py-14 px-4">
            <Search className="w-9 h-9 mb-3 opacity-60" style={{ color: 'var(--wpf-accent-text)' }} />
            <div
              className="text-sm font-bold mb-1.5"
              style={{ color: 'var(--wpf-text-primary)' }}
            >
              인증서를 선택하세요
            </div>
            <p
              className="text-[11.5px] leading-relaxed"
              style={{ color: 'var(--wpf-text-secondary)' }}
            >
              목록에서 인증서를 클릭하시면 모든 상세 규격, 정책 용도, 일련번호가 실시간 표시됩니다.
            </p>
          </div>
        )}
      </div>
    </aside>
  );
};
