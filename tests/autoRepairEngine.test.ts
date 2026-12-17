import test from 'node:test';
import assert from 'node:assert/strict';
import type { CertificateItem } from '../src/types.ts';
import {
  encodeDerOid,
  extractAllDerOids,
  filterSignCertNamesInFolder,
  findCompanionEnvPairInFolder,
  findMatchingKeyInFolder,
  lookupKoreanPolicyOid,
  parseDerBasic,
  verifyCertOidsFromBytes,
} from '../src/utils/certParser.ts';
import {
  analyzeDuplicateCertificates,
  analyzePathRepairs,
  buildCanonicalCertPath,
  inspectWebDestinationConflict,
  recomputePathRepairCandidate,
} from '../src/utils/certDiagnostics.ts';
import {
  analyzeCertLocationMismatch,
} from '../src/utils/certPathUtils.ts';
import {
  buildEngineDebugTelemetryExportPayload,
  createRepairTraceId,
  getEngineDebugSession,
  recordOidVerificationLog,
  resetEngineDebugSession,
} from '../src/utils/engineDebug.ts';
import {
  clearAllActivityLogs,
  getStoredActivityLogs,
  logActivity,
} from '../src/utils/activityLogger.ts';

function encodeDerOidTlv(oid: string): Uint8Array {
  const body = encodeDerOid(oid);
  const tlv = new Uint8Array(2 + body.length);
  tlv[0] = 0x06;
  tlv[1] = body.length;
  tlv.set(body, 2);
  return tlv;
}

function buildSyntheticDerBytes(options: {
  policyOid?: string;
  extraOids?: string[];
  textTokens?: string[];
}): Uint8Array {
  const chunks: Uint8Array[] = [new Uint8Array([0x30, 0x82, 0x01, 0x00])];
  if (options.policyOid) {
    chunks.push(encodeDerOidTlv(options.policyOid));
  }
  for (const oid of options.extraOids ?? []) {
    chunks.push(encodeDerOidTlv(oid));
  }
  const encoder = new TextEncoder();
  for (const token of options.textTokens ?? []) {
    chunks.push(encoder.encode(` ${token} `));
  }
  const totalLen = chunks.reduce((sum, c) => sum + c.length, 0);
  const merged = new Uint8Array(totalLen);
  let offset = 0;
  for (const c of chunks) {
    merged.set(c, offset);
    offset += c.length;
  }
  return merged;
}

function makeCert(overrides: Partial<CertificateItem> = {}): CertificateItem {
  return {
    id: overrides.id ?? 'cert-1',
    name: overrides.name ?? '홍길동',
    subjectDn: overrides.subjectDn ?? 'cn=홍길동(Hong)000001,ou=personal4IB,o=yessign,c=kr',
    category: overrides.category ?? 'NPKI_BANK',
    issuer: overrides.issuer ?? '금융결제원 (yessign)',
    policy: overrides.policy ?? '은행/신용카드/보험용 (개인)',
    serialNumber: overrides.serialNumber ?? '1234 ABCD',
    validFrom: overrides.validFrom ?? '2025-01-01',
    validTo: overrides.validTo ?? '2027-01-01',
    status: overrides.status ?? 'valid',
    daysRemaining: overrides.daysRemaining ?? 300,
    sourceLocation:
      overrides.sourceLocation ?? 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동',
    sourceDrive: overrides.sourceDrive ?? 'C: (로컬 디스크)',
    files: overrides.files ?? {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      certSize: 2048,
      keySize: 1536,
      sha256: 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa',
    },
    ...overrides,
  };
}

function withMockedLocalStorage(fn: () => void): void {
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

  const descriptor = Object.getOwnPropertyDescriptor(globalThis, 'localStorage');
  Object.defineProperty(globalThis, 'localStorage', {
    configurable: true,
    writable: true,
    value: mockStorage,
  });

  try {
    fn();
  } finally {
    if (descriptor) {
      Object.defineProperty(globalThis, 'localStorage', descriptor);
    } else {
      Reflect.deleteProperty(globalThis, 'localStorage');
    }
  }
}

test('ASN.1 OID 인코딩/추출 및 한국 정책 OID 판별 검증 로그 생성', (t) => {
  const gpkiInstDer = buildSyntheticDerBytes({
    policyOid: '1.2.410.100001.2.2.2',
    extraOids: ['1.2.840.113549.1.1.11'],
    textTokens: ['cn=001행정안전부001', 'ou=GPKI'],
  });

  const oids = extractAllDerOids(gpkiInstDer);
  assert.ok(oids.includes('1.2.410.100001.2.2.2'));
  assert.ok(oids.includes('1.2.840.113549.1.1.11'));

  const exact = lookupKoreanPolicyOid('1.2.410.100001.2.2.2');
  assert.equal(exact?.stage, 'OID_EXACT');
  assert.equal(exact?.entry.category, 'GPKI_GOV');
  assert.equal(exact?.entry.isInstitutionalHint, true);

  const parsedInst = parseDerBasic(gpkiInstDer);
  assert.equal(parsedInst.category, 'GPKI_GOV');
  assert.equal(parsedInst.oidDetectionStage, 'OID_EXACT');
  assert.equal(parsedInst.matchedPolicyOid, '1.2.410.100001.2.2.2');
  assert.equal(parsedInst.isInstitutional, true);
  assert.equal(parsedInst.isExplicitPersonal, false);
  assert.match(parsedInst.oidVerificationLog, /\[OID_EXACT\]/);
  assert.match(parsedInst.oidVerificationLog, /1\.2\.410\.100001\.2\.2\.2/);
  t.diagnostic(`GPKI_INST: ${parsedInst.oidVerificationLog}`);

  const gpkiPersonalDer = buildSyntheticDerBytes({
    policyOid: '1.2.410.100001.2.2.1',
    textTokens: ['cn=김공무원(Kim)000001'],
  });
  const parsedPersonal = parseDerBasic(gpkiPersonalDer);
  assert.equal(parsedPersonal.category, 'GPKI_GOV');
  assert.equal(parsedPersonal.oidDetectionStage, 'OID_EXACT');
  assert.equal(parsedPersonal.isInstitutional, false);
  assert.equal(parsedPersonal.isExplicitPersonal, true);
  t.diagnostic(`GPKI_PERS: ${parsedPersonal.oidVerificationLog}`);

  const epkiPrefixDer = buildSyntheticDerBytes({
    policyOid: '1.2.410.200005.2.99.1',
    textTokens: ['cn=이교사'],
  });
  const parsedEpkiPrefix = parseDerBasic(epkiPrefixDer);
  assert.equal(parsedEpkiPrefix.category, 'EPKI_EDU');
  assert.equal(parsedEpkiPrefix.oidDetectionStage, 'OID_PREFIX');
  assert.match(parsedEpkiPrefix.oidVerificationLog, /\[OID_PREFIX\]/);
  t.diagnostic(`EPKI_PREFIX: ${parsedEpkiPrefix.oidVerificationLog}`);

  const textFallbackDer = buildSyntheticDerBytes({
    textTokens: ['o=yessign,c=kr', 'cn=박은행'],
  });
  const parsedFallback = parseDerBasic(textFallbackDer);
  assert.equal(parsedFallback.category, 'NPKI_BANK');
  assert.equal(parsedFallback.oidDetectionStage, 'TEXT_FALLBACK');
  assert.match(parsedFallback.oidVerificationLog, /\[TEXT_FALLBACK\]/);
  t.diagnostic(`NPKI_FALLBACK: ${parsedFallback.oidVerificationLog}`);

  const unknownDer = buildSyntheticDerBytes({
    policyOid: '1.3.6.1.4.1.99999.1',
    textTokens: ['cn=Unknown Custom Cert'],
  });
  const parsedUnknown = parseDerBasic(unknownDer);
  assert.equal(parsedUnknown.category, 'UNKNOWN');
  assert.equal(parsedUnknown.oidDetectionStage, 'UNRESOLVED');
  assert.match(parsedUnknown.oidVerificationLog, /\[UNRESOLVED\]/);
  assert.equal(verifyCertOidsFromBytes(unknownDer).stage, 'UNRESOLVED');
  t.diagnostic(`UNKNOWN: ${parsedUnknown.oidVerificationLog}`);
});

