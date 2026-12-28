import test from 'node:test';
import assert from 'node:assert/strict';
import type { CertificateItem, DiskDrive } from '../src/types.ts';
import {
  classifyCryptoPosture,
  encodeDerOid,
  extractDerValidityDates,
  extractX509CryptoInfo,
  getCryptoPostureMeta,
  isCertificateExpired,
} from '../src/utils/certParser.ts';
import {
  analyzeCertLocationMismatch,
  isNonStandardForCertificate,
} from '../src/utils/certPathUtils.ts';
import {
  copyCertificatesToDisk,
  detectDuplicateCertificates,
  getStandardDirectoryPath,
} from '../src/utils/backupService.ts';
import {
  buildTransferPlan,
  executeTransferPlan,
} from '../src/utils/unifiedTransferEngine.ts';
import {
  classifyUsbIoError,
  clearWmiQueryLogs,
  detectUnrecognizedUsbReasons,
  executeUsbOperationWithRetry,
  exportWmiDiagnosticLogAsText,
  getActiveDrives,
  getAvailableUsbCertificates,
  getWindowsWmiDiagnosticReports,
  runInteractiveUsbDiagnostic,
  setActiveDrives,
  simulateUsbMount,
  simulateUsbUnmount,
  type UsbDetectedCert,
} from '../src/utils/usbToPcService.ts';
import {
  formatUserErrorMessage,
  parseUserFriendlyError,
} from '../src/utils/userFriendlyError.ts';
import {
  getEngineDebugSession,
  resetEngineDebugSession,
} from '../src/utils/engineDebug.ts';

function withMockedLocalStorage(fn: () => Promise<void> | void): Promise<void> | void {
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
    configurable: true,
    writable: true,
    value: mockStorage,
  });

  const restore = () => {
    if (prevDescriptor) {
      Object.defineProperty(globalThis, 'localStorage', prevDescriptor);
    } else {
      delete (globalThis as Record<string, unknown>).localStorage;
    }
  };

  try {
    const res = fn();
    if (res && typeof (res as Promise<void>).then === 'function') {
      return (res as Promise<void>).finally(restore);
    }
    restore();
    return;
  } catch (err) {
    restore();
    throw err;
  }
}

function derTlv(tag: number, content: Uint8Array): Uint8Array {
  const len = content.length;
  let lenBytes: number[];
  if (len < 0x80) {
    lenBytes = [len];
  } else if (len <= 0xff) {
    lenBytes = [0x81, len];
  } else {
    lenBytes = [0x82, (len >> 8) & 0xff, len & 0xff];
  }
  const out = new Uint8Array(1 + lenBytes.length + len);
  out[0] = tag;
  out.set(lenBytes, 1);
  out.set(content, 1 + lenBytes.length);
  return out;
}

function concatBytes(...parts: Uint8Array[]): Uint8Array {
  const total = parts.reduce((sum, p) => sum + p.length, 0);
  const out = new Uint8Array(total);
  let offset = 0;
  for (const p of parts) {
    out.set(p, offset);
    offset += p.length;
  }
  return out;
}

