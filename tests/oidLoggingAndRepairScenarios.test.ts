import test from 'node:test';
import assert from 'node:assert/strict';
import type { CertificateItem } from '../src/types.ts';
import {
  clearAllActivityLogs,
  formatActivityLogsText,
  getStoredActivityLogs,
  logActivity,
} from '../src/utils/activityLogger.ts';
import {
  beginEngineSession,
  buildEngineDebugTelemetryExportPayload,
  createRepairTraceId,
  getEngineDebugEnabled,
  getEngineDebugSession,
  recordOidVerificationLog,
  resetEngineDebugSession,
  setEngineDebugEnabled,
} from '../src/utils/engineDebug.ts';
import {
  analyzePathRepairs,
  recomputePathRepairCandidate,
} from '../src/utils/certDiagnostics.ts';
import type { TransferPlan } from '../src/utils/unifiedTransferEngine.ts';

function withMockedLocalStorage<T>(fn: (store: Map<string, string>) => T): T {
  const store = new Map<string, string>();
  const mockStorage: Storage = {
    get length() {
      return store.size;
    },
    clear() {
      store.clear();
    },
    getItem(key: string) {
      return store.has(key) ? store.get(key)! : null;
    },
    key(index: number) {
      return Array.from(store.keys())[index] ?? null;
    },
    removeItem(key: string) {
      store.delete(key);
    },
    setItem(key: string, value: string) {
      store.set(key, String(value));
    },
  };

  const prevDescriptor = Object.getOwnPropertyDescriptor(globalThis, 'localStorage');
  Object.defineProperty(globalThis, 'localStorage', {
    value: mockStorage,
    configurable: true,
    writable: true,
  });

  try {
    return fn(store);
  } finally {
    if (prevDescriptor) {
      Object.defineProperty(globalThis, 'localStorage', prevDescriptor);
    } else {
      delete (globalThis as Record<string, unknown>).localStorage;
    }
  }
}

function makeScenarioCert(overrides: Partial<CertificateItem> = {}): CertificateItem {
  return {
    id: overrides.id ?? 'scn-cert-1',
    name: overrides.name ?? '홍길동',
    subjectDn: overrides.subjectDn ?? 'cn=홍길동(Hong)0001,ou=personal4IB,o=yessign,c=kr',
    category: overrides.category ?? 'NPKI_BANK',
    issuer: overrides.issuer ?? '금융결제원 (yessign)',
    policy: overrides.policy ?? '은행/신용카드/보험용 (개인)',
    serialNumber: overrides.serialNumber ?? 'AA BB CC DD',
    validFrom: overrides.validFrom ?? '2025-01-01',
    validTo: overrides.validTo ?? '2027-01-01',
    status: overrides.status ?? 'valid',
    daysRemaining: overrides.daysRemaining ?? 365,
    sourceLocation:
      overrides.sourceLocation ?? 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동',
    sourceDrive: overrides.sourceDrive ?? 'C: (로컬 디스크)',
    files: overrides.files ?? {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      certSize: 2048,
      keySize: 1536,
      sha256: '1111111111111111111111111111111111111111111111111111111111111111',
    },
    ...overrides,
  };
}

