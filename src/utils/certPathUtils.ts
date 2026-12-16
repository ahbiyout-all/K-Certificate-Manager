export function isStandardCertPath(sourceLocation: string, isRemovableMedia?: boolean): boolean {
  if (!sourceLocation) return true;
  const p = sourceLocation.replace(/\//g, '\\').toUpperCase();

  // 1. 중첩 폴더(복사 오류) 또는 백업/임시 폴더는 명백한 비표준 (세그먼트 경계 기준 검사로 TempUser 등 오탐 방지)
  if (
    /\\(GPKI\\GPKI|NPKI\\NPKI|EPKI\\EPKI)(?:\\|$)/.test(p) ||
    /\\(GPKI|NPKI|EPKI)\\BACKUP(?:\\|$)/.test(p) ||
    /\\(인증서|백업|TEMP)(?:\\|$)/.test(p)
  ) {
    return false;
  }

  // 1-1. AppData\LocalLow\GPKI 경로는 공무원 행정전자서명(GPKI) 정부 공식 표준(C:\GPKI\Certificate\class2)이 아니며
  // 온-나라, 새올 등 실무 행정망에서 사용되지 않는 예외 경로이므로 비표준 처리
  if (/\\APPDATA\\LOCALLOW\\GPKI(?:\\|$)/.test(p)) {
    return false;
  }

  // 2. AppData\LocalLow (금융결제원 NPKI, 교육부 EPKI 최우선 표준)
  if (/\\APPDATA\\LOCALLOW\\(?:NPKI|EPKI)(?:\\|$)/.test(p)) {
    return true;
  }

  // 3. GPKI 표준 (C:\GPKI\Certificate 또는 [USB]:\GPKI\Certificate)
  if (/^([A-Z]|USB):\\GPKI\\CERTIFICATE($|\\)/i.test(p)) {
    return true;
  }

  // 4. EPKI 표준 (C:\EPKI\Certificate 또는 [USB]:\EPKI\Certificate)
  if (/^([A-Z]|USB):\\EPKI\\CERTIFICATE($|\\)/i.test(p)) {
    return true;
  }

  // 5. NPKI 이동식 USB 표준 ([USB]:\NPKI) 또는 비-시스템 드라이브(D:, E: 등) 루트 \NPKI 표준
  const driveMatch = p.match(/^([A-Z]|USB):\\/i);
  const isUsbPrefix = Boolean(driveMatch && driveMatch[1].toUpperCase() === 'USB');
  const isNonSystemDrive = Boolean(driveMatch && driveMatch[1].toUpperCase() !== 'C');
  if ((isRemovableMedia || isNonSystemDrive || isUsbPrefix) && /^([A-Z]|USB):\\NPKI($|\\)/i.test(p)) {
    return true;
  }

  return false;
}

export function isRareLocalLowGpkiPath(sourceLocation: string): boolean {
  if (!sourceLocation) return false;
  const p = sourceLocation.replace(/\//g, '\\').toUpperCase();
  return /\\APPDATA\\LOCALLOW\\GPKI(?:\\|$)/.test(p);
}

export function isNonStandardCertPath(sourceLocation: string, isRemovableMedia?: boolean): boolean {
  return !isStandardCertPath(sourceLocation, isRemovableMedia);
}

export function isClass1Path(sourceLocation?: string): boolean {
  if (!sourceLocation) return false;
  return /(?:^|[\\/])class1(?:$|[\\/])/i.test(sourceLocation.replace(/\//g, '\\'));
}

export function isClass1Certificate(cert?: {
  isClass1?: boolean;
  sourceLocation?: string;
} | null): boolean {
  if (!cert) return false;
  return Boolean(cert.isClass1) || isClass1Path(cert.sourceLocation);
}

export function isInstitutionalOrClass1(cert?: {
  isClass1?: boolean;
  isInstitutional?: boolean;
  isSystemCa?: boolean;
  sourceLocation?: string;
} | null): boolean {
  if (!cert || cert.isSystemCa) return false;
  return isClass1Certificate(cert) || Boolean(cert.isInstitutional);
}

export type CertPathIssueType =
  | 'NESTED_FOLDER'
  | 'LOCALLOW_GPKI'
  | 'BACKUP_TEMP'
  | 'SYSTEM_MISMATCH'
  | 'TIER_MISMATCH'
  | 'NON_STANDARD_PC';

export interface CertLocationMismatchInfo {
  isStandard: boolean;
  issueType?: CertPathIssueType;
  badgeText: string;
  issueTitle: string;
  reason: string;
  actionHint: string;
}

export function isExplicitPersonalCertificate(cert?: {
  isExplicitPersonal?: boolean;
  isInstitutional?: boolean;
  subjectDn?: string;
  policy?: string;
  name?: string;
  category?: string;
} | null): boolean {
  if (!cert || cert.isInstitutional) return false;
  if (cert.isExplicitPersonal) return true;
  const dn = cert.subjectDn || '';
  const policy = cert.policy || '';
  if (/ou=personal(?:4ib)?/i.test(dn) || /개인/.test(policy)) return true;
  if (/cn=[가-힣]{2,6}\([A-Za-z\s\-]*\)/i.test(dn)) return true;
  if (cert.category === 'NPKI_BANK' && !policy.includes('법인') && !policy.includes('기관')) return true;
  return false;
}

export function analyzeCertLocationMismatch(cert?: {
  sourceLocation?: string;
  sourceDrive?: string;
  category?: string;
  isRemovableMedia?: boolean;
  isInstitutional?: boolean;
  isExplicitPersonal?: boolean;
  isSystemCa?: boolean;
  isClass1?: boolean;
  subjectDn?: string;
  policy?: string;
  name?: string;
  isCustomPath?: boolean;
} | null): CertLocationMismatchInfo {
  const rawLoc = cert?.sourceLocation || '';
  if (!rawLoc) {
    return {
      isStandard: !cert?.isCustomPath,
      badgeText: cert?.isCustomPath ? '⚠️ 비표준 위치' : '✅ 정 위치',
      issueTitle: cert?.isCustomPath ? '비표준 보관 위치' : '',
      reason: cert?.isCustomPath
        ? '은행·정부 프로그램이 기본으로 인식하지 못하는 위치입니다. 표준 폴더로 이동하거나 불필요 시 삭제를 권장합니다.'
        : '표준 위치',
      actionHint: cert?.isCustomPath ? '표준 폴더로 이동 또는 삭제' : '',
    };
  }

  const p = rawLoc.replace(/\//g, '\\').replace(/\\+$/, '').toUpperCase();
  const isUsb =
    Boolean(cert?.isRemovableMedia) ||
    /^(?:USB(?::|\\|$)|[E-Z]:)/i.test(p) ||
    /이동식|USB/i.test(cert?.sourceDrive || '');
  const isInst = Boolean(cert?.isInstitutional);
  const isPers = isExplicitPersonalCertificate(cert);
  const tier = isInst ? 'class1' : 'class2';

  // 1. 중첩 폴더
  if (/\\(?:GPKI\\GPKI|NPKI\\NPKI|EPKI\\EPKI)(?:\\|$)/.test(p)) {
    return {
      isStandard: false,
      issueType: 'NESTED_FOLDER',
      badgeText: '⚠️ 중첩 폴더 오류',
      issueTitle: '중첩 폴더 오류 (GPKI\\GPKI / NPKI\\NPKI)',
      reason: '수동 복사 중 폴더가 두 번 겹쳐서 인증서 프로그램이 찾지 못합니다. 표준 폴더로 이동하거나 중복본이면 삭제를 권장합니다.',
      actionHint: '표준 폴더로 이동 또는 삭제',
    };
  }

  // 2. AppData\LocalLow\GPKI 예외 경로
  if (isRareLocalLowGpkiPath(rawLoc)) {
    return {
      isStandard: false,
      issueType: 'LOCALLOW_GPKI',
      badgeText: '⚠️ 실무 미사용 경로 (GPKI 예외)',
      issueTitle: 'GPKI 비권장 위치 (AppData\\LocalLow\\GPKI)',
      reason: `실무 행정망에서 인식되지 않는 예외 경로입니다. 공식 표준인 [C:\\GPKI\\Certificate\\${tier}]로 이동하거나 불필요 시 삭제를 권장합니다.`,
      actionHint: '표준 폴더로 이동 또는 삭제',
    };
  }

  // 3. 백업/임시/바탕화면 등 비표준 경로
  if (
    /\\(?:GPKI|NPKI|EPKI)\\BACKUP(?:\\|$)/.test(p) ||
    /\\(?:인증서|백업|TEMP|TEMPORARY|BACKUP|DOWNLOADS?|DESKTOP|인증서임시백업)(?:\\|$)/.test(p)
  ) {
    return {
      isStandard: false,
      issueType: 'BACKUP_TEMP',
      badgeText: '⚠️ 백업·임시 경로',
      issueTitle: '임시·백업·바탕화면 폴더 보관',
      reason: '임시/백업/바탕화면 폴더에 있어 은행·정부 인증서 창 목록에 나타나지 않을 수 있습니다. 표준 폴더로 이동하거나 삭제를 권장합니다.',
      actionHint: '표준 폴더로 이동 또는 삭제',
    };
  }

  const hasGpkiSeg = /(?:^|\\)GPKI(?:$|\\)/.test(p);
  const hasEpkiSeg = /(?:^|\\)EPKI(?:$|\\)/.test(p);
  const hasNpkiSeg = /(?:^|\\)NPKI(?:$|\\)/.test(p);
  const driveMatch = p.match(/^([A-Z]|USB):\\/);
  const isUsbPrefix = Boolean(driveMatch && driveMatch[1] === 'USB');
  const isNonSystemDrive = Boolean(driveMatch && driveMatch[1] !== 'C');

  // 4. 인증서 체계 vs 저장 폴더 불일치
  if (cert?.category === 'GPKI_GOV') {
    if (hasNpkiSeg || hasEpkiSeg) {
      const wrong = hasNpkiSeg ? 'NPKI' : 'EPKI';
      return {
        isStandard: false,
        issueType: 'SYSTEM_MISMATCH',
        badgeText: `⚠️ 폴더 불일치 (GPKI→${wrong})`,
        issueTitle: `공무원/행정(GPKI) 인증서가 ${wrong} 폴더에 보관됨`,
        reason: `행정전자서명(GPKI) 인증서가 [${wrong}] 폴더에 잘못 저장되어 있습니다. [GPKI\\Certificate\\${tier}] 폴더로 이동하거나 중복·불필요 시 삭제를 권장합니다.`,
        actionHint: '표준 폴더로 이동 또는 삭제',
      };
    }
    if (!/^([A-Z]|USB):\\GPKI\\CERTIFICATE(?:$|\\)/.test(p)) {
      return {
        isStandard: false,
        issueType: 'SYSTEM_MISMATCH',
        badgeText: '⚠️ 비표준 위치 (GPKI)',
        issueTitle: '공무원/행정(GPKI) 비표준 폴더',
        reason: `공무원·기관 GPKI 인증서는 [드라이브:\\GPKI\\Certificate\\${tier}] 구조에 있어야 행정망에서 인식됩니다. 표준 폴더로 이동하거나 삭제를 권장합니다.`,
        actionHint: '표준 폴더로 이동 또는 삭제',
      };
    }
  } else if (cert?.category === 'EPKI_EDU') {
    if (hasNpkiSeg || hasGpkiSeg) {
      const wrong = hasNpkiSeg ? 'NPKI' : 'GPKI';
      return {
        isStandard: false,
        issueType: 'SYSTEM_MISMATCH',
        badgeText: `⚠️ 폴더 불일치 (EPKI→${wrong})`,
        issueTitle: `교육기관(EPKI) 인증서가 ${wrong} 폴더에 보관됨`,
        reason: `교육부 전자서명(EPKI) 인증서가 [${wrong}] 폴더에 잘못 저장되어 있습니다. [EPKI\\Certificate\\${tier}] 폴더로 이동하거나 불필요 시 삭제를 권장합니다.`,
        actionHint: '표준 폴더로 이동 또는 삭제',
      };
    }
    const isEpkiStd =
      /\\APPDATA\\LOCALLOW\\EPKI(?:$|\\)/.test(p) ||
      /^([A-Z]|USB):\\EPKI\\CERTIFICATE(?:$|\\)/.test(p);
    if (!isEpkiStd) {
      return {
        isStandard: false,
        issueType: 'SYSTEM_MISMATCH',
        badgeText: '⚠️ 비표준 위치 (EPKI)',
        issueTitle: '교육부(EPKI) 비표준 폴더',
        reason: '교육부(EPKI) 인증서는 [AppData\\LocalLow\\EPKI\\Certificate] 또는 [USB:\\EPKI\\Certificate]에 있어야 나이스/에듀파인에서 인식됩니다. 표준 폴더로 이동하거나 삭제를 권장합니다.',
        actionHint: '표준 폴더로 이동 또는 삭제',
      };
    }
  } else if (cert?.category === 'NPKI_BANK' || cert?.category === 'NPKI_CORP') {
    if (hasGpkiSeg || hasEpkiSeg) {
      const wrong = hasGpkiSeg ? 'GPKI' : 'EPKI';
      return {
        isStandard: false,
        issueType: 'SYSTEM_MISMATCH',
        badgeText: `⚠️ 폴더 불일치 (NPKI→${wrong})`,
        issueTitle: `공동/금융(NPKI) 인증서가 ${wrong} 폴더에 보관됨`,
        reason: `공동/금융(NPKI) 인증서가 [${wrong}] 폴더에 잘못 저장되어 은행·민원 사이트에서 인식되지 않습니다. [NPKI] 표준 폴더로 이동하거나 삭제를 권장합니다.`,
        actionHint: '표준 폴더로 이동 또는 삭제',
      };
    }
    const isNpkiLocalLow = /\\APPDATA\\LOCALLOW\\NPKI(?:$|\\)/.test(p);
    const isNpkiDriveStd = (isUsb || isNonSystemDrive || isUsbPrefix) && /^([A-Z]|USB):\\NPKI(?:$|\\)/.test(p);
    if (!isNpkiLocalLow && !isNpkiDriveStd) {
      return {
        isStandard: false,
        issueType: 'SYSTEM_MISMATCH',
        badgeText: '⚠️ 비표준 위치 (NPKI)',
        issueTitle: '공동/금융(NPKI) 비표준 폴더',
        reason: isUsb || isNonSystemDrive
          ? '이동식/보조 드라이브의 NPKI 인증서는 [드라이브:\\NPKI\\기관\\USER\\...] 경로에 있어야 인식됩니다. 표준 폴더로 이동하거나 삭제를 권장합니다.'
          : 'PC의 NPKI 공동인증서는 [AppData\\LocalLow\\NPKI] 경로에 있어야 은행·정부 사이트에서 인식됩니다. 표준 폴더로 이동하거나 삭제를 권장합니다.',
        actionHint: '표준 폴더로 이동 또는 삭제',
      };
    }
  } else if (!isStandardCertPath(rawLoc, isUsb)) {
    return {
      isStandard: false,
      issueType: 'NON_STANDARD_PC',
      badgeText: '⚠️ 비표준 위치',
      issueTitle: '비표준 보관 위치',
      reason: '은행·정부 프로그램이 기본으로 인식하지 못하는 폴더에 저장되어 있습니다. 표준 폴더로 이동하거나 불필요 시 삭제를 권장합니다.',
      actionHint: '표준 폴더로 이동 또는 삭제',
    };
  }

  // 5. GPKI / EPKI 기관(class1) vs 공무원·교원 개인(class2) 계층 일치 검사
  if (!cert?.isSystemCa && (cert?.category === 'GPKI_GOV' || cert?.category === 'EPKI_EDU')) {
    const inClass1 = /(?:^|\\)CLASS1(?:$|\\)/.test(p);
    const inClass2 = /(?:^|\\)CLASS2(?:$|\\)/.test(p);
    const sysName = cert.category === 'GPKI_GOV' ? 'GPKI' : 'EPKI';

    if (isInst && !inClass1) {
      const currentTier = inClass2 ? 'class2' : '미분류 폴더';
      return {
        isStandard: false,
        issueType: 'TIER_MISMATCH',
        badgeText: '⚠️ 위치 오류 (class1 권장)',
        issueTitle: `기관 인증서가 ${currentTier}에 저장됨`,
        reason: `기관·전자관인·특수목적용 인증서가 [${currentTier}]에 보관되어 있습니다. [${sysName}\\Certificate\\class1\\...] 폴더로 이동하거나 중복·불필요 시 삭제를 권장합니다.`,
        actionHint: 'class1 표준 폴더로 이동 또는 삭제',
      };
    }

    if (isPers && !isInst && (inClass1 || !inClass2)) {
      const currentTier = inClass1 ? 'class1' : 'class2 미지정 폴더';
      return {
        isStandard: false,
        issueType: 'TIER_MISMATCH',
        badgeText: '⚠️ 위치 오류 (class2 권장)',
        issueTitle: `공무원/개인 인증서가 ${currentTier}에 저장됨`,
        reason: `공무원·교원 개인 인증서는 개인 표준 계층인 [${sysName}\\Certificate\\class2\\...] 폴더에 있어야 정상 인식됩니다. 표준 폴더로 이동하거나 불필요 시 삭제를 권장합니다.`,
        actionHint: 'class2 표준 폴더로 이동 또는 삭제',
      };
    }
  }

  return {
    isStandard: true,
    badgeText: '✅ 정 위치',
    issueTitle: '',
    reason: '표준 위치',
    actionHint: '',
  };
}

export function isNonStandardForCertificate(cert?: Parameters<typeof analyzeCertLocationMismatch>[0]): boolean {
  return !analyzeCertLocationMismatch(cert).isStandard;
}