function buildSyntheticX509Der(options: {
  sigAlgOid: string;
  keyAlgOid: string;
  ecCurveOid?: string;
  rsaBitLength?: number;
  notBeforeUtc?: string;
  notAfterUtc?: string;
}): Uint8Array {
  const sigAlgSeq = derTlv(0x30, derTlv(0x06, encodeDerOid(options.sigAlgOid)));
  const versionCtx = derTlv(0xa0, derTlv(0x02, new Uint8Array([0x02])));
  const serial = derTlv(0x02, new Uint8Array([0x01, 0x02]));
  const issuer = derTlv(0x30, new Uint8Array(0));
  const enc = new TextEncoder();
  const nb = derTlv(0x17, enc.encode(options.notBeforeUtc || '250101000000Z'));
  const na = derTlv(0x17, enc.encode(options.notAfterUtc || '281231235959Z'));
  const validity = derTlv(0x30, concatBytes(nb, na));
  const subject = derTlv(0x30, new Uint8Array(0));

  let algSeq: Uint8Array;
  let pubKeyBitStr: Uint8Array;
  if (options.keyAlgOid === '1.2.840.10045.2.1') {
    algSeq = derTlv(
      0x30,
      concatBytes(
        derTlv(0x06, encodeDerOid(options.keyAlgOid)),
        derTlv(0x06, encodeDerOid(options.ecCurveOid || '1.2.840.10045.3.1.7'))
      )
    );
    pubKeyBitStr = derTlv(0x03, new Uint8Array([0x00, 0x04, ...new Array(64).fill(0x11)]));
  } else {
    algSeq = derTlv(0x30, derTlv(0x06, encodeDerOid(options.keyAlgOid)));
    const bits = options.rsaBitLength || 2048;
    const modByteLen = Math.ceil(bits / 8);
    const modBytes = new Uint8Array(1 + modByteLen);
    // Leading zero for positive ASN.1 INTEGER + MSB 1 at index 1 so bitLength equals exact bits
    modBytes[0] = 0x00;
    modBytes[1] = 0x80;
    const rsaPubSeq = derTlv(
      0x30,
      concatBytes(derTlv(0x02, modBytes), derTlv(0x02, new Uint8Array([0x01, 0x00, 0x01])))
    );
    pubKeyBitStr = derTlv(0x03, concatBytes(new Uint8Array([0x00]), rsaPubSeq));
  }

  const spki = derTlv(0x30, concatBytes(algSeq, pubKeyBitStr));
  const tbs = derTlv(0x30, concatBytes(versionCtx, serial, sigAlgSeq, issuer, validity, subject, spki));
  const signatureBitStr = derTlv(0x03, new Uint8Array([0x00, 0xaa, 0xbb]));
  return derTlv(0x30, concatBytes(tbs, sigAlgSeq, signatureBitStr));
}

function makeDrive(overrides: Partial<DiskDrive> = {}): DiskDrive {
  return {
    id: overrides.id ?? 'drv-e',
    letter: overrides.letter ?? 'E:',
    name: overrides.name ?? 'USB 플래시 메모리',
    type: overrides.type ?? 'removable',
    busType: overrides.busType ?? 'USB',
    totalSpace: overrides.totalSpace ?? '32 GB',
    freeSpace: overrides.freeSpace ?? '20 GB',
    freePercentage: overrides.freePercentage ?? 62,
    targetFolderPath: overrides.targetFolderPath ?? 'E:\\NPKI',
    isRecommended: overrides.isRecommended ?? true,
    description: overrides.description ?? '이동식 USB 디스크',
    ...overrides,
  };
}

function makeCert(overrides: Partial<CertificateItem> = {}): CertificateItem {
  return {
    id: overrides.id ?? 'cert-e2-1',
    name: overrides.name ?? '홍길동',
    subjectDn: overrides.subjectDn ?? 'cn=홍길동(Hong)000001,ou=personal4IB,o=yessign,c=kr',
    category: overrides.category ?? 'NPKI_BANK',
    issuer: overrides.issuer ?? '금융결제원 (yessign)',
    policy: overrides.policy ?? '은행/신용카드/보험용 (개인)',
    serialNumber: overrides.serialNumber ?? 'EF012345',
    validFrom: overrides.validFrom ?? '2025-01-01',
    validTo: overrides.validTo ?? '2028-01-01',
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
      sha256: 'deadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeef',
    },
    ...overrides,
  };
}