test('한국 5대 NPKI CA·GPKI·EPKI·MPKI OID 전체 매트릭스 및 다중 OID 우선순위 검증', (t) => {
  const cases: Array<{
    oid: string;
    expectedCategory: CertificateItem['category'];
    expectedIssuerFragment: string;
    expectedInstitutional?: boolean;
    expectedPersonal?: boolean;
    cn: string;
  }> = [
    { oid: '1.2.410.200005.1.1.1', expectedCategory: 'NPKI_BANK', expectedIssuerFragment: 'yessign', expectedPersonal: true, cn: '김금융' },
    { oid: '1.2.410.200005.1.1.2', expectedCategory: 'NPKI_CORP', expectedIssuerFragment: 'yessign', cn: '주식회사예스' },
    { oid: '1.2.410.200004.5.2.1.1', expectedCategory: 'NPKI_BANK', expectedIssuerFragment: 'SignKorea', expectedPersonal: true, cn: '이증권' },
    { oid: '1.2.410.200004.5.4.1.200', expectedCategory: 'NPKI_CORP', expectedIssuerFragment: 'KICA', cn: '주식회사정보' },
    { oid: '1.2.410.200004.5.3.1.2', expectedCategory: 'NPKI_CORP', expectedIssuerFragment: 'CrossCert', cn: '주식회사전자' },
    { oid: '1.2.410.200012.1.1.3', expectedCategory: 'NPKI_CORP', expectedIssuerFragment: 'TradeSign', cn: '주식회사무역' },
    { oid: '1.2.410.100001.2.2.4', expectedCategory: 'GPKI_GOV', expectedIssuerFragment: 'GPKI', expectedInstitutional: true, cn: '서울특별시청' },
    { oid: '1.2.410.100001.5.1.1', expectedCategory: 'GPKI_GOV', expectedIssuerFragment: 'GPKI', expectedPersonal: true, cn: '정범용' },
    { oid: '1.2.410.200005.2.1.2', expectedCategory: 'EPKI_EDU', expectedIssuerFragment: 'EPKI', expectedInstitutional: true, cn: '한국초등학교' },
    { oid: '1.2.410.100005.1.1.1', expectedCategory: 'EPKI_EDU', expectedIssuerFragment: 'EPKI', cn: '박교육' },
    { oid: '1.2.410.100003.1.1.1', expectedCategory: 'GPKI_GOV', expectedIssuerFragment: 'MPKI', expectedPersonal: true, cn: '강국방' },
    { oid: '1.2.410.100003.1.1.2', expectedCategory: 'GPKI_GOV', expectedIssuerFragment: 'MPKI', expectedInstitutional: true, cn: '국방부본부' },
  ];

  for (const tc of cases) {
    const der = buildSyntheticDerBytes({
      policyOid: tc.oid,
      extraOids: ['1.2.840.113549.1.1.11'],
      textTokens: [`cn=${tc.cn}`],
    });
    const parsed = parseDerBasic(der);
    assert.equal(parsed.oidDetectionStage, 'OID_EXACT', `Expected OID_EXACT for ${tc.oid}`);
    assert.equal(parsed.matchedPolicyOid, tc.oid);
    assert.equal(parsed.category, tc.expectedCategory);
    assert.ok(parsed.issuer.includes(tc.expectedIssuerFragment), `Issuer mismatch for ${tc.oid}: ${parsed.issuer}`);
    if (tc.expectedInstitutional !== undefined) {
      assert.equal(parsed.isInstitutional, tc.expectedInstitutional, `Institutional mismatch for ${tc.oid}`);
    }
    if (tc.expectedPersonal !== undefined) {
      assert.equal(parsed.isExplicitPersonal, tc.expectedPersonal, `Personal mismatch for ${tc.oid}`);
    }
    t.diagnostic(`MATRIX[${tc.oid}] -> ${parsed.oidVerificationLog}`);
  }

  // 다중 OID 우선순위: 서명 OID + 미등록 접두 OID + 정확 일치 OID 공존 시 OID_EXACT 우선
  const multiOidDer = buildSyntheticDerBytes({
    policyOid: '1.2.840.113549.1.1.11',
    extraOids: ['1.2.410.100001.9.9.9', '1.2.410.200005.2.1.2'],
    textTokens: ['cn=001교육기관001'],
  });
  const verified = verifyCertOidsFromBytes(multiOidDer);
  assert.equal(verified.stage, 'OID_EXACT');
  assert.equal(verified.matchedPolicyOid, '1.2.410.200005.2.1.2');
  assert.equal(verified.detectedOids.length, 3);
  assert.match(verified.verificationLog, /1\.2\.410\.100001\.9\.9\.9/);
  assert.match(verified.verificationLog, /1\.2\.410\.200005\.2\.1\.2/);
  t.diagnostic(`MULTI_OID_PRIORITY: ${verified.verificationLog}`);
});

