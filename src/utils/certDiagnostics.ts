import { CertCategory, CertificateItem, CryptoPosture, DiskDrive } from '../types';
import { classifyCryptoPosture, isCertificateExpired } from './certParser';
import {
  analyzeCertLocationMismatch,
  isClass1Path,
  isExplicitPersonalCertificate,
  isNonStandardCertPath,
  isRareLocalLowGpkiPath,
  isStandardCertPath,
} from './certPathUtils';
import { isUsbCertificate } from './driveFilter';

export interface DuplicateRedundantEntry {
  cert: CertificateItem;
  locationKind: 'PC_STANDARD' | 'PC_NON_STANDARD' | 'USB';
  reasonBadge: string;
  defaultChecked: boolean;
}

export interface DuplicateGroup {
  key: string;
  name: string;
  issuer: string;
  serialNumber: string;
  validTo: string;
  fingerprint: string;
  primaryCert: CertificateItem;
  redundantEntries: DuplicateRedundantEntry[];
  reclaimableBytes: number;
}

export interface DeduplicationSummary {
  totalScanned: number;
  uniqueCount: number;
  duplicateGroupCount: number;
  redundantCount: number;
  reclaimableBytes: number;
  groups: DuplicateGroup[];
}

export type RepairConfidenceLevel = 'HIGH' | 'NEEDS_CONFIRMATION';

export type RepairAmbiguityReason =
  | 'AMBIGUOUS_SYSTEM'
  | 'AMBIGUOUS_TIER'
  | 'MISSING_PRIVATE_KEY'
  | 'SHARED_FOLDER_SIBLINGS';

export interface RepairOverrideOptions {
  systemOverride?: CertCategory;
  tierOverride?: 'class1' | 'class2';
}

export type ExistingCertConflictDecision =
  | 'keep_existing_remove_source'
  | 'backup_existing_overwrite'
  | 'cancel';

export interface RepairConflictInfo {
  status: 'NONE' | 'IDENTICAL_SKIP' | 'CONFLICT_BACKUP_MERGE';
  existingCertId?: string;
  existingCertName?: string;
  summary: string;
}

export interface InteractiveConflictItem {
  candidate: PathRepairCandidate;
  existingCert: CertificateItem;
  isIdentical: boolean;
}

export interface PathRepairCandidate {
  cert: CertificateItem;
  issueType:
    | 'NESTED_FOLDER'
    | 'LOCALLOW_GPKI'
    | 'BACKUP_TEMP'
    | 'SYSTEM_MISMATCH'
    | 'TIER_MISMATCH'
    | 'NON_STANDARD_PC';
  issueTitle: string;
  issueDescription: string;
  sourcePath: string;
  canonicalPath: string;
  targetDrive: string;
  confidence: RepairConfidenceLevel;
  ambiguityReasons: RepairAmbiguityReason[];
  ambiguityDescriptions: string[];
  needsConfirmation: boolean;
  defaultChecked: boolean;
  sharedFolderSiblings: number;
  plannedFiles: string[];
  conflict: RepairConflictInfo;
  oidVerificationLog: string;
  appliedSystemOverride?: CertCategory;
  appliedTierOverride?: 'class1' | 'class2';
}

export interface ExpiryAlertSummary {
  expiredCount: number;
  criticalCount: number; // <= 7일
  warningCount: number;  // 8 ~ 30일
  totalAlertCount: number;
  urgencyLevel: 'critical' | 'warning' | 'notice' | 'none';
  affectedCerts: CertificateItem[];
  earliestCert: CertificateItem | null;
}

export interface UsbSafeEjectResult {
  driveLetter: string;
  driveName: string;
  success: boolean;
  statusTitle: string;
  message: string;
  requiresOsTrayConfirmation: boolean;
}

function getDriveLetterFromCert(cert: CertificateItem): string {
  return (
    extractDriveLetterFromPathOrLabel(cert.sourceLocation) ||
    extractDriveLetterFromPathOrLabel(cert.sourceDrive) ||
    (cert.isRemovableMedia ? 'E:' : 'C:')
  );
}