test('Phase2-E1: 사용자 친화적 오류 파서가 8종 I/O 및 권한 오류를 한국어 카테고리로 정확히 분류', () => {
  const aborted = parseUserFriendlyError(Object.assign(new Error('The user aborted a request'), { name: 'AbortError' }), 'USB 복사');
  assert.equal(aborted.category, 'ABORTED');
  assert.ok(aborted.fullDisplay.includes('[USB 복사]'));

  const perm = parseUserFriendlyError(Object.assign(new Error('Permission denied'), { name: 'NotAllowedError' }));
  assert.equal(perm.category, 'PERMISSION_DENIED');

  const wp = parseUserFriendlyError(new Error('The media is write-protected (Read-only)'));
  assert.equal(wp.category, 'WRITE_PROTECTED');

  const full = parseUserFriendlyError(Object.assign(new Error('disk full'), { name: 'QuotaExceededError' }));
  assert.equal(full.category, 'DISK_FULL');

  const io = parseUserFriendlyError(new Error('Device disconnected during I/O transfer'));
  assert.equal(io.category, 'DISCONNECTED');

  const locked = parseUserFriendlyError(new Error('File is used by another process (sharing violation)'));
  assert.equal(locked.category, 'FILE_LOCKED');

  const corrupt = parseUserFriendlyError(new Error('Invalid ASN1 structure in PKCS header'));
  assert.equal(corrupt.category, 'CORRUPTED');

  const unknown = parseUserFriendlyError(null);
  assert.equal(unknown.category, 'GENERAL');
  assert.ok(formatUserErrorMessage(new Error('unexpected failure'), '백업').startsWith('[백업]'));
});

test('Phase2-E2: 2027 KISA 암호 강도 판정(classifyCryptoPosture) 및 메타 배지 분류 검증', () => {
  assert.equal(classifyCryptoPosture('RSA', 1024, 'sha256WithRSAEncryption'), 'legacy_weak');
  assert.equal(classifyCryptoPosture('RSA', 2048, 'sha1WithRSAEncryption'), 'legacy_weak');
  assert.equal(classifyCryptoPosture('RSA', 2048, 'sha256WithRSAEncryption'), 'standard_2048_transition');
  assert.equal(classifyCryptoPosture('RSA', 3072, 'sha256WithRSAEncryption'), 'recommended_3072');
  assert.equal(classifyCryptoPosture('ECDSA', 256, 'ecdsa-with-SHA256'), 'recommended_3072');
  assert.equal(classifyCryptoPosture('ECDSA', 192, 'ecdsa-with-SHA256'), 'legacy_weak');

  const meta3072 = getCryptoPostureMeta({ keyAlgorithm: 'RSA', keyBitLength: 3072, signatureAlgorithm: 'sha256WithRSAEncryption' });
  assert.equal(meta3072.posture, 'recommended_3072');
  assert.ok(meta3072.badgeText.includes('차세대 규격 충족'));
});

test('Phase2-E3: 합성 X.509 DER 바이너리에서 RSA-3072 · ECDSA P-256 공개키 비트 길이 및 UTCTime 유효기간 추출', () => {
  const rsa3072Der = buildSyntheticX509Der({
    sigAlgOid: '1.2.840.113549.1.1.11',
    keyAlgOid: '1.2.840.113549.1.1.1',
    rsaBitLength: 3072,
    notBeforeUtc: '260101000000Z',
    notAfterUtc: '291231235959Z',
  });
  const rsaInfo = extractX509CryptoInfo(rsa3072Der);
  assert.equal(rsaInfo.keyAlgorithm, 'RSA');
  assert.equal(rsaInfo.keyBitLength, 3072);
  assert.equal(rsaInfo.signatureAlgorithm, 'sha256WithRSAEncryption');
  assert.equal(rsaInfo.cryptoPosture, 'recommended_3072');

  const dates = extractDerValidityDates(rsa3072Der);
  assert.equal(dates.validFrom, '2026-01-01');
  assert.equal(dates.validTo, '2029-12-31');

  const ecdsaDer = buildSyntheticX509Der({
    sigAlgOid: '1.2.840.10045.4.3.2',
    keyAlgOid: '1.2.840.10045.2.1',
    ecCurveOid: '1.2.840.10045.3.1.7',
  });
  const ecInfo = extractX509CryptoInfo(ecdsaDer);
  assert.equal(ecInfo.keyAlgorithm, 'ECDSA');
  assert.equal(ecInfo.keyBitLength, 256);
  assert.equal(ecInfo.signatureAlgorithm, 'ecdsa-with-SHA256');
  assert.equal(ecInfo.cryptoPosture, 'recommended_3072');

  assert.equal(isCertificateExpired(makeCert({ status: 'expired', daysRemaining: -1 })), true);
  assert.equal(isCertificateExpired(makeCert({ status: 'valid', validTo: '2099-12-31', daysRemaining: 500 })), false);
});