test('비표준 폴더(중첩·LocalLow\\GPKI·백업·체계불일치·등급불일치·USB) 감지 및 표준 경로 산출', () => {
  const nestedNpki = makeCert({
    id: 'nested-npki',
    sourceLocation: 'C:\\Users\\Lee\\AppData\\LocalLow\\NPKI\\NPKI\\yessign\\USER\\cn=홍길동',
    matchedPolicyOid: '1.2.410.200005.1.1.1',
    oidDetectionStage: 'OID_EXACT',
  });

  const localLowGpki = makeCert({
    id: 'locallow-gpki',
    name: '박공무원',
    subjectDn: 'cn=박공무원,ou=people,o=Government of Korea,c=kr',
    category: 'GPKI_GOV',
    issuer: '행정전자서명인증센터 (GPKI)',
    policy: '국가/지방공무원 결재용 (개인)',
    isExplicitPersonal: true,
    sourceLocation: 'C:\\Users\\Lee\\AppData\\LocalLow\\GPKI\\Certificate\\class2\\cn=박공무원',
    matchedPolicyOid: '1.2.410.100001.2.2.1',
    oidDetectionStage: 'OID_EXACT',
  });

  const wrongTierGpki = makeCert({
    id: 'wrong-tier',
    name: '행정안전부 (기관용)',
    subjectDn: 'cn=001행정안전부001,ou=GPKI,o=Government of Korea,c=kr',
    category: 'GPKI_GOV',
    issuer: '행정전자서명인증센터 (GPKI)',
    policy: '행정기관용 (기관서명)',
    isInstitutional: true,
    isExplicitPersonal: false,
    isClass1: false,
    sourceLocation: 'C:\\GPKI\\Certificate\\class2\\cn=001행정안전부001',
    matchedPolicyOid: '1.2.410.100001.2.2.2',
    oidDetectionStage: 'OID_EXACT',
  });

  const usbBackupEpki = makeCert({
    id: 'usb-epki',
    name: '최교사',
    subjectDn: 'cn=최교사,ou=EPKI,o=Korea Education,c=kr',
    category: 'EPKI_EDU',
    issuer: '교육부전자서명인증센터 (EPKI)',
    policy: '초·중·고 교원 및 교육공무원용 (개인)',
    isExplicitPersonal: true,
    isRemovableMedia: true,
    sourceDrive: 'E: (이동식 USB)',
    sourceLocation: 'E:\\Backup\\EPKI\\Certificate\\class2\\cn=최교사',
    matchedPolicyOid: '1.2.410.200005.2.1.1',
    oidDetectionStage: 'OID_EXACT',
  });

  const repairs = analyzePathRepairs([nestedNpki, localLowGpki, wrongTierGpki, usbBackupEpki]);
  assert.equal(repairs.length, 4);

  const byId = new Map(repairs.map(r => [r.cert.id, r]));
  assert.equal(byId.get('nested-npki')?.issueType, 'NESTED_FOLDER');
  assert.equal(
    byId.get('nested-npki')?.canonicalPath,
    'C:\\Users\\Lee\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동'
  );
  assert.match(byId.get('nested-npki')?.oidVerificationLog ?? '', /OID_EXACT/);

  assert.equal(byId.get('locallow-gpki')?.issueType, 'LOCALLOW_GPKI');
  assert.equal(
    byId.get('locallow-gpki')?.canonicalPath,
    'C:\\GPKI\\Certificate\\class2\\cn=박공무원'
  );

  assert.equal(byId.get('wrong-tier')?.issueType, 'TIER_MISMATCH');
  assert.equal(
    byId.get('wrong-tier')?.canonicalPath,
    'C:\\GPKI\\Certificate\\class1\\cn=001행정안전부001'
  );

  assert.equal(byId.get('usb-epki')?.issueType, 'BACKUP_TEMP');
  assert.equal(
    byId.get('usb-epki')?.canonicalPath,
    'E:\\EPKI\\Certificate\\class2\\cn=최교사'
  );
});

test('체계 간 교차 오배치(NPKI↔GPKI↔EPKI)·TempUser 경계·D드라이브·USB 정위치 판별', () => {
  const epkiInNpki = makeCert({
    id: 'epki-in-npki',
    name: '이교사',
    subjectDn: 'cn=이교사,ou=EPKI,o=Korea Education,c=kr',
    category: 'EPKI_EDU',
    issuer: '교육부전자서명인증센터 (EPKI)',
    policy: '초·중·고 교원 및 교육공무원용 (개인)',
    isExplicitPersonal: true,
    sourceLocation: 'C:\\Users\\Kim\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=이교사',
    matchedPolicyOid: '1.2.410.200005.2.1.1',
    oidDetectionStage: 'OID_EXACT',
  });

  const gpkiInEpki = makeCert({
    id: 'gpki-in-epki',
    name: '국세청',
    subjectDn: 'cn=001국세청001,ou=GPKI,o=Government of Korea,c=kr',
    category: 'GPKI_GOV',
    issuer: '행정전자서명인증센터 (GPKI)',
    policy: '행정기관용 (기관서명)',
    isInstitutional: true,
    sourceLocation: 'C:\\Users\\Kim\\AppData\\LocalLow\\EPKI\\Certificate\\class1\\cn=001국세청001',
    matchedPolicyOid: '1.2.410.100001.2.2.2',
    oidDetectionStage: 'OID_EXACT',
  });

  const npkiInGpki = makeCert({
    id: 'npki-in-gpki',
    name: '박금융',
    subjectDn: 'cn=박금융(Park)0001,ou=personal4IB,o=yessign,c=kr',
    category: 'NPKI_BANK',
    issuer: '금융결제원 (yessign)',
    policy: '은행/신용카드/보험용 (개인)',
    isExplicitPersonal: true,
    sourceLocation: 'C:\\GPKI\\Certificate\\class2\\cn=박금융',
    matchedPolicyOid: '1.2.410.200005.1.1.1',
    oidDetectionStage: 'OID_EXACT',
  });

  // 부정 경계 테스트: 사용자 계정명이 TempUser인 정상 표준 경로는 오탐되지 않아야 함
  const validTempUserStd = makeCert({
    id: 'valid-tempuser',
    sourceLocation: 'C:\\Users\\TempUser\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동',
  });

  // 비시스템 고정 드라이브(D:) 백업 경로 vs 정위치 USB 경로
  const dDriveBackup = makeCert({
    id: 'd-drive-backup',
    name: '박정보',
    subjectDn: 'cn=박정보,ou=personal,o=KICA,c=kr',
    category: 'NPKI_BANK',
    issuer: '한국정보인증 (KICA)',
    sourceDrive: 'D: (로컬 디스크)',
    sourceLocation: 'D:\\Backup\\NPKI\\KICA\\USER\\cn=박정보',
  });

  const usbStdNpki = makeCert({
    id: 'usb-std-npki',
    name: '김증권',
    subjectDn: 'cn=김증권,ou=personal,o=SignKorea,c=kr',
    category: 'NPKI_BANK',
    issuer: '코스콤 (SignKorea)',
    isRemovableMedia: true,
    sourceDrive: 'E: (이동식 USB)',
    sourceLocation: 'E:\\NPKI\\SignKorea\\USER\\cn=김증권',
  });

  const usbStdEpki = makeCert({
    id: 'usb-std-epki',
    name: '이교사',
    subjectDn: 'cn=이교사,ou=EPKI,o=Korea Education,c=kr',
    category: 'EPKI_EDU',
    issuer: '교육부전자서명인증센터 (EPKI)',
    isExplicitPersonal: true,
    isRemovableMedia: true,
    sourceDrive: 'E: (이동식 USB)',
    sourceLocation: 'E:\\EPKI\\Certificate\\class2\\cn=이교사',
  });

  const repairs = analyzePathRepairs([
    epkiInNpki,
    gpkiInEpki,
    npkiInGpki,
    validTempUserStd,
    dDriveBackup,
    usbStdNpki,
    usbStdEpki,
  ]);
  const byId = new Map(repairs.map(r => [r.cert.id, r]));

  assert.equal(repairs.length, 4);
  assert.equal(byId.get('epki-in-npki')?.issueType, 'SYSTEM_MISMATCH');
  assert.equal(
    byId.get('epki-in-npki')?.canonicalPath,
    'C:\\Users\\Kim\\AppData\\LocalLow\\EPKI\\Certificate\\class2\\cn=이교사'
  );
  assert.equal(byId.get('gpki-in-epki')?.issueType, 'SYSTEM_MISMATCH');
  assert.equal(
    byId.get('gpki-in-epki')?.canonicalPath,
    'C:\\GPKI\\Certificate\\class1\\cn=001국세청001'
  );
  assert.equal(byId.get('npki-in-gpki')?.issueType, 'SYSTEM_MISMATCH');
  assert.equal(
    byId.get('npki-in-gpki')?.canonicalPath,
    'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=박금융'
  );
  assert.equal(byId.get('d-drive-backup')?.issueType, 'BACKUP_TEMP');
  assert.equal(
    byId.get('d-drive-backup')?.canonicalPath,
    'D:\\NPKI\\KICA\\USER\\cn=박정보'
  );
  assert.equal(byId.has('valid-tempuser'), false);
  assert.equal(byId.has('usb-std-npki'), false);
  assert.equal(byId.has('usb-std-epki'), false);
});