test('Scenario S1: 감사 로그(.log) 직렬화 포맷(repairEvidence + deletionEvidence) 무결성 검증', () => {
  withMockedLocalStorage(() => {
    clearAllActivityLogs();
    const traceId = 'rep-s1-test01';

    const repairLog = logActivity({
      category: 'RESTORE',
      level: 'SUCCESS',
      action: '비표준 폴더 1건 정위치 복구 완료 (충돌 백업 병합 1건)',
      details: `[Trace=${traceId}] 홍길동: 비표준 ➔ 표준`,
      source: 'C:\\Users\\Admin\\Desktop\\백업\\cn=홍길동',
      target: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동',
      count: 1,
      repairEvidence: [
        {
          traceId,
          certId: 'scn-s1',
          certName: '홍길동',
          subjectDn: 'cn=홍길동(Hong)0001,ou=personal4IB,o=yessign,c=kr',
          issuer: '금융결제원 (yessign)',
          category: 'NPKI_BANK',
          issueType: 'BACKUP_TEMP',
          oidDetectionStage: 'OID_EXACT',
          matchedPolicyOid: '1.2.410.200005.1.1.1',
          detectedOids: ['1.2.410.200005.1.1.1', '1.2.840.113549.1.1.11'],
          oidVerificationLog: '[OID_EXACT] 정책OID=1.2.410.200005.1.1.1 -> 체계=NPKI_BANK',
          sourcePath: 'C:\\Users\\Admin\\Desktop\\백업\\cn=홍길동',
          canonicalPath: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동',
          conflictStatus: 'CONFLICT_BACKUP_MERGE',
          plannedFiles: ['signCert.der', 'signPri.key'],
          sha256: 'deadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeef',
          quarantinedSource: true,
          appliedSystemOverride: 'NPKI_BANK',
          appliedTierOverride: 'class2',
        },
      ],
    });

    const delLog = logActivity({
      category: 'DELETE',
      level: 'WARN',
      action: '휴지통 영구 비우기',
      details: '보안 파기 1건',
      deletionEvidence: [
        {
          certId: 'del-s1',
          name: '만료인증서',
          subjectDn: 'cn=만료인증서,o=yessign,c=kr',
          issuer: '금융결제원 (yessign)',
          serialNumber: '00 11 22 33',
          sourceLocation: 'C:\\Temp\\Expired',
          fileList: ['signCert.der', 'signPri.key'],
          sha256: 'cafebabecafebabecafebabecafebabecafebabecafebabecafebabecafebabe',
          deletedAt: '2026-12-17 02:10:00',
          permanentMethod: '휴지통 영구 파기',
        },
      ],
    });

    const text = formatActivityLogsText([repairLog, delLog], new Date('2026-12-17T02:10:00Z'));

    assert.match(text, /총 기록 건수: 2건/);
    assert.match(text, /\[🛠️ OID 판별 및 비표준 경로 복구 증적 \(1건\)\]/);
    assert.match(text, /\[rep-s1-test01\] 인증서명: 홍길동/);
    assert.match(text, /OID 판별 단계: OID_EXACT \(정책OID: 1\.2\.410\.200005\.1\.1\.1\)/);
    assert.match(text, /추출OID: \[1\.2\.410\.200005\.1\.1\.1, 1\.2\.840\.113549\.1\.1\.11\]/);
    assert.match(text, /충돌 처리: CONFLICT_BACKUP_MERGE \| 원본 격리: 휴지통 이동/);
    assert.match(text, /사용자 수동 지정: 체계=NPKI_BANK, 등급=class2/);
    assert.match(text, /deadbeefdeadbeef/);
    assert.match(text, /\[🛡️ 보안 영구 삭제 증적 기록 \(1건\)\]/);
    assert.match(text, /cafebabecafebabe/);
    assert.match(text, /--- \[END OF LOG\] ---/);
  });
});