test('Phase2-E4: executeTransferPlan이 MEMORY_SYNC 및 FILE_SYSTEM_STREAM 모드에서 KM 4파일 카운트·진행률·엔진세션 완료를 보장', async () => {
  resetEngineDebugSession();
  const gpkiCert = makeCert({
    id: 'gpki-km-1',
    name: '김공무',
    category: 'GPKI_GOV',
    issuer: '행정전자서명인증센터(GPKI)',
    subjectDn: 'cn=김공무(Kim)0001,ou=행안부,o=Government of Korea,c=kr',
    sourceLocation: 'C:\\GPKI\\Certificate\\class2\\cn=김공무(Kim)0001',
    sourceDrive: 'C:',
    files: {
      certName: 'SignCert.der',
      keyName: 'SignPri.key',
      kmCertName: 'kmCert.der',
      kmKeyName: 'kmPri.key',
      hasKey: true,
      certSize: 2048,
      keySize: 1536,
      certData: new Uint8Array([0x30, 0x82, 0x01, 0x00]),
      keyData: new Uint8Array([0x30, 0x82, 0x00, 0x80]),
      sha256: 'abc123def4567890abc123def4567890abc123def4567890abc123def4567890',
    },
  });

  const targetE = makeDrive({ letter: 'E:', type: 'removable', busType: 'USB' });
  const plan = buildTransferPlan({
    sources: [gpkiCert],
    targetDrive: targetE,
    includeManifest: true,
  });

  const progressEvents: number[] = [];
  const resMem = await executeTransferPlan(plan, {
    onProgress: p => progressEvents.push(p),
  });
  assert.equal(resMem.success, true);
  assert.equal(resMem.executedCount, 1);
  // KM 4종 + 매니페스트 2파일 = 6
  assert.equal(resMem.totalFilesCopied, 6);
  assert.deepEqual(progressEvents, [40, 85, 100]);
  assert.equal(getEngineDebugSession().status, 'COMPLETED');

  // FILE_SYSTEM_STREAM 직접 디스크 기록 시 skipped/archived 전달 확인
  const capturedWriterCalls: Array<{ count: number; skipped?: string[]; archived?: string[] }> = [];
  const resFs = await executeTransferPlan(plan, {
    writeDirectToDisk: true,
    dirHandle: { name: 'E:\\' },
    directoryWriter: async (certs, _handle, opts) => {
      capturedWriterCalls.push({
        count: certs.length,
        skipped: opts?.skippedCertIds,
        archived: opts?.archivedCertIds,
      });
      return { success: true, count: 4 };
    },
  });
  assert.equal(resFs.success, true);
  assert.equal(capturedWriterCalls.length, 1);
  assert.equal(capturedWriterCalls[0].count, 1);
});

test('Phase2-E5: executeTransferPlan에서 직접 디스크 쓰기 실패 시 엔진 세션을 FAILED로 전환하고 예외 전파', async () => {
  resetEngineDebugSession();
  const plan = buildTransferPlan({
    sources: [makeCert({ id: 'fail-cert' })],
    targetDrive: makeDrive({ letter: 'E:' }),
  });

  await assert.rejects(
    executeTransferPlan(plan, {
      writeDirectToDisk: true,
      dirHandle: { name: 'E:\\' },
      directoryWriter: async () => ({ success: false, count: 0, error: 'Write-Protected Error' }),
    }),
    /Write-Protected Error/
  );
  assert.equal(getEngineDebugSession().status, 'ERROR');
});