test('5대 NPKI CA 표준 경로 매핑·장문 CN 절단·중복 인증서 정위치 보존 분석', () => {
  const caExpectations = [
    { issuer: '금융결제원 (yessign)', folder: 'yessign' },
    { issuer: '코스콤 (SignKorea)', folder: 'SignKorea' },
    { issuer: '한국정보인증 (KICA)', folder: 'KICA' },
    { issuer: '한국전자인증 (CrossCert)', folder: 'CrossCert' },
    { issuer: '한국무역정보통신 (TradeSign)', folder: 'TradeSign' },
  ];

  for (const ca of caExpectations) {
    const cert = makeCert({
      issuer: ca.issuer,
      sourceLocation: 'C:\\Users\\Admin\\Desktop\\인증서백업',
      subjectDn: 'cn=홍길동(Hong)0001',
    });
    const canonical = buildCanonicalCertPath(cert);
    assert.equal(
      canonical,
      `C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\${ca.folder}\\USER\\cn=홍길동(Hong)0001`
    );
  }

  const longNpkiCn = 'cn=' + '아주긴인증서식별명칭'.repeat(14) + ',ou=personal,o=yessign,c=kr';
  const npkiLong = makeCert({
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\인증서백업',
    subjectDn: longNpkiCn,
  });
  const npkiLeaf = buildCanonicalCertPath(npkiLong).split('\\').pop() ?? '';
  assert.ok(npkiLeaf.length <= 110);
  assert.match(npkiLeaf, /_[0-9a-f]{6}$/);

  const longGpkiCn = 'cn=' + '아주긴행정기관전자관인명칭'.repeat(10);
  const gpkiLong = makeCert({
    category: 'GPKI_GOV',
    issuer: '행정전자서명인증센터 (GPKI)',
    isInstitutional: true,
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\백업',
    subjectDn: `${longGpkiCn},ou=GPKI,o=Government of Korea,c=kr`,
  });
  const gpkiCanonical = buildCanonicalCertPath(gpkiLong);
  const gpkiLeaf = gpkiCanonical.split('\\').pop() ?? '';
  assert.ok(gpkiCanonical.startsWith('C:\\GPKI\\Certificate\\class1\\'));
  assert.ok(gpkiLeaf.length <= 96);
  assert.match(gpkiLeaf, /_[0-9a-f]{6}$/);

  // 중복 분석: PC 표준 경로가 주(primary)로 보존되고, 비표준 사본은 기본 체크(true), USB 백업 사본은 기본 비체크(false)
  const sharedSha = 'dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd';
  const pcStd = makeCert({
    id: 'dup-pc-std',
    sourceLocation: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동',
    files: { certName: 'signCert.der', keyName: 'signPri.key', hasKey: true, certSize: 2048, keySize: 1536, sha256: sharedSha },
  });
  const pcNonStd = makeCert({
    id: 'dup-pc-nonstd',
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\인증서백업\\cn=홍길동',
    files: { certName: 'signCert.der', keyName: 'signPri.key', hasKey: true, certSize: 2048, keySize: 1536, sha256: sharedSha },
  });
  const usbBackup = makeCert({
    id: 'dup-usb-std',
    isRemovableMedia: true,
    sourceDrive: 'E: (이동식 USB)',
    sourceLocation: 'E:\\NPKI\\yessign\\USER\\cn=홍길동',
    files: { certName: 'signCert.der', keyName: 'signPri.key', hasKey: true, certSize: 2048, keySize: 1536, sha256: sharedSha },
  });

  const dedup = analyzeDuplicateCertificates([pcNonStd, usbBackup, pcStd]);
  assert.equal(dedup.duplicateGroupCount, 1);
  assert.equal(dedup.groups[0].primaryCert.id, 'dup-pc-std');
  const redundantById = new Map(dedup.groups[0].redundantEntries.map(e => [e.cert.id, e]));
  assert.equal(redundantById.get('dup-pc-nonstd')?.locationKind, 'PC_NON_STANDARD');
  assert.equal(redundantById.get('dup-pc-nonstd')?.defaultChecked, true);
  assert.equal(redundantById.get('dup-usb-std')?.locationKind, 'USB');
  assert.equal(redundantById.get('dup-usb-std')?.defaultChecked, false);
});