test('Scenario S2: 콘솔 로그 출력 레벨 분기(engineDebug ON/OFF, warn/info, emitConsole=false 억제)', () => {
  withMockedLocalStorage(() => {
    resetEngineDebugSession();
    const infoLogs: string[] = [];
    const warnLogs: string[] = [];
    const origInfo = console.info;
    const origWarn = console.warn;

    console.info = (...args: unknown[]) => infoLogs.push(args.map(String).join(' '));
    console.warn = (...args: unknown[]) => warnLogs.push(args.map(String).join(' '));

    try {
      // 1. engineDebug=false 상태: DIAGNOSE는 콘솔 억제, REPAIR_SUCCESS는 info 출력, RISK_PENDING은 warn 출력
      setEngineDebugEnabled(false);
      assert.equal(getEngineDebugEnabled(), false);

      recordOidVerificationLog({
        traceId: 'tr-silent-diag',
        actionType: 'DIAGNOSE',
        certName: '무음진단',
        category: 'NPKI_BANK',
        summary: 'diag-hidden',
      });
      assert.equal(infoLogs.length, 0);

      recordOidVerificationLog({
        traceId: 'tr-always-info',
        actionType: 'REPAIR_SUCCESS',
        certName: '성공복구',
        category: 'NPKI_BANK',
        summary: 'repair-shown',
      });
      assert.equal(infoLogs.length, 1);
      assert.match(infoLogs[0], /\[KCert\.OID\]\[tr-always-info\]\[REPAIR_SUCCESS\]/);

      recordOidVerificationLog({
        traceId: 'tr-always-warn',
        actionType: 'RISK_PENDING',
        certName: '위험확인대기',
        category: 'GPKI_GOV',
        summary: 'risk-warn-shown',
      });
      assert.equal(warnLogs.length, 1);
      assert.match(warnLogs[0], /\[KCert\.OID\]\[tr-always-warn\]\[RISK_PENDING\]/);

      // 2. engineDebug=true 상태: DIAGNOSE도 콘솔 info로 노출
      setEngineDebugEnabled(true);
      recordOidVerificationLog({
        traceId: 'tr-verbose-diag',
        actionType: 'DIAGNOSE',
        certName: '디버그진단',
        category: 'EPKI_EDU',
        summary: 'diag-visible',
      });
      assert.equal(infoLogs.length, 2);
      assert.match(infoLogs[1], /\[tr-verbose-diag\]\[DIAGNOSE\]/);

      // 3. emitConsole=false 명시 시 강제 억제
      recordOidVerificationLog({
        traceId: 'tr-muted',
        actionType: 'GATE_BLOCKED',
        certName: '억제테스트',
        category: 'UNKNOWN',
        summary: 'muted',
        emitConsole: false,
      });
      assert.equal(warnLogs.length, 1);
    } finally {
      console.info = origInfo;
      console.warn = origWarn;
    }
  });
});

test('Scenario S3: OID 추적 버퍼 상한(MAX=40) FIFO 유지 및 전송 세션 전후 보존·초기화 검증', () => {
  resetEngineDebugSession();

  for (let i = 1; i <= 45; i++) {
    recordOidVerificationLog({
      traceId: `tr-seq-${i}`,
      actionType: 'OID_PARSE',
      certName: `인증서-${i}`,
      category: 'NPKI_BANK',
      summary: `entry-${i}`,
      emitConsole: false,
    });
  }

  let snap = getEngineDebugSession();
  assert.equal(snap.oidVerificationLogs.length, 40);
  assert.equal(snap.oidVerificationLogs[0].traceId, 'tr-seq-45');
  assert.equal(snap.oidVerificationLogs[39].traceId, 'tr-seq-6');

  // beginEngineSession 시작 후에도 기존 OID 추적 로그가 유실되지 않고 보존되어야 함
  const dummyPlan: TransferPlan = {
    planId: 'plan-s3',
    createdAtIso: new Date().toISOString(),
    direction: 'PC_TO_USB',
    targetDriveLetter: 'E:',
    targetDriveName: 'USB Drive',
    isTargetRemovable: true,
    targetUsername: 'Admin',
    targetDisplayRoot: 'E:\\',
    conflictStrategy: 'archive_old',
    includeManifest: false,
    items: [],
    executableItems: [],
    skippedItems: [],
    conflictItems: [],
    summary: {
      totalRequested: 0,
      executableCount: 0,
      copyNewCount: 0,
      overwriteCount: 0,
      archiveCount: 0,
      conflictCount: 0,
      skippedCount: 0,
      skippedSelfCopyCount: 0,
      skippedConflictCount: 0,
      skippedBatchDuplicateCount: 0,
      estimatedFileCount: 0,
      hasDuplicates: false,
      hasExecutableItems: false,
      isAllSelfCopy: false,
      previewSummaryText: '',
    },
  };
  beginEngineSession(dummyPlan, 'MEMORY_SYNC');
  snap = getEngineDebugSession();
  assert.equal(snap.planId, 'plan-s3');
  assert.equal(snap.oidVerificationLogs.length, 40);
  assert.equal(snap.oidVerificationLogs[0].traceId, 'tr-seq-45');

  // resetEngineDebugSession 호출 시 0건으로 초기화
  resetEngineDebugSession();
  snap = getEngineDebugSession();
  assert.equal(snap.oidVerificationLogs.length, 0);
  assert.equal(snap.status, 'IDLE');
});