test('Phase2-E6: USB → PC 역방향 전송 시 perItemDecisions(overwrite/skip/archive_old) 및 대상 경로 생성 검증', async () => {
  const usbA: UsbDetectedCert = {
    id: 'usb-a',
    name: '박가져오기',
    subjectDn: 'cn=박가져오기,ou=personal4IB,o=yessign,c=kr',
    category: 'NPKI_BANK',
    issuer: '금융결제원(yessign)',
    policy: '은행/신용카드/보험용 (개인)',
    serialNumber: 'AAA111',
    validFrom: '2026-01-01',
    validTo: '2028-01-01',
    status: 'valid',
    daysRemaining: 400,
    usbPath: 'E:\\NPKI\\yessign\\USER\\cn=박가져오기',
    usbDriveLetter: 'E:',
    files: { certName: 'signCert.der', keyName: 'signPri.key', hasKey: true, sha256: '1111111111111111' },
  };
  const usbB: UsbDetectedCert = {
    ...usbA,
    id: 'usb-b',
    name: '이건너뛰기',
    subjectDn: 'cn=이건너뛰기,ou=personal4IB,o=yessign,c=kr',
    serialNumber: 'BBB222',
    usbPath: 'E:\\NPKI\\yessign\\USER\\cn=이건너뛰기',
    files: { certName: 'signCert.der', keyName: 'signPri.key', hasKey: true, sha256: '2222222222222222' },
  };

  const existingPcA = makeCert({
    id: 'pc-a',
    name: '박가져오기',
    subjectDn: 'cn=박가져오기,ou=personal4IB,o=yessign,c=kr',
    serialNumber: 'AAA111',
    sourceLocation: 'C:\\Users\\Alice\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=박가져오기',
    sourceDrive: 'C: (로컬 디스크)',
  });
  const existingPcB = makeCert({
    id: 'pc-b',
    name: '이건너뛰기',
    subjectDn: 'cn=이건너뛰기,ou=personal4IB,o=yessign,c=kr',
    serialNumber: 'BBB222',
    sourceLocation: 'C:\\Users\\Alice\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=이건너뛰기',
    sourceDrive: 'C: (로컬 디스크)',
  });

  const plan = buildTransferPlan({
    sources: [usbA, usbB],
    targetDrive: { driveLetter: 'C:', isRemovable: false, isSystemDrive: true, targetUsername: 'Alice' },
    existingCertificates: [existingPcA, existingPcB],
    perItemDecisions: {
      'usb-a': 'archive_old',
      'usb-b': 'skip',
    },
  });

  assert.equal(plan.direction, 'USB_TO_PC');
  assert.equal(plan.items[0].action, 'ARCHIVE_AND_COPY');
  assert.ok(plan.items[0].destinationFullPath.includes('C:\\Users\\Alice\\AppData\\LocalLow\\NPKI\\yessign\\USER\\'));
  assert.ok(plan.items[0].destinationFullPath.includes('_복사본_'));
  assert.equal(plan.items[1].action, 'SKIP_DUPLICATE_CONFLICT');

  const execRes = await executeTransferPlan(plan);
  assert.equal(execRes.executedCount, 1);
  assert.equal(execRes.skippedCount, 1);
  assert.equal(execRes.resultCertificates[0].isRemovableMedia, false);
});