test('모호성 게이트 및 사용자 오버라이드 동적 재계산(UNKNOWN -> GPKI -> class1/class2 충돌 상태 실시간 갱신)', () => {
  const ambiguousCert = makeCert({
    id: 'unknown-cert',
    name: '미분류사용자',
    subjectDn: 'cn=미분류사용자,o=Custom,c=kr',
    category: 'UNKNOWN',
    issuer: '미식별 발급기관',
    policy: '미확인 전자서명용',
    isInstitutional: false,
    isExplicitPersonal: false,
    isClass1: false,
    oidDetectionStage: 'UNRESOLVED',
    oidVerificationLog: '[UNRESOLVED] 한국 정책OID 미매칭(추출OID=[없음])',
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\임시인증서\\cn=미분류사용자',
    isCustomPath: true,
    files: {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      certSize: 2048,
      keySize: 1536,
      sha256: 'eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee',
    },
  });

  const existingClass1Diff = makeCert({
    id: 'existing-class1-diff',
    name: '기존기관인증서',
    category: 'GPKI_GOV',
    sourceLocation: 'C:\\GPKI\\Certificate\\class1\\cn=미분류사용자',
    files: {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      certSize: 2048,
      keySize: 1536,
      sha256: 'ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff',
    },
  });

  const existingClass2Same = makeCert({
    id: 'existing-class2-same',
    name: '동일사본',
    category: 'GPKI_GOV',
    sourceLocation: 'C:\\GPKI\\Certificate\\class2\\cn=미분류사용자',
    files: { ...ambiguousCert.files },
  });

  const allCerts = [ambiguousCert, existingClass1Diff, existingClass2Same];
  const initialCand = analyzePathRepairs(allCerts).find(c => c.cert.id === 'unknown-cert');
  assert.ok(initialCand);
  assert.equal(initialCand.needsConfirmation, true);
  assert.equal(initialCand.defaultChecked, false);
  assert.ok(initialCand.ambiguityReasons.includes('AMBIGUOUS_SYSTEM'));
  assert.match(initialCand.oidVerificationLog, /\[UNRESOLVED\]/);

  // 1단계: 사용자가 GPKI 체계 지정 -> class1/class2 등급 미확정으로 AMBIGUOUS_TIER 전환 + class2 동일파일 감지
  const withSysOnly = recomputePathRepairCandidate(initialCand, allCerts, {
    systemOverride: 'GPKI_GOV',
  });
  assert.equal(withSysOnly.needsConfirmation, true);
  assert.ok(!withSysOnly.ambiguityReasons.includes('AMBIGUOUS_SYSTEM'));
  assert.ok(withSysOnly.ambiguityReasons.includes('AMBIGUOUS_TIER'));
  assert.equal(withSysOnly.canonicalPath, 'C:\\GPKI\\Certificate\\class2\\cn=미분류사용자');
  assert.equal(withSysOnly.conflict.status, 'IDENTICAL_SKIP');
  assert.match(withSysOnly.oidVerificationLog, /적용체계=GPKI_GOV\(수동\)/);

  // 2단계: 사용자가 class1 등급으로 확정 -> 모호성 해소(HIGH) 및 class1 대상 충돌(CONFLICT_BACKUP_MERGE) 동적 탐지
  const resolvedClass1 = recomputePathRepairCandidate(initialCand, allCerts, {
    systemOverride: 'GPKI_GOV',
    tierOverride: 'class1',
  });
  assert.equal(resolvedClass1.needsConfirmation, false);
  assert.equal(resolvedClass1.confidence, 'HIGH');
  assert.equal(resolvedClass1.ambiguityReasons.length, 0);
  assert.equal(resolvedClass1.canonicalPath, 'C:\\GPKI\\Certificate\\class1\\cn=미분류사용자');
  assert.equal(resolvedClass1.conflict.status, 'CONFLICT_BACKUP_MERGE');
  assert.equal(resolvedClass1.conflict.existingCertId, 'existing-class1-diff');
  assert.match(resolvedClass1.oidVerificationLog, /등급=class1\(수동\)/);
});

test('개인키 누락 위험 플래그 및 대상 폴더 SHA-256 충돌/동일파일 검사', () => {
  const missingKeyCert = makeCert({
    id: 'no-key',
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\인증서백업',
    isCustomPath: true,
    files: {
      certName: 'signCert.der',
      keyName: 'signPri.key (없음)',
      hasKey: false,
      certSize: 2048,
      keySize: 0,
      sha256: '1111111111111111111111111111111111111111111111111111111111111111',
    },
  });

  const [noKeyCand] = analyzePathRepairs([missingKeyCert]);
  assert.ok(noKeyCand);
  assert.equal(noKeyCand.needsConfirmation, true);
  assert.ok(noKeyCand.ambiguityReasons.includes('MISSING_PRIVATE_KEY'));

  const targetPath = 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동';
  const sourceCert = makeCert({
    id: 'src-1',
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\인증서백업\\cn=홍길동',
    files: {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      certSize: 2048,
      keySize: 1536,
      sha256: 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb',
    },
  });

  const cleanConflict = inspectWebDestinationConflict(sourceCert, targetPath, [sourceCert]);
  assert.equal(cleanConflict.status, 'NONE');

  const identicalTarget = makeCert({
    id: 'dst-same',
    sourceLocation: targetPath,
    files: { ...sourceCert.files },
  });
  const identicalConflict = inspectWebDestinationConflict(sourceCert, targetPath, [
    sourceCert,
    identicalTarget,
  ]);
  assert.equal(identicalConflict.status, 'IDENTICAL_SKIP');

  const differentTarget = makeCert({
    id: 'dst-diff',
    name: '기존다른인증서',
    serialNumber: '9999 ZZZZ',
    sourceLocation: targetPath,
    files: {
      ...sourceCert.files,
      sha256: 'cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc',
    },
  });
  const diffConflict = inspectWebDestinationConflict(sourceCert, targetPath, [
    sourceCert,
    differentTarget,
  ]);
  assert.equal(diffConflict.status, 'CONFLICT_BACKUP_MERGE');
  assert.equal(diffConflict.existingCertId, 'dst-diff');
});

test('공유 class1 폴더 내 다중 인증서 파일 단위 격리(키 및 _env 동반쌍 교차 오매칭 방지)', () => {
  const folderCerts = [
    { name: '865기관_sig.cer' },
    { name: '865기관_env.cer' },
    { name: '999학교_sign.cer' },
    { name: '999학교_env.cer' },
  ];
  const folderKeys = [
    { name: '865기관_sig.key' },
    { name: '865기관_env.key' },
    { name: '999학교_sign.key' },
    { name: '999학교_env.key' },
  ];

  const signOnly = filterSignCertNamesInFolder(folderCerts);
  assert.deepEqual(
    signOnly.map(c => c.name),
    ['865기관_sig.cer', '999학교_sign.cer']
  );

  const key865 = findMatchingKeyInFolder('865기관_sig.cer', folderKeys, 2);
  const key999 = findMatchingKeyInFolder('999학교_sign.cer', folderKeys, 2);
  assert.equal(key865?.name, '865기관_sig.key');
  assert.equal(key999?.name, '999학교_sign.key');

  const env865 = findCompanionEnvPairInFolder('865기관_sig.cer', folderCerts, folderKeys, 2);
  assert.equal(env865.kmCert?.name, '865기관_env.cer');
  assert.equal(env865.kmKey?.name, '865기관_env.key');

  const env999 = findCompanionEnvPairInFolder('999학교_sign.cer', folderCerts, folderKeys, 2);
  assert.equal(env999.kmCert?.name, '999학교_env.cer');
  assert.equal(env999.kmKey?.name, '999학교_env.key');

  // 공유 폴더에 매칭 스템이 없는 제3의 키만 있으면 교차 오매칭을 차단(undefined)해야 함
  const crossMatchBlocked = findMatchingKeyInFolder('777미매칭_sig.cer', folderKeys, 2);
  assert.equal(crossMatchBlocked, undefined);
});