test('Scenario S4: 엔진 디버그 텔레메트리 JSON 내보내기 스키마 및 불변성 검증', () => {
  resetEngineDebugSession();
  const traceId = createRepairTraceId('rep');

  recordOidVerificationLog({
    traceId,
    actionType: 'OVERRIDE_APPLIED',
    certName: '김오버라이드',
    category: 'EPKI_EDU',
    stage: 'UNRESOLVED',
    matchedOid: undefined,
    detectedOids: ['1.3.6.1.4.1.99999.1'],
    issueType: 'NON_STANDARD_PC',
    sourcePath: 'C:\\Temp\\UnknownCert',
    targetPath: 'C:\\Users\\Admin\\AppData\\LocalLow\\EPKI\\Certificate\\class2\\cn=김오버라이드',
    conflictStatus: 'CONFLICT_BACKUP_MERGE',
    sha256Verified: true,
    plannedFiles: ['signCert.der', 'signPri.key'],
    ambiguityReasons: ['SHARED_FOLDER_SIBLINGS'],
    appliedSystemOverride: 'EPKI_EDU',
    appliedTierOverride: 'class2',
    summary: '수동 오버라이드 적용 완료',
    emitConsole: false,
  });

  const payload = buildEngineDebugTelemetryExportPayload();
  assert.equal(payload.schemaVersion, '1.0');
  assert.equal(payload.oidVerificationLogs.length, 1);

  const rec = payload.oidVerificationLogs[0];
  assert.equal(rec.traceId, traceId);
  assert.equal(rec.actionType, 'OVERRIDE_APPLIED');
  assert.equal(rec.conflictStatus, 'CONFLICT_BACKUP_MERGE');
  assert.equal(rec.sha256Verified, true);
  assert.equal(rec.appliedSystemOverride, 'EPKI_EDU');
  assert.equal(rec.appliedTierOverride, 'class2');
  assert.deepEqual(rec.plannedFiles, ['signCert.der', 'signPri.key']);

  // 반환된 payload 수정이 내부 세션 스냅샷을 오염시키지 않아야 함
  rec.summary = 'MUTATED';
  assert.equal(getEngineDebugSession().oidVerificationLogs[0].summary, '수동 오버라이드 적용 완료');
});