test('Phase2-E7: backupService 위임 함수(detectDuplicateCertificates · getStandardDirectoryPath · copyCertificatesToDisk) 검증', async () => {
  const srcCert = makeCert({ id: 'b-src', name: '최백업', subjectDn: 'cn=최백업,ou=personal4IB,o=KICA,c=kr', issuer: '한국정보인증(KICA)' });
  assert.equal(getStandardDirectoryPath(srcCert), 'NPKI/KICA/USER/cn=최백업,ou=personal4IB,o=KICA,c=kr');

  const existingUsb = makeCert({
    id: 'b-usb',
    name: '최백업',
    subjectDn: 'cn=최백업,ou=personal4IB,o=KICA,c=kr',
    issuer: '한국정보인증(KICA)',
    sourceLocation: 'E:\\NPKI\\KICA\\USER\\cn=최백업,ou=personal4IB,o=KICA,c=kr',
    sourceDrive: 'E: (이동식 USB)',
  });
  const targetE = makeDrive({ letter: 'E:' });

  const dup = detectDuplicateCertificates([srcCert], [existingUsb], targetE);
  assert.equal(dup.hasDuplicates, true);
  assert.equal(dup.conflicts.length, 1);

  const backupRes = await copyCertificatesToDisk([srcCert], targetE, {
    includeManifest: false,
    duplicateHandlingMode: 'skip',
    existingCertificates: [existingUsb],
  });
  assert.equal(backupRes.success, true);
  assert.equal(backupRes.totalCertificates, 0);
  assert.equal(backupRes.skippedCount, 1);
});

test('Phase2-E8: USB WMI 진단 보고서, 미인식 원인 분석 및 가상 USB 마운트/해제 상태 동기화', async () => {
  const originalDrives = getActiveDrives();
  await withMockedLocalStorage(async () => {
    try {
      clearWmiQueryLogs();
      const lockedUsb = makeDrive({ id: 'u-ro', letter: 'F:', name: 'Locked USB', isWritable: false, fileSystem: 'exFAT' });
      const fixedSsd = makeDrive({ id: 'u-ssd', letter: 'H:', name: 'SanDisk Extreme SSD', type: 'fixed', busType: 'USB', deviceKind: 'external_ssd' });
      const noLetter = makeDrive({ id: 'u-nl', letter: 'I:', name: 'Unmounted USB', hasDriveLetter: false });

      setActiveDrives([lockedUsb, fixedSsd, noLetter]);
      const reports = getWindowsWmiDiagnosticReports([lockedUsb, fixedSsd, noLetter]);
      assert.equal(reports.find(r => r.driveLetter === 'F:')?.mountStatus, 'READ_ONLY');
      assert.equal(reports.find(r => r.driveLetter === 'H:')?.mountStatus, 'MOUNTED');
      assert.equal(reports.find(r => r.driveLetter === 'I:')?.mountStatus, 'NO_LETTER');

      const roReasons = detectUnrecognizedUsbReasons(lockedUsb);
      assert.ok(roReasons.some(r => r.severity === 'high' && r.reason.includes('읽기 전용')));
      assert.ok(roReasons.some(r => r.reason.includes('exFAT')));

      const diag = await runInteractiveUsbDiagnostic();
      assert.equal(diag.success, true);
      assert.ok(diag.logs.length >= 3);
      const logTxt = exportWmiDiagnosticLogAsText([lockedUsb, fixedSsd]);
      assert.ok(logTxt.includes('Volume Serial Number'));
      assert.ok(logTxt.includes('WMI QUERY AUDIT LOGS'));

      const mounted = simulateUsbMount({ letter: 'K:', name: 'Test Virtual USB' });
      assert.equal(mounted.letter, 'K:');
      assert.ok(getAvailableUsbCertificates(getActiveDrives(), 'K:').length >= 1);
      assert.equal(simulateUsbUnmount('K:'), true);
      assert.equal(simulateUsbUnmount('MISSING:'), false);
    } finally {
      setActiveDrives(originalDrives);
      clearWmiQueryLogs();
    }
  });
});