test('OID 판별 검증 감사 로그(Activity Audit) 및 엔진 디버그 텔레메트리 통합 기록 검증', (t) => {
  withMockedLocalStorage(() => {
    clearAllActivityLogs();
    resetEngineDebugSession();

    const gpkiDer = buildSyntheticDerBytes({
      policyOid: '1.2.410.100001.2.2.2',
      textTokens: ['cn=001행정안전부001', 'ou=GPKI'],
    });
    const epkiDer = buildSyntheticDerBytes({
      policyOid: '1.2.410.200005.2.1.1',
      textTokens: ['cn=김교사(Kim)0001', 'ou=EPKI'],
    });

    const parsedGpki = parseDerBasic(gpkiDer);
    const parsedEpki = parseDerBasic(epkiDer);

    const mislocatedGpki = makeCert({
      id: 'audit-gpki',
      name: parsedGpki.name,
      subjectDn: parsedGpki.subjectDn,
      category: parsedGpki.category,
      issuer: parsedGpki.issuer,
      isInstitutional: parsedGpki.isInstitutional,
      detectedOids: parsedGpki.detectedOids,
      matchedPolicyOid: parsedGpki.matchedPolicyOid,
      oidDetectionStage: parsedGpki.oidDetectionStage,
      oidVerificationLog: parsedGpki.oidVerificationLog,
      sourceLocation: 'C:\\GPKI\\Certificate\\class2\\cn=001행정안전부001',
    });

    const mislocatedEpki = makeCert({
      id: 'audit-epki',
      name: parsedEpki.name,
      subjectDn: parsedEpki.subjectDn,
      category: parsedEpki.category,
      issuer: parsedEpki.issuer,
      isExplicitPersonal: parsedEpki.isExplicitPersonal,
      detectedOids: parsedEpki.detectedOids,
      matchedPolicyOid: parsedEpki.matchedPolicyOid,
      oidDetectionStage: parsedEpki.oidDetectionStage,
      oidVerificationLog: parsedEpki.oidVerificationLog,
      sourceLocation: 'C:\\Users\\Kim\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=김교사',
    });

    const candidates = analyzePathRepairs([mislocatedGpki, mislocatedEpki]);
    assert.equal(candidates.length, 2);

    for (const cand of candidates) {
      recordOidVerificationLog({
        certName: cand.cert.name,
        category: cand.cert.category,
        stage: cand.cert.oidDetectionStage || 'OID_EXACT',
        matchedOid: cand.cert.matchedPolicyOid,
        summary: cand.oidVerificationLog,
      });

      logActivity({
        category: 'SYSTEM',
        level: 'INFO',
        action: `OID 판별 및 경로 복구 검증 (${cand.cert.name})`,
        details: cand.oidVerificationLog,
        source: cand.sourcePath,
        target: cand.canonicalPath,
        count: cand.plannedFiles.length,
      });

      t.diagnostic(`AUDIT_LOG[${cand.cert.id}]: ${cand.oidVerificationLog}`);
    }

    const storedLogs = getStoredActivityLogs();
    assert.ok(storedLogs.some(l => l.details.includes('1.2.410.100001.2.2.2') && l.target?.includes('class1')));
    assert.ok(storedLogs.some(l => l.details.includes('1.2.410.200005.2.1.1') && l.target?.includes('EPKI')));

    const snap = getEngineDebugSession();
    assert.equal(snap.oidVerificationLogs.length, 2);
    assert.equal(snap.oidVerificationLogs[0].matchedOid, '1.2.410.200005.2.1.1');
    assert.equal(snap.oidVerificationLogs[1].matchedOid, '1.2.410.100001.2.2.2');
    assert.match(snap.rawEngineLine, /OID_VERIFY/);

    const exported = buildEngineDebugTelemetryExportPayload(snap);
    assert.equal(exported.oidVerificationLogs.length, 2);
    assert.match(exported.oidVerificationLogs[0].summary, /\[OID_EXACT\]/);
    assert.match(exported.oidVerificationLogs[1].summary, /class1/);
  });
});

test('ASN.1 멀티바이트 VLQ OID 인코딩·추출 왕복 및 손상된 TLV 경계 방어', () => {
  const sampleOids = [
    '1.2.410.200005.1.1.1',
    '1.2.410.100001.2.2.2',
    '1.2.410.200004.5.4.1.200',
    '1.2.840.113549.1.1.11',
    '1.3.6.1.4.1.99999.42',
  ];

  for (const oid of sampleOids) {
    const encoded = encodeDerOid(oid);
    assert.ok(encoded.length >= 2, `Encoded OID too short for ${oid}`);
    const tlv = encodeDerOidTlv(oid);
    const extracted = extractAllDerOids(tlv);
    assert.deepEqual(extracted, [oid]);
  }

  // 유효하지 않거나 길이가 초과/절단된 DER 입력에서도 예외 없이 안전 동작해야 함
  assert.equal(encodeDerOid('').length, 0);
  assert.equal(encodeDerOid('1').length, 0);
  assert.equal(encodeDerOid('1.2.invalid').length, 0);
  assert.deepEqual(extractAllDerOids(new Uint8Array(0)), []);
  assert.deepEqual(extractAllDerOids(new Uint8Array([0x06, 0x7f, 0x2a, 0x83])), []);
  assert.deepEqual(extractAllDerOids(new Uint8Array([0x06, 0x85, 0x01, 0x00, 0x2a])), []);
});