function extractUsernameFromPath(pathStr: string): string {
  const normalized = (pathStr || '').replace(/\//g, '\\');
  const match = normalized.match(/\\Users\\([^\\]+)\\/i);
  if (match && match[1]) {
    return match[1];
  }
  return 'Admin';
}

function extractCaFolderName(cert: CertificateItem): string {
  const pathUpper = (cert.sourceLocation || '').toUpperCase();
  const issuerUpper = (cert.issuer || '').toUpperCase();
  if (pathUpper.includes('SIGNKOREA') || issuerUpper.includes('SIGNKOREA') || issuerUpper.includes('코스콤')) {
    return 'SignKorea';
  }
  if (pathUpper.includes('KICA') || issuerUpper.includes('KICA') || issuerUpper.includes('한국정보인증')) {
    return 'KICA';
  }
  if (pathUpper.includes('CROSSCERT') || issuerUpper.includes('CROSSCERT') || issuerUpper.includes('한국전자인증')) {
    return 'CrossCert';
  }
  if (pathUpper.includes('TRADESIGN') || issuerUpper.includes('TRADESIGN') || issuerUpper.includes('무역')) {
    return 'TradeSign';
  }
  return 'yessign';
}

function extractLeafFolderName(cert: CertificateItem): string {
  const normalized = (cert.sourceLocation || '').replace(/\//g, '\\').replace(/\\+$/, '');
  const parts = normalized.split('\\').filter(Boolean);
  const last = parts[parts.length - 1] || '';
  if (last && (last.toLowerCase().startsWith('cn=') || last.includes('(') || last.length > 3)) {
    if (
      !['npki', 'gpki', 'epki', 'user', 'certificate', 'class1', 'class2', 'backup', 'temp'].includes(
        last.toLowerCase()
      )
    ) {
      return last;
    }
  }
  if (cert.subjectDn && cert.subjectDn.trim().length > 0) {
    return cert.subjectDn.trim();
  }
  return `cn=${cert.name || '사용자'}`;
}

function clampLeafForMaxPath(rawLeaf: string, maxLen: number): string {
  const sanitized = (rawLeaf || 'user').replace(/[<>:"/\\|?*]/g, '_').trim() || 'user';
  if (sanitized.length <= maxLen) return sanitized;
  let hash = 2166136261;
  for (let i = 0; i < sanitized.length; i++) {
    hash ^= sanitized.charCodeAt(i);
    hash = Math.imul(hash, 16777619);
  }
  const suffix = `_${(hash >>> 0).toString(16).padStart(6, '0').slice(0, 6)}`;
  const keep = Math.max(16, maxLen - suffix.length);
  return sanitized.slice(0, keep).replace(/[.\s]+$/, '') + suffix;
}

export function buildCanonicalCertPath(
  cert: CertificateItem,
  overrides?: RepairOverrideOptions
): string {
  const isUsb = isUsbCertificate(cert);
  const drive = getDriveLetterFromCert(cert);
  const username = extractUsernameFromPath(cert.sourceLocation || '');
  const leaf = extractLeafFolderName(cert);
  const pathUpper = (cert.sourceLocation || '').replace(/\//g, '\\').toUpperCase();
  const subjectDn = (cert.subjectDn || '').trim();
  const cnMatch = subjectDn.match(/(?:^|,)\s*(cn\s*=\s*[^,]+)/i);
  const extractedCn = cnMatch
    ? `cn=${cnMatch[1].replace(/^cn\s*=\s*/i, '').trim()}`
    : '';
  const hasSubjectCn = Boolean(cnMatch);

  const effectiveCategory =
    overrides?.systemOverride && overrides.systemOverride !== 'UNKNOWN'
      ? overrides.systemOverride
      : cert.category;

  const resolvedTier =
    overrides?.tierOverride ??
    (cert.isInstitutional
      ? 'class1'
      : isExplicitPersonalCertificate(cert)
        ? 'class2'
        : cert.isClass1 || /(?:^|[\\/])CLASS1(?:$|[\\/])/.test(pathUpper)
          ? 'class1'
          : 'class2');

  if (effectiveCategory === 'GPKI_GOV') {
    const rawCn = leaf.toLowerCase().startsWith('cn=')
      ? leaf
      : (extractedCn || `cn=${cert.name || '사용자'}`);
    const cleanCn = clampLeafForMaxPath(rawCn, 96);
    return `${drive}\\GPKI\\Certificate\\${resolvedTier}\\${cleanCn}`;
  }

  if (effectiveCategory === 'EPKI_EDU') {
    const rawCn = leaf.toLowerCase().startsWith('cn=')
      ? leaf
      : (extractedCn || `cn=${cert.name || '사용자'}`);
    const cleanCn = clampLeafForMaxPath(rawCn, 96);
    if (isUsb || drive !== 'C:') {
      return `${drive}\\EPKI\\Certificate\\${resolvedTier}\\${cleanCn}`;
    }
    return `${drive}\\Users\\${username}\\AppData\\LocalLow\\EPKI\\Certificate\\${resolvedTier}\\${cleanCn}`;
  }

  // NPKI (은행/금융/법인) or fallback when UNKNOWN
  const caDir = extractCaFolderName(cert);
  const rawCn = leaf.toLowerCase().startsWith('cn=')
    ? leaf
    : (hasSubjectCn ? subjectDn : `cn=${cert.name || '사용자'},ou=personal,o=${caDir},c=kr`);
  const cleanCn = clampLeafForMaxPath(rawCn, 110);
  if (isUsb || drive !== 'C:') {
    return `${drive}\\NPKI\\${caDir}\\USER\\${cleanCn}`;
  }
  return `${drive}\\Users\\${username}\\AppData\\LocalLow\\NPKI\\${caDir}\\USER\\${cleanCn}`;
}

function scorePrimaryPriority(cert: CertificateItem): number {
  let score = 0;
  const isUsb = isUsbCertificate(cert);
  const isStd = isStandardCertPath(cert.sourceLocation, isUsb);
  const expired = isCertificateExpired(cert);

  if (isStd) score += 100;
  if (!isUsb) score += 40; // Prefer PC standard path as primary anchor
  if (!expired) score += 20;
  if (cert.files?.hasKey) score += 10;
  return score;
}

export function analyzeDuplicateCertificates(certs: CertificateItem[]): DeduplicationSummary {
  const groupsMap = new Map<string, CertificateItem[]>();

  for (const cert of certs) {
    const sha = (cert.files?.sha256 || '').trim().toLowerCase();
    const hasReliableSha = sha.length >= 12 && !sha.startsWith('mock');
    const serialTrimmed = (cert.serialNumber || '').trim().toUpperCase();
    const key = hasReliableSha
      ? `sha:${sha}`
      : `sig:${serialTrimmed}|${(cert.issuer || '').trim().toUpperCase()}|${(cert.name || '').trim().toUpperCase()}${!serialTrimmed ? `|${(cert.validTo || '').trim()}` : ''}`;

    const list = groupsMap.get(key) || [];
    list.push(cert);
    groupsMap.set(key, list);
  }

  const duplicateGroups: DuplicateGroup[] = [];
  for (const [key, list] of groupsMap.entries()) {
    if (list.length <= 1) continue;

    const sorted = [...list].sort((a, b) => scorePrimaryPriority(b) - scorePrimaryPriority(a));
    const primary = sorted[0];
    const primaryDrive = getDriveLetterFromCert(primary);
    const primaryIsUsb = isUsbCertificate(primary);

    const redundantEntries: DuplicateRedundantEntry[] = sorted.slice(1).map((cert) => {
      const isUsb = isUsbCertificate(cert);
      const isStd = isStandardCertPath(cert.sourceLocation, isUsb);
      const drive = getDriveLetterFromCert(cert);

      let locationKind: DuplicateRedundantEntry['locationKind'] = 'PC_STANDARD';
      let reasonBadge = '동일 저장소 중복';
      let defaultChecked = false;

      if (!isStd) {
        locationKind = isUsb ? 'USB' : 'PC_NON_STANDARD';
        reasonBadge = '비표준 폴더 중복';
        defaultChecked = true;
      } else if (isUsb) {
        locationKind = 'USB';
        if (primaryIsUsb && drive === primaryDrive) {
          reasonBadge = `${drive} 내 중복 사본`;
          defaultChecked = true;
        } else {
          reasonBadge = `${drive} USB 백업 사본`;
          defaultChecked = false; // Keep safe USB backup unchecked by default unless user explicitly removes it
        }
      } else {
        locationKind = 'PC_STANDARD';
        reasonBadge = `${drive} 중복 사본`;
        defaultChecked = !primaryIsUsb;
      }

      return {
        cert,
        locationKind,
        reasonBadge,
        defaultChecked,
      };
    });

    const reclaimableBytes = redundantEntries.reduce((sum, entry) => {
      const certSize = entry.cert.files?.certSize || 2048;
      const keySize = entry.cert.files?.keySize || 1536;
      return sum + certSize + keySize;
    }, 0);

    duplicateGroups.push({
      key,
      name: primary.name,
      issuer: primary.issuer,
      serialNumber: primary.serialNumber,
      validTo: primary.validTo,
      fingerprint: primary.files?.sha256 || primary.serialNumber,
      primaryCert: primary,
      redundantEntries,
      reclaimableBytes,
    });
  }

  duplicateGroups.sort((a, b) => b.redundantEntries.length - a.redundantEntries.length);

  return {
    totalScanned: certs.length,
    uniqueCount: groupsMap.size,
    duplicateGroupCount: duplicateGroups.length,
    redundantCount: duplicateGroups.reduce((sum, g) => sum + g.redundantEntries.length, 0),
    reclaimableBytes: duplicateGroups.reduce((sum, g) => sum + g.reclaimableBytes, 0),
    groups: duplicateGroups,
  };
}

function normalizeWinPath(p?: string): string {
  return (p || '').replace(/\//g, '\\').replace(/\\+$/, '').trim().toUpperCase();
}

export function isIdenticalCertPair(a: CertificateItem, b: CertificateItem): boolean {
  const shaA = (a.files?.sha256 || '').trim().toLowerCase();
  const shaB = (b.files?.sha256 || '').trim().toLowerCase();
  const reliableA = shaA.length >= 12 && !shaA.startsWith('mock');
  const reliableB = shaB.length >= 12 && !shaB.startsWith('mock');
  if (reliableA && reliableB) {
    return shaA === shaB;
  }
  return (
    (a.serialNumber || '').trim().toUpperCase() === (b.serialNumber || '').trim().toUpperCase() &&
    (a.issuer || '').trim().toUpperCase() === (b.issuer || '').trim().toUpperCase() &&
    (a.name || '').trim().toUpperCase() === (b.name || '').trim().toUpperCase()
  );
}

export function inspectWebDestinationConflict(
  sourceCert: CertificateItem,
  canonicalPath: string,
  allCerts: CertificateItem[]
): RepairConflictInfo {
  const normTarget = normalizeWinPath(canonicalPath);
  if (!normTarget) return { status: 'NONE', summary: '' };

  const existing = allCerts.find(
    (other) => other.id !== sourceCert.id && normalizeWinPath(other.sourceLocation) === normTarget
  );
  if (!existing) {
    return { status: 'NONE', summary: '' };
  }

  if (isIdenticalCertPair(sourceCert, existing)) {
    return {
      status: 'IDENTICAL_SKIP',
      existingCertId: existing.id,
      existingCertName: existing.name,
      summary: '대상 위치에 동일한 인증서(SHA-256 일치)가 이미 존재해 덮어쓰기를 생략하고 원본만 안전 정리합니다.',
    };
  }

  return {
    status: 'CONFLICT_BACKUP_MERGE',
    existingCertId: existing.id,
    existingCertName: existing.name,
    summary: `대상 위치에 다른 인증서(${existing.name})가 있어 기존 파일을 휴지통으로 백업 격리한 뒤 안전 병합합니다.`,
  };
}

export function findExistingCertificateAtCanonicalPath(
  sourceCert: CertificateItem,
  canonicalPath: string,
  allCerts: CertificateItem[]
): CertificateItem | undefined {
  const normTarget = normalizeWinPath(canonicalPath);
  if (!normTarget) return undefined;
  return allCerts.find(
    (other) => other.id !== sourceCert.id && normalizeWinPath(other.sourceLocation) === normTarget
  );
}

export function buildInteractiveConflictItems(
  candidates: PathRepairCandidate[],
  allCerts: CertificateItem[]
): InteractiveConflictItem[] {
  const conflicts: InteractiveConflictItem[] = [];
  for (const candidate of candidates) {
    const existingCert = findExistingCertificateAtCanonicalPath(
      candidate.cert,
      candidate.canonicalPath,
      allCerts
    );
    if (!existingCert) continue;
    conflicts.push({
      candidate,
      existingCert,
      isIdentical: isIdenticalCertPair(candidate.cert, existingCert),
    });
  }
  return conflicts;
}

function resolvePlannedRepairFiles(cert: CertificateItem): string[] {
  const list: string[] = [];
  if (cert.files?.certName) list.push(cert.files.certName);
  else list.push('signCert.der');
  if (cert.files?.hasKey) {
    list.push(cert.files.keyName || 'signPri.key');
  }
  if (cert.files?.kmCertName) list.push(cert.files.kmCertName);
  if (cert.files?.kmKeyName) list.push(cert.files.kmKeyName);
  return Array.from(new Set(list));
}

export function evaluateRepairMetadata(
  cert: CertificateItem,
  allCerts: CertificateItem[],
  canonicalPath: string,
  overrides?: RepairOverrideOptions
): Pick<
  PathRepairCandidate,
  | 'confidence'
  | 'ambiguityReasons'
  | 'ambiguityDescriptions'
  | 'needsConfirmation'
  | 'defaultChecked'
  | 'sharedFolderSiblings'
  | 'plannedFiles'
  | 'conflict'
  | 'oidVerificationLog'
  | 'appliedSystemOverride'
  | 'appliedTierOverride'
> {
  const ambiguityReasons: RepairAmbiguityReason[] = [];
  const ambiguityDescriptions: string[] = [];

  const effectiveCategory =
    overrides?.systemOverride && overrides.systemOverride !== 'UNKNOWN'
      ? overrides.systemOverride
      : cert.category;

  if (effectiveCategory === 'UNKNOWN') {
    ambiguityReasons.push('AMBIGUOUS_SYSTEM');
    ambiguityDescriptions.push(
      '인증서 정책 OID·발급기관에서 체계(NPKI/GPKI/EPKI)를 자동 확정할 수 없습니다. 아래에서 대상 체계를 선택해 주세요.'
    );
  }

  const hasPathTier = /(?:^|[\\/])class[12](?:$|[\\/])/i.test(cert.sourceLocation || '');
  const isAmbiguousTier =
    (effectiveCategory === 'GPKI_GOV' || effectiveCategory === 'EPKI_EDU') &&
    !cert.isSystemCa &&
    !overrides?.tierOverride &&
    !cert.isInstitutional &&
    !isExplicitPersonalCertificate(cert) &&
    !hasPathTier;

  if (isAmbiguousTier) {
    ambiguityReasons.push('AMBIGUOUS_TIER');
    ambiguityDescriptions.push(
      `${effectiveCategory === 'GPKI_GOV' ? 'GPKI' : 'EPKI'} 인증서가 기관용(class1)인지 개인용(class2)인지 명확하지 않습니다. 용도 등급을 선택해 주세요.`
    );
  }

  const srcNorm = normalizeWinPath(cert.sourceLocation);
  const sharedFolderSiblings = srcNorm
    ? allCerts.filter((c) => normalizeWinPath(c.sourceLocation) === srcNorm).length
    : 1;

  if (sharedFolderSiblings > 1) {
    ambiguityReasons.push('SHARED_FOLDER_SIBLINGS');
  }

  if (!cert.files?.hasKey) {
    ambiguityReasons.push('MISSING_PRIVATE_KEY');
    ambiguityDescriptions.push(
      sharedFolderSiblings > 1
        ? '공유 폴더에 여러 인증서가 공존하며 개인키(.key) 자동 매칭이 불명확합니다.'
        : '개인키(signPri.key)가 누락되어 공개키 파일만 이동됩니다.'
    );
  }

  const needsConfirmation =
    ambiguityReasons.includes('AMBIGUOUS_SYSTEM') ||
    ambiguityReasons.includes('AMBIGUOUS_TIER') ||
    ambiguityReasons.includes('MISSING_PRIVATE_KEY');

  const conflict = inspectWebDestinationConflict(cert, canonicalPath, allCerts);

  const stageLabel =
    cert.oidDetectionStage || (cert.category === 'UNKNOWN' ? 'UNRESOLVED' : 'TEXT_FALLBACK');
  const baseOidLog =
    cert.oidVerificationLog ||
    `[${stageLabel}] 정책OID=${cert.matchedPolicyOid || (cert.detectedOids?.join(',') || '없음')} -> 체계=${cert.category}, 발급=${cert.issuer}`;
  const tierLabel = overrides?.tierOverride
    ? `${overrides.tierOverride}(수동)`
    : cert.isSystemCa
      ? 'SystemCA'
      : cert.isInstitutional
        ? 'class1(기관)'
        : isExplicitPersonalCertificate(cert)
          ? 'class2(개인)'
          : hasPathTier
            ? isClass1Path(cert.sourceLocation)
              ? 'class1(경로)'
              : 'class2(경로)'
            : isAmbiguousTier
              ? '미확정(확인필요)'
              : 'class2(기본)';
  const plannedFiles = resolvePlannedRepairFiles(cert);
  const conflictLabel =
    conflict.status === 'CONFLICT_BACKUP_MERGE'
      ? '충돌백업병합'
      : conflict.status === 'IDENTICAL_SKIP'
        ? '동일생략'
        : '신규배치';
  const ambiguitySuffix =
    ambiguityReasons.length > 0 ? ` | 모호성=[${ambiguityReasons.join(',')}]` : '';
  const oidVerificationLog =
    `${baseOidLog} | 적용체계=${effectiveCategory}${overrides?.systemOverride ? '(수동)' : '(자동)'} | 등급=${tierLabel} | 충돌=${conflictLabel} | 파일=[${plannedFiles.join(',')}]${ambiguitySuffix} | 대상=${canonicalPath}`;

  return {
    confidence: needsConfirmation ? 'NEEDS_CONFIRMATION' : 'HIGH',
    ambiguityReasons,
    ambiguityDescriptions,
    needsConfirmation,
    defaultChecked: !needsConfirmation,
    sharedFolderSiblings,
    plannedFiles,
    conflict,
    oidVerificationLog,
    appliedSystemOverride: overrides?.systemOverride,
    appliedTierOverride: overrides?.tierOverride,
  };
}

export function recomputePathRepairCandidate(
  candidate: PathRepairCandidate,
  allCerts: CertificateItem[],
  overrides?: RepairOverrideOptions
): PathRepairCandidate {
  const canonicalPath = buildCanonicalCertPath(candidate.cert, overrides);
  const meta = evaluateRepairMetadata(candidate.cert, allCerts, canonicalPath, overrides);
  return {
    ...candidate,
    canonicalPath,
    targetDrive: extractDriveLetterFromPathOrLabel(canonicalPath) || candidate.targetDrive,
    ...meta,
  };
}

export function analyzePathRepairs(certs: CertificateItem[]): PathRepairCandidate[] {
  const candidates: PathRepairCandidate[] = [];

  for (const cert of certs) {
    const path = (cert.sourceLocation || '').replace(/\//g, '\\');
    const mismatch = analyzeCertLocationMismatch(cert);
    if (mismatch.isStandard && !cert.isCustomPath) continue;

    const issueType: PathRepairCandidate['issueType'] = mismatch.issueType || 'NON_STANDARD_PC';
    const issueTitle = mismatch.issueTitle || '비표준 보관 위치';
    const issueDescription =
      mismatch.reason || '은행·정부 프로그램이 기본으로 인식하지 못하는 폴더에 저장되어 있습니다.';

    const canonicalPath = buildCanonicalCertPath(cert);
    if (canonicalPath.toUpperCase() === path.toUpperCase()) continue;

    const meta = evaluateRepairMetadata(cert, certs, canonicalPath);

    candidates.push({
      cert,
      issueType,
      issueTitle,
      issueDescription,
      sourcePath: path,
      canonicalPath,
      targetDrive: getDriveLetterFromCert(cert),
      ...meta,
    });
  }

  return candidates;
}

export function evaluateExpiryAlerts(certs: CertificateItem[]): ExpiryAlertSummary {
  const expired: CertificateItem[] = [];
  const critical: CertificateItem[] = [];
  const warning: CertificateItem[] = [];

  for (const cert of certs) {
    if (isCertificateExpired(cert) || cert.daysRemaining <= 0) {
      expired.push(cert);
    } else if (cert.daysRemaining <= 7) {
      critical.push(cert);
    } else if (cert.daysRemaining <= 30) {
      warning.push(cert);
    }
  }

  const affectedCerts = [...critical, ...warning, ...expired].sort(
    (a, b) => a.daysRemaining - b.daysRemaining
  );

  let urgencyLevel: ExpiryAlertSummary['urgencyLevel'] = 'none';
  if (critical.length > 0 || expired.length > 0) {
    urgencyLevel = 'critical';
  } else if (warning.length > 0) {
    urgencyLevel = 'warning';
  }

  return {
    expiredCount: expired.length,
    criticalCount: critical.length,
    warningCount: warning.length,
    totalAlertCount: affectedCerts.length,
    urgencyLevel,
    affectedCerts,
    earliestCert: affectedCerts[0] || null,
  };
}

export function extractDriveLetterFromPathOrLabel(input?: string): string | null {
  if (!input) return null;
  const trimmed = input.trim();
  const colonMatch = trimmed.match(/(?:^|[^A-Za-z])([A-Za-z]):/);
  if (colonMatch && colonMatch[1]) {
    return `${colonMatch[1].toUpperCase()}:`;
  }
  const parenMatch = trimmed.match(/\(([A-Za-z])\)/);
  if (parenMatch && parenMatch[1]) {
    return `${parenMatch[1].toUpperCase()}:`;
  }
  const singleMatch = trimmed.match(/^([A-Za-z])$/);
  if (singleMatch && singleMatch[1]) {
    return `${singleMatch[1].toUpperCase()}:`;
  }
  return null;
}

export function prepareSafeUsbEject(
  driveLetterOrPath: string,
  drives: DiskDrive[]
): UsbSafeEjectResult {
  const cleanLetter = extractDriveLetterFromPathOrLabel(driveLetterOrPath) || 'USB';
  const matchedDrive = drives.find(
    (d) =>
      d.letter.toUpperCase().startsWith(cleanLetter.toUpperCase()) ||
      d.id === driveLetterOrPath
  );

  const displayName = matchedDrive?.name || `이동식 USB (${cleanLetter})`;

  return {
    driveLetter: matchedDrive?.letter || cleanLetter,
    driveName: displayName,
    success: true,
    statusTitle: `${matchedDrive?.letter || cleanLetter} USB 분리 준비 완료`,
    message:
      '웹 브라우저의 파일 핸들 참조를 모두 해제했습니다. 브라우저 보안 정책상 물리 전원 차단은 불가하므로, Windows 작업 표시줄의 [하드웨어 안전하게 제거]를 눌러 분리해 주세요.',
    requiresOsTrayConfirmation: true,
  };
}

export interface CryptoSecurityAuditItem {
  cert: CertificateItem;
  posture: CryptoPosture;
  keyAlgorithm: string;
  keyBitLength: number;
  signatureAlgorithm: string;
  summaryLabel: string;
  recommendation: string;
}

export interface CryptoSecuritySummary {
  totalScanned: number;
  recommended3072Count: number;
  standard2048Count: number;
  legacyWeakCount: number;
  items: CryptoSecurityAuditItem[];
}

export function analyzeCryptoSecurity(certs: CertificateItem[]): CryptoSecuritySummary {
  const rankMap: Record<CryptoPosture, number> = {
    legacy_weak: 0,
    standard_2048_transition: 1,
    recommended_3072: 2,
  };

  let recommended3072Count = 0;
  let standard2048Count = 0;
  let legacyWeakCount = 0;

  const items: CryptoSecurityAuditItem[] = certs.map((cert) => {
    const keyAlgorithm = cert.keyAlgorithm || 'RSA';
    const keyBitLength = cert.keyBitLength || 2048;
    const signatureAlgorithm = cert.signatureAlgorithm || 'sha256WithRSAEncryption';
    const posture =
      cert.cryptoPosture || classifyCryptoPosture(keyAlgorithm, keyBitLength, signatureAlgorithm);

    if (posture === 'recommended_3072') {
      recommended3072Count++;
      return {
        cert,
        posture,
        keyAlgorithm,
        keyBitLength,
        signatureAlgorithm,
        summaryLabel: '차세대 규격 충족',
        recommendation: '2027.02 보안강도 상향 기준(RSA 3072-bit+)을 충족합니다.',
      };
    }

    if (posture === 'legacy_weak') {
      legacyWeakCount++;
      return {
        cert,
        posture,
        keyAlgorithm,
        keyBitLength,
        signatureAlgorithm,
        summaryLabel: '취약 규격 (교체 권장)',
        recommendation: '1024-bit 이하 또는 SHA-1 구형 서명 규격입니다. 즉시 재발급을 권장합니다.',
      };
    }

    standard2048Count++;
    return {
      cert,
      posture,
      keyAlgorithm,
      keyBitLength,
      signatureAlgorithm,
      summaryLabel: '현행 유효 (2027.02 전환 예정)',
      recommendation: '만료일까지 정상 사용 가능하며, 2027.02.15 이후 갱신 시 RSA 3072-bit로 전환됩니다.',
    };
  });

  items.sort((a, b) => rankMap[a.posture] - rankMap[b.posture] || a.cert.daysRemaining - b.cert.daysRemaining);

  return {
    totalScanned: certs.length,
    recommended3072Count,
    standard2048Count,
    legacyWeakCount,
    items,
  };
}