test('Scenario S5: UNKNOWN 체계 + 대상 충돌 환경에서 수동 오버라이드 전후 검증 로그 전이 검증', () => {
  const unknownCert = makeScenarioCert({
    id: 's5-unknown',
    name: '김미분류',
    subjectDn: 'cn=김미분류,o=UnknownOrg,c=kr',
    category: 'UNKNOWN',
    issuer: '미식별 발급기관',
    policy: '미확인 정책',
    isInstitutional: false,
    isExplicitPersonal: false,
    oidDetectionStage: 'UNRESOLVED',
    oidVerificationLog: '[UNRESOLVED] 한국 정책OID 미매칭(추출수=0, 추출OID=[없음])',
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\인증서임시\\cn=김미분류',
    isCustomPath: true,
  });

  const existingTargetCert = makeScenarioCert({
    id: 's5-existing-dst',
    name: '김미분류',
    subjectDn: 'cn=김미분류,o=UnknownOrg,c=kr',
    category: 'NPKI_BANK',
    sourceLocation: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=김미분류',
    files: {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      certSize: 2048,
      keySize: 1536,
      sha256: '9999999999999999999999999999999999999999999999999999999999999999',
    },
  });

  const allCerts = [unknownCert, existingTargetCert];
  const [initialCand] = analyzePathRepairs(allCerts);
  assert.ok(initialCand);
  assert.ok(initialCand.ambiguityReasons.includes('AMBIGUOUS_SYSTEM'));
  assert.match(initialCand.oidVerificationLog, /모호성=\[AMBIGUOUS_SYSTEM\]/);
  assert.equal(initialCand.needsConfirmation, true);

  const overridden = recomputePathRepairCandidate(initialCand, allCerts, {
    systemOverride: 'NPKI_BANK',
  });
  assert.equal(overridden.needsConfirmation, false);
  assert.equal(overridden.conflict.status, 'CONFLICT_BACKUP_MERGE');
  assert.match(overridden.oidVerificationLog, /적용체계=NPKI_BANK\(수동\)/);
  assert.match(overridden.oidVerificationLog, /충돌=충돌백업병합/);
  assert.match(overridden.oidVerificationLog, /파일=\[signCert\.der,signPri\.key\]/);
  assert.doesNotMatch(overridden.oidVerificationLog, /모호성=\[/);
});

test('Scenario S6: 개인키 누락 + GPKI 등급 미확정 복합 모호성 및 IDENTICAL_SKIP 전환 검증', () => {
  const noKeyGpki = makeScenarioCert({
    id: 's6-nokey-gpki',
    name: '이공무원',
    subjectDn: 'cn=이공무원,ou=Ministry,o=Government of Korea,c=kr',
    category: 'GPKI_GOV',
    issuer: '행정전자서명인증센터 (GPKI)',
    policy: '행정전자서명 범용 (공무원)',
    isInstitutional: false,
    isExplicitPersonal: false,
    oidDetectionStage: 'OID_EXACT',
    matchedPolicyOid: '1.2.410.100001.5.1.1',
    sourceLocation: 'C:\\Users\\Admin\\Downloads\\임시보관\\cn=이공무원',
    files: {
      certName: 'signCert.der',
      keyName: '',
      hasKey: false,
      certSize: 2048,
      keySize: 0,
      sha256: '2222222222222222222222222222222222222222222222222222222222222222',
    },
  });

  const sameTargetGpki = makeScenarioCert({
    id: 's6-dst-same',
    name: '이공무원',
    subjectDn: 'cn=이공무원,ou=Ministry,o=Government of Korea,c=kr',
    category: 'GPKI_GOV',
    isExplicitPersonal: true,
    sourceLocation: 'C:\\GPKI\\Certificate\\class2\\cn=이공무원',
    files: {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      certSize: 2048,
      keySize: 1536,
      sha256: '2222222222222222222222222222222222222222222222222222222222222222',
    },
  });

  const allCerts = [noKeyGpki, sameTargetGpki];
  const repairs = analyzePathRepairs(allCerts);
  const cand = repairs.find(r => r.cert.id === 's6-nokey-gpki');
  assert.ok(cand);
  assert.ok(cand.ambiguityReasons.includes('AMBIGUOUS_TIER'));
  assert.ok(cand.ambiguityReasons.includes('MISSING_PRIVATE_KEY'));
  assert.deepEqual(cand.plannedFiles, ['signCert.der']);
  assert.match(cand.oidVerificationLog, /모호성=\[AMBIGUOUS_TIER,MISSING_PRIVATE_KEY\]/);
  assert.match(cand.oidVerificationLog, /파일=\[signCert\.der\]/);

  // class2 지정 시 동일 SHA-256 대상과 매칭되어 동일생략(IDENTICAL_SKIP) 전환 (개인키 누락 경고는 유지)
  const withTier = recomputePathRepairCandidate(cand, allCerts, {
    tierOverride: 'class2',
  });
  assert.equal(withTier.ambiguityReasons.includes('AMBIGUOUS_TIER'), false);
  assert.equal(withTier.ambiguityReasons.includes('MISSING_PRIVATE_KEY'), true);
  assert.equal(withTier.conflict.status, 'IDENTICAL_SKIP');
  assert.match(withTier.oidVerificationLog, /충돌=동일생략/);
  assert.match(withTier.oidVerificationLog, /등급=class2\(수동\)/);
});

test('Scenario S7: 이동식 USB 및 보조 드라이브(D:/E:/F:) 표준 경로 매핑 및 KM 4종 파일 계획 검증', () => {
  const usbEpki = makeScenarioCert({
    id: 's7-usb-epki',
    name: '김교사',
    subjectDn: 'cn=김교사(Kim)0001,ou=EPKI,o=Korea Education,c=kr',
    category: 'EPKI_EDU',
    issuer: '교육부전자서명인증센터 (EPKI)',
    isExplicitPersonal: true,
    isRemovableMedia: true,
    sourceDrive: 'E: (이동식 USB)',
    sourceLocation: 'E:\\백업\\EPKI\\cn=김교사',
    files: {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      kmCertName: 'kmCert.der',
      kmKeyName: 'kmPri.key',
      certSize: 2048,
      keySize: 1536,
      sha256: '3333333333333333333333333333333333333333333333333333333333333333',
    },
  });

  const secondaryGpki = makeScenarioCert({
    id: 's7-d-gpki',
    name: '001조달청001',
    subjectDn: 'cn=001조달청001,ou=GPKI,o=Government of Korea,c=kr',
    category: 'GPKI_GOV',
    issuer: '행정전자서명인증센터 (GPKI)',
    isInstitutional: true,
    sourceDrive: 'D: (데이터 디스크)',
    sourceLocation: 'D:\\Temp\\조달청\\cn=001조달청001',
    isCustomPath: true,
  });

  const usbNpki = makeScenarioCert({
    id: 's7-f-npki',
    name: '박증권',
    subjectDn: 'cn=박증권,ou=personal,o=SignKorea,c=kr',
    category: 'NPKI_BANK',
    issuer: '코스콤 (SignKorea)',
    isExplicitPersonal: true,
    isRemovableMedia: true,
    sourceDrive: 'F: (USB 드라이브)',
    sourceLocation: 'F:\\내문서\\인증서\\cn=박증권',
  });

  const repairs = analyzePathRepairs([usbEpki, secondaryGpki, usbNpki]);
  const byId = new Map(repairs.map(r => [r.cert.id, r]));

  const epkiCand = byId.get('s7-usb-epki');
  assert.ok(epkiCand);
  assert.equal(epkiCand.canonicalPath, 'E:\\EPKI\\Certificate\\class2\\cn=김교사');
  assert.deepEqual(epkiCand.plannedFiles, ['signCert.der', 'signPri.key', 'kmCert.der', 'kmPri.key']);

  const gpkiCand = byId.get('s7-d-gpki');
  assert.ok(gpkiCand);
  assert.equal(gpkiCand.canonicalPath, 'D:\\GPKI\\Certificate\\class1\\cn=001조달청001');

  const npkiCand = byId.get('s7-f-npki');
  assert.ok(npkiCand);
  assert.equal(npkiCand.canonicalPath, 'F:\\NPKI\\SignKorea\\USER\\cn=박증권');
});

test('Scenario S8: 활동 로그 localStorage 손상 복구 및 MAX_LOGS(250건) 상한 보존 검증', () => {
  withMockedLocalStorage((store) => {
    // 1. 손상된 JSON이 저장돼 있어도 예외 없이 초기 시드 로그로 복구해야 함
    store.set('kcert_activity_logs', '{broken-json');
    const recovered = getStoredActivityLogs();
    assert.ok(Array.isArray(recovered) && recovered.length >= 3);

    // 2. 260건 기록 시 250건 상한이 엄격히 유지되고 최신 항목이 맨 앞(index 0)이어야 함
    clearAllActivityLogs();
    for (let i = 1; i <= 260; i++) {
      logActivity({
        category: 'RESTORE',
        level: 'INFO',
        action: `테스트복구-${i}`,
        details: `detail-${i}`,
      });
    }
    const stored = getStoredActivityLogs();
    assert.equal(stored.length, 250);
    assert.equal(stored[0].action, '테스트복구-260');
    assert.equal(stored[249].action, '테스트복구-11');
  });
});
