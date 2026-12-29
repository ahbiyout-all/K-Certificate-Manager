import React, { useState, useMemo, useEffect, useRef } from 'react';
import {
  X,
  FolderSync,
  CopyCheck,
  ShieldCheck,
  AlertTriangle,
  Trash2,
  ArrowRight,
  CheckCircle2,
  HardDrive,
  Laptop,
  Check,
  Sparkles,
  Copy,
  Info,
  ShieldAlert,
} from 'lucide-react';
import {
  AppLogCategory,
  AppLogLevel,
  CertCategory,
  CertificateItem,
  CryptoPosture,
  PathRepairAuditEvidenceItem,
} from '../types';
import {
  analyzeDuplicateCertificates,
  analyzePathRepairs,
  analyzeCryptoSecurity,
  PathRepairCandidate,
  recomputePathRepairCandidate,
  RepairOverrideOptions,
} from '../utils/certDiagnostics';
import { createRepairTraceId, recordOidVerificationLog } from '../utils/engineDebug';

interface DiagnosticsRepairModalProps {
  isOpen: boolean;
  onClose: () => void;
  certificates: CertificateItem[];
  initialTab?: 'duplicates' | 'repairs' | 'crypto';
  onMoveDuplicatesToTrash: (certsToTrash: CertificateItem[]) => void;
  onRepairFolders: (
    candidates: PathRepairCandidate[],
    trashSourceAfterCopy: boolean
  ) => void | 'empty' | 'executed' | 'pending_conflict';
  onDeleteMisplacedCerts?: (certsToDelete: CertificateItem[]) => void;
  onRecordAuditLog?: (entry: {
    category: AppLogCategory;
    level: AppLogLevel;
    action: string;
    details: string;
    source?: string;
    target?: string;
    count?: number;
    repairEvidence?: PathRepairAuditEvidenceItem[];
  }) => void;
}