test('시스템 드라이브 C:\\NPKI 오배치·Downloads 백업·USB 중첩·SystemCA 등급 모호성 제외 검증', () => {
  const sysDriveNpki = makeCert({
    id: 'c-root-npki',
    sourceLocation: 'C:\\NPKI\\yessign\\USER\\cn=홍길동',
    matchedPolicyOid: '1.2.410.200005.1.1.1',
    oidDetectionStage: 'OID_EXACT',
  });
  const sysDriveCheck = analyzeCertLocationMismatch(sysDriveNpki);
  assert.equal(sysDriveCheck.isStandard, false);
  assert.equal(sysDriveCheck.issueType, 'SYSTEM_MISMATCH');

  const downloadsBackup = makeCert({
    id: 'downloads-backup',
    sourceLocation: 'C:\\Users\\Lee\\Downloads\\인증서사본\\cn=홍길동',
  });
  const dlCheck = analyzeCertLocationMismatch(downloadsBackup);
  assert.equal(dlCheck.isStandard, false);
  assert.equal(dlCheck.issueType, 'BACKUP_TEMP');

  const usbNestedNpki = makeCert({
    id: 'usb-nested',
    isRemovableMedia: true,
    sourceDrive: 'E: (이동식 USB)',
    sourceLocation: 'E:\\NPKI\\NPKI\\yessign\\USER\\cn=홍길동',
  });

  const stdGpkiPersonal = makeCert({
    id: 'std-gpki',
    name: '김공무원',
    subjectDn: 'cn=김공무원,ou=people,o=Government of Korea,c=kr',
    category: 'GPKI_GOV',
    issuer: '행정전자서명인증센터 (GPKI)',
    isExplicitPersonal: true,
    sourceLocation: 'C:\\GPKI\\Certificate\\class2\\cn=김공무원',
  });

  // 시스템 중계 CA(isSystemCa: true)는 GPKI/EPKI라도 class1/class2 등급 확인 모호성을 유발하지 않아야 함
  const nonStdSystemCa = makeCert({
    id: 'sys-ca-nonstd',
    name: 'CA134040001',
    subjectDn: 'cn=CA134040001,ou=GPKI,o=Government of Korea,c=kr',
    category: 'GPKI_GOV',
    issuer: '행정전자서명인증센터 (GPKI)',
    isSystemCa: true,
    isInstitutional: false,
    isExplicitPersonal: false,
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\CA백업\\cn=CA134040001',
    isCustomPath: true,
  });

  const repairs = analyzePathRepairs([
    sysDriveNpki,
    downloadsBackup,
    usbNestedNpki,
    stdGpkiPersonal,
    nonStdSystemCa,
  ]);
  const byId = new Map(repairs.map(r => [r.cert.id, r]));

  assert.equal(repairs.length, 4);
  assert.equal(byId.get('c-root-npki')?.canonicalPath, 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동');
  assert.equal(byId.get('downloads-backup')?.canonicalPath, 'C:\\Users\\Lee\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동');
  assert.equal(byId.get('usb-nested')?.issueType, 'NESTED_FOLDER');
  assert.equal(byId.get('usb-nested')?.canonicalPath, 'E:\\NPKI\\yessign\\USER\\cn=홍길동');
  assert.equal(byId.has('std-gpki'), false);

  const caCand = byId.get('sys-ca-nonstd');
  assert.ok(caCand);
  assert.equal(caCand.ambiguityReasons.includes('AMBIGUOUS_TIER'), false);
  assert.equal(caCand.needsConfirmation, false);
  assert.match(caCand.oidVerificationLog, /등급=SystemCA/);
});

test('공유 폴더 키 스템 변형(_signPri/_pri/.pri) 매칭 및 UNKNOWN 체계 NPKI·EPKI 오버라이드 분기', () => {
  const variantKeys = [
    { name: '865기관_signPri.key' },
    { name: '999학교_pri.key' },
    { name: 'signPri.pri' },
  ];

  assert.equal(findMatchingKeyInFolder('865기관_sig.cer', variantKeys, 2)?.name, '865기관_signPri.key');
  assert.equal(findMatchingKeyInFolder('999학교_sign.cer', variantKeys, 2)?.name, '999학교_pri.key');
  assert.equal(findMatchingKeyInFolder('signCert.der', variantKeys, 1)?.name, 'signPri.pri');

  const unknownCert = makeCert({
    id: 'unknown-override-branch',
    name: '미분류사용자',
    subjectDn: 'cn=미분류사용자,o=CustomOrg,c=kr',
    category: 'UNKNOWN',
    issuer: '미식별 발급기관',
    policy: '미확인 정책',
    isInstitutional: false,
    isExplicitPersonal: false,
    oidDetectionStage: 'UNRESOLVED',
    oidVerificationLog: '[UNRESOLVED] 한국 정책OID 미매칭(추출OID=[없음])',
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\임시인증서\\cn=미분류사용자',
    isCustomPath: true,
  });

  const [cand] = analyzePathRepairs([unknownCert]);
  assert.ok(cand);

  // NPKI로 오버라이드 시 class1/class2 등급 확인 없이 즉시 HIGH 신뢰도 확보
  const asNpki = recomputePathRepairCandidate(cand, [unknownCert], {
    systemOverride: 'NPKI_BANK',
  });
  assert.equal(asNpki.needsConfirmation, false);
  assert.equal(asNpki.confidence, 'HIGH');
  assert.equal(asNpki.canonicalPath, 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=미분류사용자');
  assert.match(asNpki.oidVerificationLog, /적용체계=NPKI_BANK\(수동\)/);

  // EPKI로 오버라이드 시 등급 미지정이면 AMBIGUOUS_TIER 유지, class2 지정 시 해소
  const asEpkiNoTier = recomputePathRepairCandidate(cand, [unknownCert], {
    systemOverride: 'EPKI_EDU',
  });
  assert.equal(asEpkiNoTier.needsConfirmation, true);
  assert.ok(asEpkiNoTier.ambiguityReasons.includes('AMBIGUOUS_TIER'));

  const asEpkiClass2 = recomputePathRepairCandidate(cand, [unknownCert], {
    systemOverride: 'EPKI_EDU',
    tierOverride: 'class2',
  });
  assert.equal(asEpkiClass2.needsConfirmation, false);
  assert.equal(asEpkiClass2.canonicalPath, 'C:\\Users\\Admin\\AppData\\LocalLow\\EPKI\\Certificate\\class2\\cn=미분류사용자');
  assert.match(asEpkiClass2.oidVerificationLog, /등급=class2\(수동\)/);
});

test('텍스트 폴백 다중 CA(KICA·CrossCert·TradeSign·EPKI·MPKI) 파싱 ➔ 비표준 경로 진단 종단간 검증 로그 추적', (t) => {
  const fallbackCases = [
    {
      token: 'o=KICA,c=kr',
      cn: 'cn=박정보',
      expectedCategory: 'NPKI_BANK' as const,
      expectedTargetSub: 'NPKI\\KICA\\USER',
      sourceLocation: 'C:\\NPKI\\KICA\\USER\\cn=박정보',
    },
    {
      token: 'o=CrossCert,c=kr',
      cn: 'cn=최전자',
      expectedCategory: 'NPKI_BANK' as const,
      expectedTargetSub: 'NPKI\\CrossCert\\USER',
      sourceLocation: 'C:\\Users\\User\\Backup\\CrossCert\\cn=최전자',
    },
    {
      token: 'o=TradeSign 법인,c=kr',
      cn: 'cn=주식회사무역',
      expectedCategory: 'NPKI_CORP' as const,
      expectedTargetSub: 'NPKI\\TradeSign\\USER',
      sourceLocation: 'C:\\Users\\User\\Desktop\\인증서\\cn=주식회사무역',
    },
    {
      token: 'o=Korea Education,ou=EPKI,c=kr',
      cn: 'cn=김교원(Kim)0001',
      expectedCategory: 'EPKI_EDU' as const,
      expectedTargetSub: 'EPKI\\Certificate\\class2',
      sourceLocation: 'C:\\Users\\User\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=김교원(Kim)0001',
    },
    {
      token: 'o=MPKI 국방전자서명,c=kr',
      cn: 'cn=정군인(Jung)0001',
      expectedCategory: 'GPKI_GOV' as const,
      expectedTargetSub: 'GPKI\\Certificate\\class2',
      sourceLocation: 'C:\\Users\\User\\AppData\\LocalLow\\GPKI\\Certificate\\class2\\cn=정군인(Jung)0001',
    },
  ];

  for (const tc of fallbackCases) {
    const der = buildSyntheticDerBytes({ textTokens: [tc.token, tc.cn] });
    const parsed = parseDerBasic(der);
    assert.equal(parsed.category, tc.expectedCategory);
    assert.equal(parsed.oidDetectionStage, 'TEXT_FALLBACK');
    assert.match(parsed.oidVerificationLog, /\[TEXT_FALLBACK\]/);

    const cert = makeCert({
      id: `e2e-${tc.expectedCategory}-${tc.cn}`,
      name: parsed.name,
      subjectDn: parsed.subjectDn,
      category: parsed.category,
      issuer: parsed.issuer,
      policy: parsed.policy,
      isInstitutional: parsed.isInstitutional,
      isExplicitPersonal: parsed.isExplicitPersonal,
      detectedOids: parsed.detectedOids,
      matchedPolicyOid: parsed.matchedPolicyOid,
      oidDetectionStage: parsed.oidDetectionStage,
      oidVerificationLog: parsed.oidVerificationLog,
      sourceLocation: tc.sourceLocation,
    });

    const [repair] = analyzePathRepairs([cert]);
    assert.ok(repair, `Expected repair candidate for ${tc.cn}`);
    assert.ok(repair.canonicalPath.includes(tc.expectedTargetSub), `Unexpected target: ${repair.canonicalPath}`);
    assert.match(repair.oidVerificationLog, /\[TEXT_FALLBACK\]/);
    t.diagnostic(`E2E_FALLBACK[${tc.cn}]: ${repair.oidVerificationLog}`);
  }
});

test('OID·경로 복구 TraceID 상관 추적, 콘솔 출력(info/warn) 및 repairEvidence 감사 증적 통합 검증', (t) => {
  withMockedLocalStorage(() => {
    clearAllActivityLogs();
    resetEngineDebugSession();

    const capturedInfo: string[] = [];
    const capturedWarn: string[] = [];
    const origInfo = console.info;
    const origWarn = console.warn;

    console.info = (...args: unknown[]) => {
      capturedInfo.push(args.map(String).join(' '));
    };
    console.warn = (...args: unknown[]) => {
      capturedWarn.push(args.map(String).join(' '));
    };

    try {
      const batchTraceId = createRepairTraceId('rep');
      const gateTraceId = createRepairTraceId('gate');
      assert.match(batchTraceId, /^rep-/);
      assert.match(gateTraceId, /^gate-/);

      const repairRec = recordOidVerificationLog({
        traceId: batchTraceId,
        actionType: 'REPAIR_SUCCESS',
        certName: '김보안',
        category: 'NPKI_BANK',
        stage: 'OID_EXACT',
        matchedOid: '1.2.410.200005.1.1.1',
        detectedOids: ['1.2.410.200005.1.1.1'],
        issueType: 'BACKUP_TEMP',
        sourcePath: 'C:\\Users\\Admin\\Desktop\\백업\\cn=김보안',
        targetPath: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=김보안',
        conflictStatus: 'CONFLICT_BACKUP_MERGE',
        sha256Verified: true,
        plannedFiles: ['signCert.der', 'signPri.key'],
        summary: '[OID_EXACT] 정책OID=1.2.410.200005.1.1.1 -> 체계=NPKI_BANK',
      });

      const gateRec = recordOidVerificationLog({
        traceId: gateTraceId,
        actionType: 'GATE_BLOCKED',
        certName: '미확인인증서',
        category: 'UNKNOWN',
        stage: 'UNRESOLVED',
        issueType: 'NON_STANDARD_PC',
        sourcePath: 'C:\\Temp\\UnknownCert',
        targetPath: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\미확인인증서',
        ambiguityReasons: ['AMBIGUOUS_SYSTEM'],
        summary: '[GATE_BLOCKED] 체계(NPKI/GPKI/EPKI) 판별 불명확',
      });

      assert.equal(repairRec.traceId, batchTraceId);
      assert.equal(repairRec.actionType, 'REPAIR_SUCCESS');
      assert.equal(repairRec.sha256Verified, true);
      assert.equal(gateRec.traceId, gateTraceId);
      assert.equal(gateRec.actionType, 'GATE_BLOCKED');

      assert.ok(capturedInfo.some(m => m.includes(`[KCert.OID][${batchTraceId}][REPAIR_SUCCESS]`) && m.includes('김보안')));
      assert.ok(capturedWarn.some(m => m.includes(`[KCert.OID][${gateTraceId}][GATE_BLOCKED]`) && m.includes('미확인인증서')));

      logActivity({
        category: 'RESTORE',
        level: 'SUCCESS',
        action: '비표준 폴더 1건 정위치 복구 완료 (충돌 백업 병합 1건)',
        details: `[Trace=${batchTraceId}] 김보안 복구 완료`,
        source: repairRec.sourcePath,
        target: repairRec.targetPath,
        count: 1,
        repairEvidence: [
          {
            traceId: batchTraceId,
            certId: 'trace-cert-1',
            certName: '김보안',
            subjectDn: 'cn=김보안,ou=personal4IB,o=yessign,c=kr',
            issuer: '금융결제원 (yessign)',
            category: 'NPKI_BANK',
            issueType: 'BACKUP_TEMP',
            oidDetectionStage: 'OID_EXACT',
            matchedPolicyOid: '1.2.410.200005.1.1.1',
            detectedOids: ['1.2.410.200005.1.1.1'],
            oidVerificationLog: repairRec.summary,
            sourcePath: repairRec.sourcePath!,
            canonicalPath: repairRec.targetPath!,
            conflictStatus: 'CONFLICT_BACKUP_MERGE',
            plannedFiles: ['signCert.der', 'signPri.key'],
            sha256: 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb',
            quarantinedSource: true,
          },
        ],
      });

      const logs = getStoredActivityLogs();
      const auditEntry = logs.find(l => l.details.includes(batchTraceId));
      assert.ok(auditEntry);
      assert.equal(auditEntry.repairEvidence?.length, 1);
      assert.equal(auditEntry.repairEvidence?.[0].traceId, batchTraceId);
      assert.equal(auditEntry.repairEvidence?.[0].conflictStatus, 'CONFLICT_BACKUP_MERGE');
      assert.equal(auditEntry.repairEvidence?.[0].quarantinedSource, true);

      const snap = getEngineDebugSession();
      assert.equal(snap.oidVerificationLogs[0].traceId, gateTraceId);
      assert.equal(snap.oidVerificationLogs[1].traceId, batchTraceId);
      t.diagnostic(`TRACE_AUDIT_OK: batch=${batchTraceId}, gate=${gateTraceId}`);
    } finally {
      console.info = origInfo;
      console.warn = origWarn;
    }
  });
});