test('Phase2-E9: USB I/O 자동 재시도 엔진이 일시 오류 복구·사용자 취소 즉시 중단·최대 횟수 초과 실패를 정확히 처리', async () => {
  assert.equal(classifyUsbIoError(Object.assign(new Error('aborted'), { name: 'AbortError' })).isTransient, false);
  assert.equal(classifyUsbIoError(new Error('EBUSY: resource locked')).isTransient, true);

  // 2회 일시적 실패 후 3회차 성공 복구
  const retryEvents: number[] = [];
  const recovered = await executeUsbOperationWithRetry(
    'USB_WRITE_TEST',
    async (attempt) => `OK_AT_${attempt}`,
    {
      maxAttempts: 3,
      initialDelayMs: 5,
      simulateTransientErrorAttempts: 2,
      onRetryAttempt: info => retryEvents.push(info.attempt),
    }
  );
  assert.equal(recovered.success, true);
  assert.equal(recovered.retried, true);
  assert.equal(recovered.attemptsUsed, 3);
  assert.equal(recovered.data, 'OK_AT_3');
  assert.deepEqual(retryEvents, [1, 2]);

  // AbortError 발생 시 재시도 없이 즉시 종료
  let callCount = 0;
  const aborted = await executeUsbOperationWithRetry(
    'USB_ABORT_TEST',
    async () => {
      callCount++;
      throw Object.assign(new Error('User aborted'), { name: 'AbortError' });
    },
    { maxAttempts: 3, initialDelayMs: 5 }
  );
  assert.equal(aborted.success, false);
  assert.equal(callCount, 1);
  assert.equal(aborted.attemptsUsed, 1);

  // 최대 시도 초과 시 최종 실패
  const exhausted = await executeUsbOperationWithRetry(
    'USB_EXHAUST_TEST',
    async () => {
      throw new Error('EIO hardware timeout');
    },
    { maxAttempts: 2, initialDelayMs: 5 }
  );
  assert.equal(exhausted.success, false);
  assert.equal(exhausted.attemptsUsed, 2);
});

test('Phase2-E10: certPathUtils가 중첩 폴더·LocalLow\\GPKI·백업 폴더·체계 불일치·계층 오류 5종과 정위치를 판별', () => {
  const nested = analyzeCertLocationMismatch({
    sourceLocation: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\NPKI\\yessign\\USER\\cn=홍길동',
    category: 'NPKI_BANK',
  });
  assert.equal(nested.issueType, 'NESTED_FOLDER');
  assert.equal(isNonStandardForCertificate({ sourceLocation: 'C:\\GPKI\\GPKI\\Certificate\\class2\\cn=홍길동' }), true);

  const localLowGpki = analyzeCertLocationMismatch({
    sourceLocation: 'C:\\Users\\Admin\\AppData\\LocalLow\\GPKI\\Certificate\\class2\\cn=김공무',
    category: 'GPKI_GOV',
  });
  assert.equal(localLowGpki.issueType, 'LOCALLOW_GPKI');

  const backupFolder = analyzeCertLocationMismatch({
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\인증서백업\\NPKI\\yessign\\USER\\cn=홍길동',
    category: 'NPKI_BANK',
  });
  assert.equal(backupFolder.issueType, 'BACKUP_TEMP');

  const sysMismatch = analyzeCertLocationMismatch({
    sourceLocation: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=김공무',
    category: 'GPKI_GOV',
  });
  assert.equal(sysMismatch.issueType, 'SYSTEM_MISMATCH');

  const tierMismatch = analyzeCertLocationMismatch({
    sourceLocation: 'C:\\GPKI\\Certificate\\class2\\cn=001경기도청001',
    category: 'GPKI_GOV',
    isInstitutional: true,
  });
  assert.equal(tierMismatch.issueType, 'TIER_MISMATCH');

  const validGpki = analyzeCertLocationMismatch({
    sourceLocation: 'C:\\GPKI\\Certificate\\class2\\cn=김공무(Kim)0001',
    category: 'GPKI_GOV',
    subjectDn: 'cn=김공무(Kim)0001,ou=행안부,o=Government of Korea,c=kr',
    policy: '행정업무용 (공무원)',
  });
  assert.equal(validGpki.isStandard, true);
});