export const DiagnosticsRepairModal: React.FC<DiagnosticsRepairModalProps> = ({
  isOpen,
  onClose,
  certificates,
  initialTab = 'duplicates',
  onMoveDuplicatesToTrash,
  onRepairFolders,
  onDeleteMisplacedCerts,
  onRecordAuditLog,
}) => {
  const [activeTab, setActiveTab] = useState<'duplicates' | 'repairs' | 'crypto'>(initialTab);
  const [cryptoFilter, setCryptoFilter] = useState<'ALL' | CryptoPosture>('ALL');
  const [selectedDupIds, setSelectedDupIds] = useState<string[]>([]);
  const [selectedRepairIds, setSelectedRepairIds] = useState<string[]>([]);
  const [repairOverrides, setRepairOverrides] = useState<Record<string, RepairOverrideOptions>>({});
  const [trashSourceAfterRepair, setTrashSourceAfterRepair] = useState(true);
  const [pendingRiskConfirm, setPendingRiskConfirm] = useState(false);
  const [actionBanner, setActionBanner] = useState<string | null>(null);
  const [warningBanner, setWarningBanner] = useState<string | null>(null);
  const wasOpenRef = useRef(false);

  const dupSummary = useMemo(
    () => analyzeDuplicateCertificates(certificates),
    [certificates]
  );

  const baseRepairCandidates = useMemo(
    () => analyzePathRepairs(certificates),
    [certificates]
  );

  const repairCandidates = useMemo(
    () =>
      baseRepairCandidates.map((cand) => {
        const ov = repairOverrides[cand.cert.id];
        return ov ? recomputePathRepairCandidate(cand, certificates, ov) : cand;
      }),
    [baseRepairCandidates, certificates, repairOverrides]
  );

  const cryptoSummary = useMemo(
    () => analyzeCryptoSecurity(certificates),
    [certificates]
  );

  useEffect(() => {
    if (!isOpen) {
      wasOpenRef.current = false;
      return;
    }

    if (!wasOpenRef.current) {
      wasOpenRef.current = true;
      let resolvedTab = initialTab;
      if (initialTab === 'duplicates' && dupSummary.redundantCount === 0) {
        if (repairCandidates.length > 0) {
          resolvedTab = 'repairs';
        } else if (cryptoSummary.legacyWeakCount > 0) {
          resolvedTab = 'crypto';
        }
      }
      setActiveTab(resolvedTab);
      setActionBanner(null);
      setWarningBanner(null);
      setPendingRiskConfirm(false);
      setRepairOverrides({});

      const defaultDupIds = dupSummary.groups.flatMap((g) =>
        g.redundantEntries.filter((e) => e.defaultChecked).map((e) => e.cert.id)
      );
      setSelectedDupIds(defaultDupIds);
      setSelectedRepairIds(
        baseRepairCandidates.filter((r) => r.defaultChecked).map((r) => r.cert.id)
      );
      return;
    }

    const validDupIds = new Set(
      dupSummary.groups.flatMap((g) => g.redundantEntries.map((e) => e.cert.id))
    );
    setSelectedDupIds((prev) => prev.filter((id) => validDupIds.has(id)));

    const validRepairIds = new Set(baseRepairCandidates.map((r) => r.cert.id));
    setSelectedRepairIds((prev) => prev.filter((id) => validRepairIds.has(id)));
  }, [isOpen, initialTab, dupSummary, baseRepairCandidates, repairCandidates.length, cryptoSummary.legacyWeakCount]);

  if (!isOpen) return null;

  const toggleDupId = (id: string) => {
    setSelectedDupIds((prev) =>
      prev.includes(id) ? prev.filter((item) => item !== id) : [...prev, id]
    );
  };

  const toggleRepairId = (id: string) => {
    setPendingRiskConfirm(false);
    setWarningBanner(null);
    setSelectedRepairIds((prev) =>
      prev.includes(id) ? prev.filter((item) => item !== id) : [...prev, id]
    );
  };

  const updateRepairOverride = (
    certId: string,
    patch: Partial<RepairOverrideOptions>
  ) => {
    setPendingRiskConfirm(false);
    setWarningBanner(null);
    const prevOverride = repairOverrides[certId];
    const nextOverride = { ...prevOverride, ...patch };
    const baseCand = baseRepairCandidates.find((c) => c.cert.id === certId);
    if (baseCand) {
      const updatedCand = recomputePathRepairCandidate(baseCand, certificates, nextOverride);
      recordOidVerificationLog({
        actionType: 'OVERRIDE_APPLIED',
        certName: baseCand.cert.name,
        category: updatedCand.appliedSystemOverride || baseCand.cert.category,
        stage: baseCand.cert.oidDetectionStage || 'UNRESOLVED',
        matchedOid: baseCand.cert.matchedPolicyOid,
        detectedOids: baseCand.cert.detectedOids,
        issueType: updatedCand.issueType,
        sourcePath: updatedCand.sourcePath,
        targetPath: updatedCand.canonicalPath,
        conflictStatus: updatedCand.conflict.status,
        plannedFiles: updatedCand.plannedFiles,
        ambiguityReasons: updatedCand.ambiguityReasons,
        appliedSystemOverride: updatedCand.appliedSystemOverride,
        appliedTierOverride: updatedCand.appliedTierOverride,
        summary: updatedCand.oidVerificationLog,
      });
    }
    setRepairOverrides((prev) => ({
      ...prev,
      [certId]: nextOverride,
    }));
  };

  const selectedDupCerts = dupSummary.groups.flatMap((g) =>
    g.redundantEntries
      .filter((e) => selectedDupIds.includes(e.cert.id))
      .map((e) => e.cert)
  );

  const selectedRepairItems = repairCandidates.filter((r) =>
    selectedRepairIds.includes(r.cert.id)
  );

  const unresolvedClassificationItems = selectedRepairItems.filter(
    (item) =>
      item.ambiguityReasons.includes('AMBIGUOUS_SYSTEM') ||
      item.ambiguityReasons.includes('AMBIGUOUS_TIER')
  );

  const missingKeySelectedCount = selectedRepairItems.filter((item) =>
    item.ambiguityReasons.includes('MISSING_PRIVATE_KEY')
  ).length;

  const conflictMergeSelectedCount = selectedRepairItems.filter(
    (item) => item.conflict.status === 'CONFLICT_BACKUP_MERGE'
  ).length;

  const formatBytes = (bytes: number) => {
    if (bytes >= 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
    if (bytes >= 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${bytes} B`;
  };

  const selectedReclaimableBytes = selectedDupCerts.reduce((sum, c) => {
    return sum + (c.files?.certSize || 2048) + (c.files?.keySize || 1536);
  }, 0);

  const handleConfirmMoveDuplicates = () => {
    if (selectedDupCerts.length === 0) return;
    setWarningBanner(null);
    onMoveDuplicatesToTrash(selectedDupCerts);
    setActionBanner(
      `중복 사본 ${selectedDupCerts.length}건을 안전하게 휴지통으로 이동했습니다.`
    );
  };

  const handleConfirmRepairFolders = () => {
    if (selectedRepairItems.length === 0) return;

    if (unresolvedClassificationItems.length > 0) {
      const gateTraceId = createRepairTraceId('gate');
      const gateEvidence: PathRepairAuditEvidenceItem[] = unresolvedClassificationItems.map((item) => {
        recordOidVerificationLog({
          traceId: gateTraceId,
          actionType: 'GATE_BLOCKED',
          certName: item.cert.name,
          category: item.appliedSystemOverride || item.cert.category,
          stage: item.cert.oidDetectionStage || 'UNRESOLVED',
          matchedOid: item.cert.matchedPolicyOid,
          detectedOids: item.cert.detectedOids,
          issueType: item.issueType,
          sourcePath: item.sourcePath,
          targetPath: item.canonicalPath,
          conflictStatus: item.conflict.status,
          plannedFiles: item.plannedFiles,
          ambiguityReasons: item.ambiguityReasons,
          appliedSystemOverride: item.appliedSystemOverride,
          appliedTierOverride: item.appliedTierOverride,
          summary: `[GATE_BLOCKED] ${item.oidVerificationLog}`,
        });
        return {
          traceId: gateTraceId,
          certId: item.cert.id,
          certName: item.cert.name,
          subjectDn: item.cert.subjectDn,
          issuer: item.cert.issuer,
          category: item.appliedSystemOverride || item.cert.category,
          issueType: item.issueType,
          oidDetectionStage: item.cert.oidDetectionStage || 'UNRESOLVED',
          matchedPolicyOid: item.cert.matchedPolicyOid,
          detectedOids: item.cert.detectedOids,
          oidVerificationLog: `[GATE_BLOCKED] ${item.oidVerificationLog}`,
          sourcePath: item.sourcePath,
          canonicalPath: item.canonicalPath,
          conflictStatus: item.conflict.status,
          plannedFiles: item.plannedFiles,
          sha256: item.cert.files?.sha256,
          quarantinedSource: false,
          appliedSystemOverride: item.appliedSystemOverride,
          appliedTierOverride: item.appliedTierOverride,
        };
      });
      onRecordAuditLog?.({
        category: 'RESTORE',
        level: 'WARN',
        action: 'OID 체계·등급 모호성으로 자동 복구 보류',
        details:
          `[Trace=${gateTraceId}] ` +
          unresolvedClassificationItems
            .map((i) => `${i.cert.name}(${i.ambiguityReasons.join(',')}): ${i.oidVerificationLog}`)
            .join(' | '),
        source: unresolvedClassificationItems[0]?.sourcePath,
        target: unresolvedClassificationItems[0]?.canonicalPath,
        count: unresolvedClassificationItems.length,
        repairEvidence: gateEvidence,
      });
      const names = unresolvedClassificationItems
        .map((i) => i.cert.name)
        .slice(0, 3)
        .join(', ');
      setWarningBanner(
        `체계(NPKI/GPKI/EPKI) 또는 등급(class1/class2)이 확정되지 않은 항목(${names})이 있습니다. 카드 내 드롭다운에서 직접 선택한 뒤 실행해 주세요.`
      );
      return;
    }

    if ((missingKeySelectedCount > 0 || conflictMergeSelectedCount > 0) && !pendingRiskConfirm) {
      const riskTraceId = createRepairTraceId('risk');
      const riskItems = selectedRepairItems.filter(
        (item) =>
          item.ambiguityReasons.includes('MISSING_PRIVATE_KEY') ||
          item.conflict.status === 'CONFLICT_BACKUP_MERGE'
      );
      riskItems.forEach((item) => {
        recordOidVerificationLog({
          traceId: riskTraceId,
          actionType: 'RISK_PENDING',
          certName: item.cert.name,
          category: item.appliedSystemOverride || item.cert.category,
          stage: item.cert.oidDetectionStage || 'VERIFIED',
          matchedOid: item.cert.matchedPolicyOid,
          detectedOids: item.cert.detectedOids,
          issueType: item.issueType,
          sourcePath: item.sourcePath,
          targetPath: item.canonicalPath,
          conflictStatus: item.conflict.status,
          plannedFiles: item.plannedFiles,
          ambiguityReasons: item.ambiguityReasons,
          summary: `[RISK_CONFIRM_PENDING] ${item.oidVerificationLog}`,
        });
      });
      const parts: string[] = [];
      if (missingKeySelectedCount > 0) {
        parts.push(`개인키(.key) 누락 항목 ${missingKeySelectedCount}건(공개키만 이동)`);
      }
      if (conflictMergeSelectedCount > 0) {
        parts.push(`대상 위치 충돌 ${conflictMergeSelectedCount}건(기존 파일 휴지통 백업 후 병합)`);
      }
      onRecordAuditLog?.({
        category: 'RESTORE',
        level: 'WARN',
        action: '복구 전 개인키 누락·충돌 백업 사전 확인 대기',
        details: `[Trace=${riskTraceId}] ${parts.join(' · ')}`,
        source: riskItems[0]?.sourcePath,
        target: riskItems[0]?.canonicalPath,
        count: riskItems.length,
      });
      setWarningBanner(
        `사전 확인 필요: ${parts.join(' · ')}. 아래 [확인 후 안전 복구 실행] 버튼을 다시 누르면 진행됩니다.`
      );
      setPendingRiskConfirm(true);
      return;
    }

    setPendingRiskConfirm(false);
    setWarningBanner(null);
    const repairOutcome = onRepairFolders(selectedRepairItems, trashSourceAfterRepair);
    if (repairOutcome === 'pending_conflict') {
      setActionBanner(
        `대상 위치 충돌이 감지되어 확인 창을 열었습니다. 각 항목의 처리 방식을 선택하면 복구가 진행됩니다.`
      );
      return;
    }
    if (repairOutcome === 'empty') {
      setActionBanner(null);
      return;
    }
    setActionBanner(
      `비표준·오배치 인증서 ${selectedRepairItems.length}건을 표준 위치로 이동·복구했습니다 (SHA-256 손상 검사 완료).`
    );
  };

  const handleConfirmDeleteMisplaced = () => {
    if (selectedRepairItems.length === 0 || !onDeleteMisplacedCerts) return;
    setPendingRiskConfirm(false);
    setWarningBanner(null);
    const certs = selectedRepairItems.map((r) => r.cert);
    onDeleteMisplacedCerts(certs);
    setActionBanner(
      `위치 오류·비표준 인증서 ${certs.length}건을 안전하게 휴지통으로 삭제(격리)했습니다.`
    );
  };

  const filteredCryptoItems = cryptoSummary.items.filter((item) =>
    cryptoFilter === 'ALL' ? true : item.posture === cryptoFilter
  );

  const handleCopyCryptoAudit = async () => {
    const lines = [
      `[K-인증서 매니저 - 2027.02 보안강도(RSA 3072-bit) 점검 결과]`,
      `전체 ${cryptoSummary.totalScanned}건 · 3072-bit+ 충족 ${cryptoSummary.recommended3072Count}건 · 2048-bit 현행유효 ${cryptoSummary.standard2048Count}건 · 취약 ${cryptoSummary.legacyWeakCount}건`,
      '',
      ...cryptoSummary.items.map(
        (item, idx) =>
          `${idx + 1}. ${item.cert.name} | ${item.keyAlgorithm} ${item.keyBitLength}-bit · ${item.signatureAlgorithm} | ${item.summaryLabel} | 만료일 ${item.cert.validTo}`
      ),
    ];
    try {
      if (navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(lines.join('\n'));
        setActionBanner('보안강도(RSA 3072-bit) 점검 리포트를 클립보드에 복사했습니다.');
      }
    } catch {
      // ignore clipboard permission errors in restricted environments
    }
  };

  return (
    <div className="fixed inset-0 z-50 bg-black/70 backdrop-blur-xs flex items-center justify-center p-3 sm:p-5">
      <div
        className="w-full max-w-4xl max-h-[90vh] flex flex-col rounded-[8px] shadow-2xl overflow-hidden"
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
          <div className="flex items-center gap-3 min-w-0">
            <div
              className="w-9 h-9 rounded-[6px] flex items-center justify-center shrink-0"
              style={{
                backgroundColor: 'rgba(59, 130, 246, 0.14)',
                border: '1px solid rgba(59, 130, 246, 0.35)',
              }}
            >
              <Sparkles className="w-5 h-5" style={{ color: 'var(--wpf-accent-text)' }} />
            </div>
            <div className="min-w-0">
              <h2 className="text-[15px] font-bold truncate">
                중복 인증서 정리 · 잘못된 폴더 자동 복구
              </h2>
              <p className="text-xs truncate" style={{ color: 'var(--wpf-text-secondary)' }}>
                같은 인증서의 중복 사본은 휴지통으로 격리하고, 인식되지 않는 폴더는 표준 위치로 복구합니다.
              </p>
            </div>
          </div>

          <button
            type="button"
            onClick={onClose}
            className="wpf-btn-secondary wpf-native p-1.5 rounded-[6px] cursor-pointer"
            title="닫기"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        {/* Summary Strip & Tabs */}
        <div
          className="px-5 pt-3 pb-0 flex flex-wrap items-center justify-between gap-3 shrink-0"
          style={{
            backgroundColor: 'var(--wpf-bg-card)',
            borderBottom: '1px solid var(--wpf-border)',
          }}
        >
          <div className="flex items-center gap-1">
            <button
              type="button"
              onClick={() => {
                setActiveTab('duplicates');
                setActionBanner(null);
              }}
              className={`px-3.5 py-2 text-xs font-bold border-b-2 transition-colors cursor-pointer flex items-center gap-2 whitespace-nowrap ${
                activeTab === 'duplicates'
                  ? 'border-[#2563EB]'
                  : 'border-transparent hover:opacity-85'
              }`}
              style={{
                color:
                  activeTab === 'duplicates'
                    ? 'var(--wpf-accent-text)'
                    : 'var(--wpf-text-secondary)',
              }}
            >
              <CopyCheck className="w-4 h-4" />
              <span>중복 인증서 정리</span>
              <span
                className="tabular-nums font-extrabold text-[11px]"
                style={{
                  color:
                    dupSummary.redundantCount > 0
                      ? 'var(--wpf-badge-expiring-text)'
                      : 'var(--wpf-accent-green)',
                }}
              >
                {dupSummary.redundantCount}건
              </span>
            </button>

            <button
              type="button"
              onClick={() => {
                setActiveTab('repairs');
                setActionBanner(null);
              }}
              className={`px-3.5 py-2 text-xs font-bold border-b-2 transition-colors cursor-pointer flex items-center gap-2 whitespace-nowrap ${
                activeTab === 'repairs'
                  ? 'border-[#2563EB]'
                  : 'border-transparent hover:opacity-85'
              }`}
              style={{
                color:
                  activeTab === 'repairs'
                    ? 'var(--wpf-accent-text)'
                    : 'var(--wpf-text-secondary)',
              }}
            >
              <FolderSync className="w-4 h-4" />
              <span>잘못된 폴더 자동 복구</span>
              <span
                className="tabular-nums font-extrabold text-[11px]"
                style={{
                  color:
                    repairCandidates.length > 0
                      ? 'var(--wpf-badge-expiring-text)'
                      : 'var(--wpf-accent-green)',
                }}
              >
                {repairCandidates.length}건
              </span>
            </button>

            <button
              type="button"
              onClick={() => {
                setActiveTab('crypto');
                setActionBanner(null);
              }}
              className={`px-3.5 py-2 text-xs font-bold border-b-2 transition-colors cursor-pointer flex items-center gap-2 whitespace-nowrap ${
                activeTab === 'crypto'
                  ? 'border-[#2563EB]'
                  : 'border-transparent hover:opacity-85'
              }`}
              style={{
                color:
                  activeTab === 'crypto'
                    ? 'var(--wpf-accent-text)'
                    : 'var(--wpf-text-secondary)',
              }}
            >
              <ShieldCheck className="w-4 h-4" />
              <span>보안강도 점검 (3072-bit)</span>
              <span
                className="tabular-nums font-extrabold text-[11px]"
                style={{
                  color:
                    cryptoSummary.legacyWeakCount > 0
                      ? 'var(--wpf-accent-rose)'
                      : cryptoSummary.recommended3072Count > 0
                      ? 'var(--wpf-accent-green)'
                      : 'var(--wpf-badge-expiring-text)',
                }}
              >
                {cryptoSummary.legacyWeakCount > 0
                  ? `${cryptoSummary.legacyWeakCount}건 취약`
                  : `${cryptoSummary.recommended3072Count}/${cryptoSummary.totalScanned}`}
              </span>
            </button>
          </div>

          <div
            className="text-[11px] pb-2 flex items-center gap-3 tabular-nums"
            style={{ color: 'var(--wpf-text-secondary)' }}
          >
            <span>전체 스캔 {dupSummary.totalScanned}건</span>
            <span>·</span>
            <span>고유 인증서 {dupSummary.uniqueCount}건</span>
            <span>·</span>
            <span>정리 예상 {formatBytes(dupSummary.reclaimableBytes)}</span>
          </div>
        </div>

        {/* Action Feedback & Warning Banners */}
        {warningBanner && (
          <div
            className="mx-5 mt-3 px-3.5 py-2.5 rounded-[6px] text-xs font-semibold flex items-center justify-between gap-2 shrink-0"
            style={{
              backgroundColor: 'rgba(217, 119, 6, 0.14)',
              border: '1px solid rgba(217, 119, 6, 0.45)',
              color: 'var(--wpf-badge-expiring-text)',
            }}
          >
            <div className="flex items-center gap-2">
              <ShieldAlert className="w-4 h-4 shrink-0" />
              <span>{warningBanner}</span>
            </div>
            <button
              type="button"
              onClick={() => {
                setWarningBanner(null);
                setPendingRiskConfirm(false);
              }}
              className="opacity-75 hover:opacity-100 cursor-pointer"
            >
              <X className="w-3.5 h-3.5" />
            </button>
          </div>
        )}

        {actionBanner && (
          <div
            className="mx-5 mt-3 px-3.5 py-2 rounded-[6px] text-xs font-semibold flex items-center justify-between gap-2 shrink-0"
            style={{
              backgroundColor: 'var(--wpf-badge-valid-bg)',
              border: '1px solid var(--wpf-badge-valid-border)',
              color: 'var(--wpf-badge-valid-text)',
            }}
          >
            <div className="flex items-center gap-2">
              <CheckCircle2 className="w-4 h-4 shrink-0" />
              <span>{actionBanner}</span>
            </div>
            <button
              type="button"
              onClick={() => setActionBanner(null)}
              className="opacity-75 hover:opacity-100 cursor-pointer"
            >
              <X className="w-3.5 h-3.5" />
            </button>
          </div>
        )}

        {/* Body */}
        <div className="flex-1 min-h-0 overflow-y-auto p-5 space-y-4">
          {activeTab === 'duplicates' ? (
            dupSummary.groups.length === 0 ? (
              <div
                className="py-12 px-6 text-center rounded-[8px] space-y-2"
                style={{
                  backgroundColor: 'var(--wpf-bg-card)',
                  border: '1px solid var(--wpf-border)',
                }}
              >
                <CheckCircle2 className="w-10 h-10 mx-auto" style={{ color: 'var(--wpf-accent-green)' }} />
                <div className="text-sm font-bold">중복 저장된 인증서가 없습니다</div>
                <p className="text-xs" style={{ color: 'var(--wpf-text-secondary)' }}>
                  현재 PC와 USB의 모든 인증서가 고유한 원본으로 깔끔하게 관리되고 있습니다.
                </p>
              </div>
            ) : (
              <>
                <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
                  <div
                    className="flex items-center gap-2"
                    style={{ color: 'var(--wpf-text-secondary)' }}
                  >
                    <ShieldCheck className="w-4 h-4 shrink-0" style={{ color: 'var(--wpf-accent-green)' }} />
                    <span>
                      각 묶음의 <strong>표준 원본 1개는 자동 보존</strong>되며 삭제되지 않습니다. 선택한 사본은 영구 삭제 대신 <strong>휴지통</strong>으로 이동합니다.
                    </span>
                  </div>
                  <div className="flex items-center gap-2">
                    <button
                      type="button"
                      onClick={() =>
                        setSelectedDupIds(
                          dupSummary.groups.flatMap((g) =>
                            g.redundantEntries
                              .filter((e) => e.defaultChecked)
                              .map((e) => e.cert.id)
                          )
                        )
                      }
                      className="wpf-btn-secondary wpf-native px-2.5 py-1 text-[11px] cursor-pointer"
                    >
                      권장 항목만 선택
                    </button>
                    <button
                      type="button"
                      onClick={() => setSelectedDupIds([])}
                      className="wpf-btn-secondary wpf-native px-2.5 py-1 text-[11px] cursor-pointer"
                    >
                      선택 해제
                    </button>
                  </div>
                </div>

                {dupSummary.groups.map((group) => (
                  <div
                    key={group.key}
                    className="rounded-[8px] overflow-hidden"
                    style={{
                      backgroundColor: 'var(--wpf-bg-card)',
                      border: '1px solid var(--wpf-border)',
                    }}
                  >
                    {/* Group Header */}
                    <div
                      className="px-4 py-2.5 flex flex-wrap items-center justify-between gap-2"
                      style={{
                        backgroundColor: 'var(--wpf-bg-dark)',
                        borderBottom: '1px solid var(--wpf-border)',
                      }}
                    >
                      <div className="flex items-center gap-2 min-w-0">
                        <span className="text-sm font-bold truncate">
                          {group.name}
                        </span>
                        <span
                          className="text-xs truncate"
                          style={{ color: 'var(--wpf-text-secondary)' }}
                        >
                          · {group.issuer} · 만료 {group.validTo}
                        </span>
                      </div>
                      <div className="text-[11px] font-mono tabular-nums" style={{ color: 'var(--wpf-text-muted)' }}>
                        총 {group.redundantEntries.length + 1}개 사본 (일련번호 {group.serialNumber})
                      </div>
                    </div>

                    {/* Primary Preserved Row */}
                    <div
                      className="px-4 py-2.5 flex items-center justify-between gap-3"
                      style={{
                        backgroundColor: 'rgba(16, 185, 129, 0.06)',
                        borderBottom: '1px solid var(--wpf-border)',
                      }}
                    >
                      <div className="flex items-center gap-2.5 min-w-0 flex-1">
                        <ShieldCheck className="w-4 h-4 shrink-0" style={{ color: 'var(--wpf-accent-green)' }} />
                        <div className="min-w-0 flex-1">
                          <div className="flex items-center gap-2 text-xs font-bold" style={{ color: 'var(--wpf-accent-green)' }}>
                            <span>표준 원본 · 자동 보존 (삭제 불가)</span>
                            <span style={{ color: 'var(--wpf-text-secondary)' }}>
                              · {group.primaryCert.sourceDrive}
                            </span>
                          </div>
                          <div
                            className="text-[11px] font-mono truncate mt-0.5"
                            style={{ color: 'var(--wpf-text-secondary)' }}
                            title={group.primaryCert.sourceLocation}
                          >
                            {group.primaryCert.sourceLocation}
                          </div>
                        </div>
                      </div>
                    </div>

                    {/* Redundant Copy Rows */}
                    <div className="divide-y" style={{ borderColor: 'var(--wpf-border)' }}>
                      {group.redundantEntries.map((entry) => {
                        const checked = selectedDupIds.includes(entry.cert.id);
                        const isUsb = entry.locationKind === 'USB';
                        return (
                          <label
                            key={entry.cert.id}
                            className="px-4 py-2.5 flex items-center justify-between gap-3 cursor-pointer hover:bg-white/5 transition-colors"
                          >
                            <div className="flex items-center gap-3 min-w-0 flex-1">
                              <input
                                type="checkbox"
                                checked={checked}
                                onChange={() => toggleDupId(entry.cert.id)}
                                className="w-4 h-4 rounded accent-[#2563EB] cursor-pointer shrink-0"
                              />
                              {isUsb ? (
                                <HardDrive className="w-4 h-4 shrink-0" style={{ color: 'var(--wpf-accent-green)' }} />
                              ) : (
                                <Laptop className="w-4 h-4 shrink-0" style={{ color: 'var(--wpf-accent-text)' }} />
                              )}
                              <div className="min-w-0 flex-1">
                                <div className="flex items-center gap-2 text-xs">
                                  <span className="font-semibold">
                                    {entry.cert.sourceDrive}
                                  </span>
                                  <span
                                    className="font-semibold"
                                    style={{
                                      color:
                                        entry.locationKind === 'PC_NON_STANDARD'
                                          ? 'var(--wpf-badge-expiring-text)'
                                          : isUsb
                                          ? 'var(--wpf-accent-green)'
                                          : 'var(--wpf-text-secondary)',
                                    }}
                                  >
                                    · {entry.reasonBadge}
                                  </span>
                                </div>
                                <div
                                  className="text-[11px] font-mono truncate mt-0.5"
                                  style={{ color: 'var(--wpf-text-secondary)' }}
                                  title={entry.cert.sourceLocation}
                                >
                                  {entry.cert.sourceLocation}
                                </div>
                              </div>
                            </div>

                            <span
                              className="text-[11px] tabular-nums shrink-0"
                              style={{ color: 'var(--wpf-text-muted)' }}
                            >
                              {formatBytes(
                                (entry.cert.files?.certSize || 2048) +
                                  (entry.cert.files?.keySize || 1536)
                              )}
                            </span>
                          </label>
                        );
                      })}
                    </div>
                  </div>
                ))}
              </>
            )
          ) : activeTab === 'repairs' ? (
            repairCandidates.length === 0 ? (
            <div
              className="py-12 px-6 text-center rounded-[8px] space-y-2"
              style={{
                backgroundColor: 'var(--wpf-bg-card)',
                border: '1px solid var(--wpf-border)',
              }}
            >
              <CheckCircle2 className="w-10 h-10 mx-auto" style={{ color: 'var(--wpf-accent-green)' }} />
              <div className="text-sm font-bold">잘못된 폴더 위치가 감지되지 않았습니다</div>
              <p className="text-xs" style={{ color: 'var(--wpf-text-secondary)' }}>
                모든 인증서가 정부(GPKI)·교육(EPKI)·은행(NPKI) 표준 폴더에 올바르게 저장되어 있습니다.
              </p>
            </div>
          ) : (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
                <div
                  className="flex items-center gap-2"
                  style={{ color: 'var(--wpf-text-secondary)' }}
                >
                  <AlertTriangle className="w-4 h-4 shrink-0" style={{ color: 'var(--wpf-badge-expiring-text)' }} />
                  <span>
                    먼저 표준 위치로 안전하게 복사·손상 검사(SHA-256)를 완료한 뒤 기존 비표준 폴더를 정리합니다.
                  </span>
                </div>
                <label className="flex items-center gap-2 cursor-pointer select-none font-semibold">
                  <input
                    type="checkbox"
                    checked={trashSourceAfterRepair}
                    onChange={(e) => setTrashSourceAfterRepair(e.target.checked)}
                    className="w-4 h-4 rounded accent-[#2563EB] cursor-pointer"
                  />
                  <span>복구 완료 후 기존 잘못된 폴더를 휴지통으로 정리</span>
                </label>
              </div>

              <div className="space-y-3">
                {repairCandidates.map((item) => {
                  const checked = selectedRepairIds.includes(item.cert.id);
                  const ov = repairOverrides[item.cert.id] || {};
                  const effectiveCategory: CertCategory =
                    ov.systemOverride && ov.systemOverride !== 'UNKNOWN'
                      ? ov.systemOverride
                      : item.cert.category;
                  const showSystemSelect =
                    item.cert.category === 'UNKNOWN' ||
                    item.ambiguityReasons.includes('AMBIGUOUS_SYSTEM');
                  const showTierSelect =
                    effectiveCategory === 'GPKI_GOV' ||
                    effectiveCategory === 'EPKI_EDU' ||
                    item.ambiguityReasons.includes('AMBIGUOUS_TIER');

                  return (
                    <div
                      key={item.cert.id}
                      className="rounded-[8px] p-3.5 transition-colors"
                      style={{
                        backgroundColor: 'var(--wpf-bg-card)',
                        border: checked
                          ? '1px solid #3B82F6'
                          : '1px solid var(--wpf-border)',
                      }}
                    >
                      <div className="flex items-start gap-3">
                        <input
                          id={`repair-chk-${item.cert.id}`}
                          type="checkbox"
                          checked={checked}
                          onChange={() => toggleRepairId(item.cert.id)}
                          className="w-4 h-4 mt-0.5 rounded accent-[#2563EB] cursor-pointer shrink-0"
                        />
                        <div className="min-w-0 flex-1 space-y-2">
                          <div className="flex flex-wrap items-center justify-between gap-2">
                            <label
                              htmlFor={`repair-chk-${item.cert.id}`}
                              className="flex items-center gap-2 cursor-pointer flex-wrap"
                            >
                              <span className="text-sm font-bold">
                                {item.cert.name}
                              </span>
                              <span
                                className="text-xs font-semibold"
                                style={{ color: 'var(--wpf-badge-expiring-text)' }}
                              >
                                · {item.issueTitle}
                              </span>
                            </label>
                            <span
                              className="text-[11px]"
                              style={{ color: 'var(--wpf-text-secondary)' }}
                            >
                              {item.cert.issuer}
                            </span>
                          </div>

                          <p
                            className="text-xs"
                            style={{ color: 'var(--wpf-text-secondary)' }}
                          >
                            {item.issueDescription}
                          </p>

                          {/* Shared folder file-level isolation info */}
                          {item.sharedFolderSiblings > 1 && (
                            <div
                              className="flex items-start gap-1.5 text-[11px] font-medium"
                              style={{ color: 'var(--wpf-accent-text)' }}
                            >
                              <Info className="w-3.5 h-3.5 shrink-0 mt-0.5" />
                              <span className="font-mono">
                                공유 폴더 격리 모드 · 이 인증서 파일만 이동: {item.plannedFiles.join(', ')}
                              </span>
                            </div>
                          )}

                          {/* Ambiguity / missing-key notice */}
                          {item.ambiguityDescriptions.length > 0 && (
                            <div
                              className="flex items-start gap-1.5 px-2.5 py-1.5 rounded-[4px] text-[11px] font-semibold"
                              style={{
                                backgroundColor: 'rgba(217, 119, 6, 0.12)',
                                color: 'var(--wpf-badge-expiring-text)',
                              }}
                            >
                              <AlertTriangle className="w-3.5 h-3.5 shrink-0 mt-0.5" />
                              <span>{item.ambiguityDescriptions.join(' / ')}</span>
                            </div>
                          )}

                          {/* Destination conflict / identical-skip notice */}
                          {item.conflict.status !== 'NONE' && (
                            <div
                              className="flex items-start gap-1.5 px-2.5 py-1.5 rounded-[4px] text-[11px] font-semibold"
                              style={{
                                backgroundColor:
                                  item.conflict.status === 'CONFLICT_BACKUP_MERGE'
                                    ? 'rgba(37, 99, 235, 0.14)'
                                    : 'rgba(16, 185, 129, 0.12)',
                                color:
                                  item.conflict.status === 'CONFLICT_BACKUP_MERGE'
                                    ? 'var(--wpf-accent-text)'
                                    : 'var(--wpf-accent-green)',
                              }}
                            >
                              <Info className="w-3.5 h-3.5 shrink-0 mt-0.5" />
                              <span>{item.conflict.summary}</span>
                            </div>
                          )}

                          {/* Disambiguation selectors */}
                          {(showSystemSelect || showTierSelect) && (
                            <div className="flex flex-wrap items-center gap-3 pt-0.5 text-[11px]">
                              {showSystemSelect && (
                                <div className="flex items-center gap-1.5">
                                  <span style={{ color: 'var(--wpf-text-secondary)' }}>
                                    대상 체계:
                                  </span>
                                  <select
                                    value={ov.systemOverride || 'UNKNOWN'}
                                    onChange={(e) =>
                                      updateRepairOverride(item.cert.id, {
                                        systemOverride:
                                          e.target.value === 'UNKNOWN'
                                            ? undefined
                                            : (e.target.value as CertCategory),
                                      })
                                    }
                                    className="px-2 py-1 rounded-[4px] text-[11px] font-semibold cursor-pointer"
                                    style={{
                                      backgroundColor: 'var(--wpf-bg-dark)',
                                      border: '1px solid var(--wpf-border)',
                                      color: 'var(--wpf-text-primary)',
                                    }}
                                  >
                                    <option value="UNKNOWN">자동 판별 (선택 필요)</option>
                                    <option value="NPKI_BANK">NPKI (금융·공동)</option>
                                    <option value="GPKI_GOV">GPKI (행정전자서명)</option>
                                    <option value="EPKI_EDU">EPKI (교육전자서명)</option>
                                  </select>
                                </div>
                              )}

                              {showTierSelect && (
                                <div className="flex items-center gap-1.5">
                                  <span style={{ color: 'var(--wpf-text-secondary)' }}>
                                    용도 등급:
                                  </span>
                                  <select
                                    value={ov.tierOverride || 'AUTO'}
                                    onChange={(e) =>
                                      updateRepairOverride(item.cert.id, {
                                        tierOverride:
                                          e.target.value === 'AUTO'
                                            ? undefined
                                            : (e.target.value as 'class1' | 'class2'),
                                      })
                                    }
                                    className="px-2 py-1 rounded-[4px] text-[11px] font-semibold cursor-pointer"
                                    style={{
                                      backgroundColor: 'var(--wpf-bg-dark)',
                                      border: '1px solid var(--wpf-border)',
                                      color: 'var(--wpf-text-primary)',
                                    }}
                                  >
                                    <option value="AUTO">자동 판별</option>
                                    <option value="class1">class1 (기관·서버용)</option>
                                    <option value="class2">class2 (공무원·교원 개인)</option>
                                  </select>
                                </div>
                              )}
                            </div>
                          )}

                          {/* OID verification trace log */}
                          <div
                            className="px-2.5 py-1 rounded-[4px] text-[10.5px] font-mono break-all"
                            style={{
                              backgroundColor: 'var(--wpf-bg-dark)',
                              border: '1px solid var(--wpf-border)',
                              color: 'var(--wpf-text-secondary)',
                            }}
                          >
                            OID 판별 검증: {item.oidVerificationLog}
                          </div>

                          {/* Before -> After Diff Preview */}
                          <div
                            className="grid grid-cols-1 lg:grid-cols-[1fr_auto_1fr] items-center gap-2 p-2.5 rounded-[6px] text-[11px] font-mono"
                            style={{
                              backgroundColor: 'var(--wpf-bg-dark)',
                            }}
                          >
                            <div className="min-w-0">
                              <div className="text-[10px] font-sans font-bold mb-0.5" style={{ color: 'var(--wpf-badge-expiring-text)' }}>
                                현재 위치 (비표준 · 미인식)
                              </div>
                              <div className="truncate" title={item.sourcePath}>
                                {item.sourcePath}
                              </div>
                            </div>

                            <ArrowRight className="w-4 h-4 shrink-0 hidden lg:block" style={{ color: 'var(--wpf-accent-green)' }} />

                            <div className="min-w-0">
                              <div className="text-[10px] font-sans font-bold mb-0.5" style={{ color: 'var(--wpf-accent-green)' }}>
                                복구 위치 (표준 경로)
                              </div>
                              <div
                                className="truncate font-semibold"
                                style={{ color: 'var(--wpf-accent-green)' }}
                                title={item.canonicalPath}
                              >
                                {item.canonicalPath}
                              </div>
                            </div>
                          </div>
                        </div>
                      </div>
                    </div>
                  );
                })}
              </div>
            </>
            )
          ) : (
            <>
              <div
                className="p-3.5 rounded-[8px] space-y-2"
                style={{
                  backgroundColor: 'var(--wpf-bg-card)',
                  border: '1px solid var(--wpf-border)',
                }}
              >
                <div className="text-xs font-bold flex items-center justify-between gap-2 flex-wrap">
                  <span>2027.02.15 KISA RSA 3072-bit 보안강도 상향 기준 점검</span>
                  <span className="text-[11px] font-normal tabular-nums" style={{ color: 'var(--wpf-text-secondary)' }}>
                    2026.04.27 공지 · 2027.02.15 신규/갱신 순차 전환
                  </span>
                </div>
                <p className="text-[11.5px] leading-relaxed" style={{ color: 'var(--wpf-text-secondary)' }}>
                  현재 사용 중인 RSA 2048-bit 인증서는 만료일까지 정상 사용할 수 있으며, 2027.02.15 이후 신규 발급 및 갱신 시 RSA 3072-bit 규격이 적용됩니다.
                </p>
                <div className="grid grid-cols-1 sm:grid-cols-3 gap-2 pt-1 tabular-nums">
                  <button
                    type="button"
                    onClick={() => setCryptoFilter((prev) => (prev === 'recommended_3072' ? 'ALL' : 'recommended_3072'))}
                    className="text-left p-2.5 rounded-[6px] cursor-pointer transition-colors"
                    style={{
                      backgroundColor: 'var(--wpf-bg-dark)',
                      border: cryptoFilter === 'recommended_3072' ? '1px solid #16A34A' : '1px solid var(--wpf-border)',
                    }}
                  >
                    <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>차세대 규격 (3072-bit+)</div>
                    <div className="text-base font-bold mt-0.5" style={{ color: 'var(--wpf-accent-green)' }}>{cryptoSummary.recommended3072Count}건</div>
                  </button>
                  <button
                    type="button"
                    onClick={() => setCryptoFilter((prev) => (prev === 'standard_2048_transition' ? 'ALL' : 'standard_2048_transition'))}
                    className="text-left p-2.5 rounded-[6px] cursor-pointer transition-colors"
                    style={{
                      backgroundColor: 'var(--wpf-bg-dark)',
                      border: cryptoFilter === 'standard_2048_transition' ? '1px solid #D97706' : '1px solid var(--wpf-border)',
                    }}
                  >
                    <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>현행 유효 (2048-bit · 전환 예정)</div>
                    <div className="text-base font-bold mt-0.5" style={{ color: 'var(--wpf-badge-expiring-text)' }}>{cryptoSummary.standard2048Count}건</div>
                  </button>
                  <button
                    type="button"
                    onClick={() => setCryptoFilter((prev) => (prev === 'legacy_weak' ? 'ALL' : 'legacy_weak'))}
                    className="text-left p-2.5 rounded-[6px] cursor-pointer transition-colors"
                    style={{
                      backgroundColor: 'var(--wpf-bg-dark)',
                      border: cryptoFilter === 'legacy_weak' ? '1px solid #DC2626' : '1px solid var(--wpf-border)',
                    }}
                  >
                    <div className="text-[11px]" style={{ color: 'var(--wpf-text-secondary)' }}>취약 규격 (1024-bit / SHA-1)</div>
                    <div className="text-base font-bold mt-0.5" style={{ color: 'var(--wpf-accent-rose)' }}>{cryptoSummary.legacyWeakCount}건</div>
                  </button>
                </div>
              </div>

              <div className="flex items-center justify-between gap-2 flex-wrap">
                <div className="flex items-center gap-1.5 text-[11px]">
                  {[
                    { id: 'ALL' as const, label: `전체 (${cryptoSummary.totalScanned})` },
                    { id: 'legacy_weak' as const, label: `취약 (${cryptoSummary.legacyWeakCount})` },
                    { id: 'standard_2048_transition' as const, label: `2048-bit (${cryptoSummary.standard2048Count})` },
                    { id: 'recommended_3072' as const, label: `3072-bit+ (${cryptoSummary.recommended3072Count})` },
                  ].map((f) => (
                    <button
                      key={f.id}
                      type="button"
                      onClick={() => setCryptoFilter(f.id)}
                      className={`px-2.5 py-1 rounded-[4px] font-bold cursor-pointer tabular-nums ${
                        cryptoFilter === f.id ? 'bg-[#2563EB] text-white' : 'wpf-btn-secondary wpf-native'
                      }`}
                    >
                      {f.label}
                    </button>
                  ))}
                </div>
                <button
                  type="button"
                  onClick={handleCopyCryptoAudit}
                  className="wpf-btn-secondary wpf-native px-2.5 py-1 text-[11px] flex items-center gap-1 cursor-pointer"
                >
                  <Copy className="w-3 h-3" />
                  <span>점검 리포트 복사</span>
                </button>
              </div>

              {filteredCryptoItems.length === 0 ? (
                <div
                  className="py-10 px-6 text-center rounded-[8px] text-xs"
                  style={{
                    backgroundColor: 'var(--wpf-bg-card)',
                    border: '1px solid var(--wpf-border)',
                    color: 'var(--wpf-text-secondary)',
                  }}
                >
                  선택한 조건에 해당하는 인증서가 없습니다.
                </div>
              ) : (
                <div
                  className="rounded-[8px] divide-y overflow-hidden"
                  style={{
                    backgroundColor: 'var(--wpf-bg-card)',
                    border: '1px solid var(--wpf-border)',
                  }}
                >
                  {filteredCryptoItems.map((item) => {
                    const postureColor =
                      item.posture === 'recommended_3072'
                        ? 'var(--wpf-accent-green)'
                        : item.posture === 'legacy_weak'
                        ? 'var(--wpf-accent-rose)'
                        : 'var(--wpf-badge-expiring-text)';
                    return (
                      <div
                        key={item.cert.id}
                        className="px-4 py-3 flex flex-col sm:flex-row sm:items-center justify-between gap-2"
                        style={{ borderColor: 'var(--wpf-border)' }}
                      >
                        <div className="min-w-0 flex-1">
                          <div className="flex items-center gap-2 flex-wrap">
                            <span className="text-xs font-bold truncate">{item.cert.name}</span>
                            <span
                              className="text-[11px] font-mono tabular-nums"
                              style={{ color: 'var(--wpf-accent-text)' }}
                            >
                              {item.keyAlgorithm} {item.keyBitLength}-bit · {item.signatureAlgorithm}
                            </span>
                          </div>
                          <div className="text-[11px] mt-0.5 truncate" style={{ color: 'var(--wpf-text-secondary)' }}>
                            {item.cert.issuer} · {item.cert.sourceDrive} · 만료일 {item.cert.validTo}
                          </div>
                          <div className="text-[11px] mt-1" style={{ color: 'var(--wpf-text-secondary)' }}>
                            {item.recommendation}
                          </div>
                        </div>
                        <div
                          className="text-[11px] font-bold shrink-0 tabular-nums"
                          style={{ color: postureColor }}
                        >
                          {item.summaryLabel}
                        </div>
                      </div>
                    );
                  })}
                </div>
              )}
            </>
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
          <div className="text-xs" style={{ color: 'var(--wpf-text-secondary)' }}>
            {activeTab === 'duplicates' ? (
              <span className="tabular-nums">
                선택된 사본 <strong>{selectedDupCerts.length}건</strong> · 예상 정리 용량{' '}
                <strong>{formatBytes(selectedReclaimableBytes)}</strong>
              </span>
            ) : activeTab === 'repairs' ? (
              <span className="tabular-nums">
                복구 대상 <strong>{selectedRepairItems.length}건</strong> 선택됨
              </span>
            ) : (
              <span className="tabular-nums">
                보안강도 점검 <strong>{cryptoSummary.totalScanned}건</strong> · 3072-bit+{' '}
                <strong>{cryptoSummary.recommended3072Count}건</strong> · 취약{' '}
                <strong>{cryptoSummary.legacyWeakCount}건</strong>
              </span>
            )}
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={onClose}
              className="wpf-btn-secondary wpf-native px-4 py-2 text-xs font-semibold cursor-pointer"
            >
              닫기
            </button>

            {activeTab === 'duplicates' ? (
              <button
                type="button"
                disabled={selectedDupCerts.length === 0}
                onClick={handleConfirmMoveDuplicates}
                className="px-4 py-2 rounded-[6px] bg-[#D97706] hover:bg-[#B45309] disabled:opacity-45 disabled:cursor-not-allowed text-white text-xs font-bold flex items-center gap-1.5 cursor-pointer"
              >
                <Trash2 className="w-3.5 h-3.5" />
                <span>선택 항목 휴지통으로 이동 ({selectedDupCerts.length})</span>
              </button>
            ) : activeTab === 'repairs' ? (
              <div className="flex items-center gap-2">
                {onDeleteMisplacedCerts && (
                  <button
                    type="button"
                    disabled={selectedRepairItems.length === 0}
                    onClick={handleConfirmDeleteMisplaced}
                    className="px-4 py-2 rounded-[6px] bg-[#B91C1C] hover:bg-[#991B1B] disabled:opacity-45 disabled:cursor-not-allowed text-white text-xs font-bold flex items-center gap-1.5 cursor-pointer"
                  >
                    <Trash2 className="w-3.5 h-3.5" />
                    <span>선택 항목 삭제 (휴지통) ({selectedRepairItems.length})</span>
                  </button>
                )}
                <button
                  type="button"
                  disabled={selectedRepairItems.length === 0}
                  onClick={handleConfirmRepairFolders}
                  className={`px-4 py-2 rounded-[6px] disabled:opacity-45 disabled:cursor-not-allowed text-white text-xs font-bold flex items-center gap-1.5 cursor-pointer ${
                    pendingRiskConfirm
                      ? 'bg-[#D97706] hover:bg-[#B45309]'
                      : 'bg-[#059669] hover:bg-[#047857]'
                  }`}
                >
                  <Check className="w-3.5 h-3.5" />
                  <span>
                    {pendingRiskConfirm
                      ? `확인 후 안전 복구 실행 (${selectedRepairItems.length})`
                      : `표준 위치로 이동·복구 (${selectedRepairItems.length})`}
                  </span>
                </button>
              </div>
            ) : null}
          </div>
        </div>
      </div>
    </div>
  );
};
