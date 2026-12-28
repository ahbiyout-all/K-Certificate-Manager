import test from 'node:test';
import assert from 'node:assert/strict';
import type { CertificateItem, DiskDrive, RestoredTrashItem } from '../src/types.ts';
import type { RenewalInstitution } from '../src/data/renewalInstitutions.ts';
import {
  filterPhysicalDrivesOnly,
  isExcludedVirtualOrCloudDrive,
  isPcCertificate,
  isSameDriveSelfCopy,
  isUsbCertificate,
  sortDrivesByPriority,
} from '../src/utils/driveFilter.ts';
import {
  checkForAppUpdates,
  compareSemver,
  getEffectiveCurrentVersion,
} from '../src/utils/updateChecker.ts';
import {
  getVaultSecurityDiagnostics,
  loadProtectedRestoredItems,
  saveProtectedRestoredItems,
} from '../src/utils/protectedVaultStorage.ts';
import {
  exportInstitutionsJSON,
  getAllInstitutions,
  importInstitutionsJSON,
  matchCertToInstitution,
  resetAllInstitutionsToDefault,
  resetInstitution,
  sanitizeUrl,
  saveInstitution,
} from '../src/utils/renewalStore.ts';
import {
  buildTransferPlan,
  sanitizeTransferPathSegment,
} from '../src/utils/unifiedTransferEngine.ts';
import { APP_VERSION } from '../src/version.ts';

function withMockedLocalStorage(fn: (store: Map<string, string>) => Promise<void> | void): Promise<void> | void {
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
    const result = fn(store);
    if (result && typeof (result as Promise<void>).then === 'function') {
      return (result as Promise<void>).finally(restore);
    }
    restore();
    return;
  } catch (err) {
    restore();
    throw err;
  }
}

async function withMockedFetch(
  handler: (url: string, init?: RequestInit) => Promise<Response> | Response,
  fn: () => Promise<void>
): Promise<void> {
  const prevFetch = globalThis.fetch;
  globalThis.fetch = (async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.toString() : input.url;
    return handler(url, init);
  }) as typeof fetch;

  try {
    await fn();
  } finally {
    globalThis.fetch = prevFetch;
  }
}

function makeDrive(overrides: Partial<DiskDrive> = {}): DiskDrive {
  return {
    id: overrides.id ?? 'drv-e',
    letter: overrides.letter ?? 'E:',
    name: overrides.name ?? 'USB 플래시 드라이브',
    type: overrides.type ?? 'removable',
    busType: overrides.busType ?? 'USB',
    totalSpace: overrides.totalSpace ?? '32 GB',
    freeSpace: overrides.freeSpace ?? '24 GB',
    freePercentage: overrides.freePercentage ?? 75,
    targetFolderPath: overrides.targetFolderPath ?? 'E:\\NPKI',
    isRecommended: overrides.isRecommended ?? true,
    description: overrides.description ?? '이동식 USB 메모리',
    ...overrides,
  };
}

function makeCert(overrides: Partial<CertificateItem> = {}): CertificateItem {
  return {
    id: overrides.id ?? 'cert-p1-1',
    name: overrides.name ?? '홍길동',
    subjectDn: overrides.subjectDn ?? 'cn=홍길동(Hong)000001,ou=personal4IB,o=yessign,c=kr',
    category: overrides.category ?? 'NPKI_BANK',
    issuer: overrides.issuer ?? '금융결제원 (yessign)',
    policy: overrides.policy ?? '은행/신용카드/보험용 (개인)',
    serialNumber: overrides.serialNumber ?? 'ABCD1234',
    validFrom: overrides.validFrom ?? '2025-01-01',
    validTo: overrides.validTo ?? '2027-06-01',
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
      sha256: '1111222233334444555566667777888899990000aaaabbbbccccddddeeeeffff',
    },
    ...overrides,
  };
}

test('Phase1-T1: 드라이브 필터링이 CD-ROM·가상 디스크·클라우드 드라이브를 배제하고 물리/USB 디스크만 유지', () => {
  const physicalNvme = makeDrive({ id: 'c', letter: 'C:', name: 'Samsung 980 PRO', type: 'fixed', busType: 'NVMe', isNvme: true });
  const usbFlash = makeDrive({ id: 'e', letter: 'E:', name: 'SanDisk Ultra 3.0', type: 'removable', busType: 'USB', deviceKind: 'fast_usb' });
  const cdRom = makeDrive({ id: 'z', letter: 'Z:', name: 'DVD-RW 드라이브', type: 'cdrom', isCdRom: true, fileSystem: 'CDFS' });
  const virtualDisk = makeDrive({ id: 'v', letter: 'V:', name: 'ImDisk RAM Disk', type: 'fixed', busType: 'RAMDISK' });
  const cloudDrive = makeDrive({ id: 'g', letter: 'G:', name: 'Google Drive Stream', type: 'network', deviceKind: 'network' });
  const oneDrive = makeDrive({ id: 'o', letter: 'O:', name: 'OneDrive 개인', type: 'fixed', description: 'OneDrive Cloud Sync' });

  assert.equal(isExcludedVirtualOrCloudDrive(physicalNvme), false);
  assert.equal(isExcludedVirtualOrCloudDrive(usbFlash), false);
  assert.equal(isExcludedVirtualOrCloudDrive(cdRom), true);
  assert.equal(isExcludedVirtualOrCloudDrive(virtualDisk), true);
  assert.equal(isExcludedVirtualOrCloudDrive(cloudDrive), true);
  assert.equal(isExcludedVirtualOrCloudDrive(oneDrive), true);

  const filtered = filterPhysicalDrivesOnly([physicalNvme, cdRom, usbFlash, virtualDisk, cloudDrive, oneDrive]);
  assert.deepEqual(
    filtered.map(d => d.letter),
    ['C:', 'E:']
  );
});

test('Phase1-T2: 드라이브 정렬이 device_priority 및 drive_letter 모드별로 일관된 우선순위를 반환', () => {
  const cDrive = makeDrive({ id: 'c', letter: 'C:', name: '로컬 디스크', type: 'fixed', busType: 'NVMe' });
  const dDrive = makeDrive({ id: 'd', letter: 'D:', name: '보조 데이터 디스크', type: 'fixed', busType: 'SATA' });
  const usbFlash = makeDrive({ id: 'f', letter: 'F:', name: '일반 USB', type: 'removable', busType: 'USB', deviceKind: 'usb_flash' });
  const fastUsb = makeDrive({ id: 'h', letter: 'H:', name: 'SanDisk Ultra 3.0', type: 'removable', busType: 'USB', deviceKind: 'fast_usb' });
  const extSsd = makeDrive({ id: 'e', letter: 'E:', name: 'Samsung T7 SSD', type: 'fixed', busType: 'USB', deviceKind: 'external_ssd' });

  const byPriority = sortDrivesByPriority([cDrive, dDrive, extSsd, usbFlash, fastUsb], 'device_priority');
  assert.deepEqual(
    byPriority.map(d => d.letter),
    ['H:', 'F:', 'E:', 'D:', 'C:']
  );

  const byLetter = sortDrivesByPriority([hDriveOr(fastUsb), cDrive, extSsd, dDrive, usbFlash], 'drive_letter');
  assert.deepEqual(
    byLetter.map(d => d.letter),
    ['C:', 'D:', 'E:', 'F:', 'H:']
  );

  function hDriveOr(d: DiskDrive): DiskDrive {
    return d;
  }
});

test('Phase1-T3: 동일 드라이브 자가 복사 차단(isSameDriveSelfCopy)과 PC/USB 위치 판별 검증', () => {
  const pcCert = makeCert({
    sourceLocation: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동',
    sourceDrive: 'C: (로컬 디스크)',
  });
  const usbCert = makeCert({
    id: 'usb-1',
    sourceLocation: 'E:\\NPKI\\yessign\\USER\\cn=홍길동',
    sourceDrive: 'E: (이동식 USB)',
  });
  const dLocalCert = makeCert({
    id: 'd-local',
    sourceLocation: 'D:\\NPKI\\yessign\\USER\\cn=김철수',
    sourceDrive: 'D: (로컬 디스크)',
  });

  assert.equal(isSameDriveSelfCopy(usbCert, 'e:'), true);
  assert.equal(isSameDriveSelfCopy(usbCert, makeDrive({ letter: 'E:' })), true);
  assert.equal(isSameDriveSelfCopy(usbCert, 'G:'), false);
  assert.equal(isSameDriveSelfCopy(pcCert, 'C:'), true);
  assert.equal(isSameDriveSelfCopy(pcCert, 'E:'), false);

  assert.equal(isPcCertificate(pcCert), true);
  assert.equal(isUsbCertificate(pcCert), false);
  assert.equal(isPcCertificate(usbCert), false);
  assert.equal(isUsbCertificate(usbCert), true);
  assert.equal(isPcCertificate(dLocalCert), true);
});

test('Phase1-T4: Semver 비교기가 v 접두사, 4자리 버전, 프리릴리스 태그 우선순위를 정확히 계산', () => {
  assert.equal(compareSemver('v2.7.1', '2.7.1'), 0);
  assert.equal(compareSemver('2.7.1.0', '2.7.1'), 0);
  assert.equal(compareSemver('v2.8.0', '2.7.9'), 1);
  assert.equal(compareSemver('2.7.0', '2.7.1'), -1);
  assert.equal(compareSemver('2.7.1-rc.2', '2.7.1-beta.1'), 1);
  assert.equal(compareSemver('2.7.1', '2.7.1-rc.1'), 1);
  assert.equal(compareSemver('2.7.1-alpha.1', '2.7.1'), -1);
  assert.equal(compareSemver('', '1.0.0'), -1);
});

test('Phase1-T5: 3단계 GitHub 업데이트 확인기가 releases/latest → releases 목록 → tags 폴백 및 오프라인 폴백을 처리', async () => {
  // Tier 1 (/releases/latest) 성공 시 자산 크기 및 최신 버전 반환
  await withMockedFetch(async (url) => {
    if (url.includes('/releases/latest')) {
      return new Response(
        JSON.stringify({
          tag_name: 'v2.9.0',
          name: 'K-CertManager v2.9.0',
          body: '보안 패치',
          html_url: 'https://github.com/AhBiYout-all/K-Certificate-Manager/releases/tag/v2.9.0',
          prerelease: false,
          assets: [
            {
              name: 'kcert-manager-v2.9.0-setup.exe',
              size: 12345678,
              browser_download_url: 'https://example.com/setup.exe',
            },
          ],
        }),
        { status: 200, headers: { 'Content-Type': 'application/json' } }
      );
    }
    return new Response(null, { status: 404 });
  }, async () => {
    const info = await checkForAppUpdates('2.7.1');
    assert.equal(info.hasUpdate, true);
    assert.equal(info.latestVersion, '2.9.0');
    assert.equal(info.detectionSource, 'release_latest');
    assert.equal(info.assetName, 'kcert-manager-v2.9.0-setup.exe');
    assert.equal(info.assetSizeBytes, 12345678);
  });

  // Tier 1 404 -> Tier 2 (/releases)에서 draft 제외 후 최고 정식 릴리스 선택
  await withMockedFetch(async (url) => {
    if (url.includes('/releases/latest')) return new Response(null, { status: 404 });
    if (url.includes('/releases?')) {
      return new Response(
        JSON.stringify([
          { tag_name: 'v3.0.0', draft: true, prerelease: false },
          { tag_name: 'v2.8.5-rc.1', draft: false, prerelease: true },
          { tag_name: 'v2.8.2', draft: false, prerelease: false, name: 'v2.8.2 Stable', assets: [] },
        ]),
        { status: 200, headers: { 'Content-Type': 'application/json' } }
      );
    }
    return new Response(null, { status: 404 });
  }, async () => {
    const info = await checkForAppUpdates('2.7.1');
    assert.equal(info.hasUpdate, true);
    assert.equal(info.latestVersion, '2.8.2');
    assert.equal(info.detectionSource, 'releases_list');
    assert.equal(info.isPreRelease, false);
  });

  // Tier 1 & 2 실패 -> Tier 3 (/tags) 폴백 및 네트워크 오류 시 오프라인 폴백
  await withMockedFetch(async (url) => {
    if (url.includes('/tags?')) {
      return new Response(JSON.stringify([{ name: 'v2.7.0' }, { name: 'v2.8.0' }]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      });
    }
    return new Response(null, { status: 500 });
  }, async () => {
    const info = await checkForAppUpdates('2.7.1');
    assert.equal(info.hasUpdate, true);
    assert.equal(info.latestVersion, '2.8.0');
    assert.equal(info.detectionSource, 'git_tags');
  });
});

test('Phase1-T6: self-update 저장 버전 비교 및 getEffectiveCurrentVersion 동작 검증', () => {
  withMockedLocalStorage((store) => {
    assert.equal(getEffectiveCurrentVersion(), APP_VERSION);
    store.set('kcert_web_installed_version', '2.0.0');
    assert.equal(getEffectiveCurrentVersion(), APP_VERSION);
    store.set('kcert_web_installed_version', '2.9.5');
    assert.equal(getEffectiveCurrentVersion(), '2.9.5');
  });
});

test('Phase1-T7: 보호 복원 보관소가 UTF-8 한국어 데이터를 암호화 저장·로드하고 레거시 데이터를 자동 마이그레이션', async () => {
  await withMockedLocalStorage(async (store) => {
    const restored: RestoredTrashItem = {
      id: 'trash-kor-1',
      restoredAt: '2026-12-28T10:00:00.000Z',
      deleteReason: '만료 인증서 안전 정리 후 복원',
      cert: makeCert({ name: '김민수', sourceLocation: 'C:\\Users\\민수\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=김민수' }),
    };

    // 레거시 평문 JSON 데이터 시드
    store.set('kcert_restored_trash_items', JSON.stringify([restored]));

    const migrated = loadProtectedRestoredItems();
    assert.equal(migrated.length, 1);
    assert.equal(migrated[0].cert.name, '김민수');
    assert.equal(migrated[0].isZipEncrypted, true);
    assert.equal(store.get('kcert_restored_trash_items'), undefined);

    const rawCipher = store.get('kcert_protected_restored_vault_v1') || '';
    assert.ok(rawCipher.startsWith('KCERT_PROTECTED_VAULT_V2:'));
    assert.equal(rawCipher.includes('김민수'), false);

    const diagPass = await getVaultSecurityDiagnostics(migrated);
    assert.equal(diagPass.isSelfTestPassed, true);
    assert.equal(diagPass.itemCount, 1);

    // 건수 불일치 시 자가진단 실패 감지
    const diagFail = await getVaultSecurityDiagnostics([]);
    assert.equal(diagFail.isSelfTestPassed, false);

    // 재저장 후 정상 복구 확인
    saveProtectedRestoredItems([migrated[0], { ...migrated[0], id: 'trash-kor-2' }]);
    const reloaded = loadProtectedRestoredItems();
    assert.equal(reloaded.length, 2);
  });
});

test('Phase1-T8: URL 정화기가 위험 스킴을 차단하고 발급기관 저장소 CRUD·내보내기/가져오기·프로토타입 오염을 방어', () => {
  assert.equal(sanitizeUrl('javascript:alert(1)'), '');
  assert.equal(sanitizeUrl('DATA:text/html,<script>alert(1)</script>'), '');
  assert.equal(sanitizeUrl('vbscript:msgbox(1)'), '');
  assert.equal(sanitizeUrl('file:///C:/Windows/win.ini'), '');
  assert.equal(sanitizeUrl('blob:https://example.com/123'), '');
  assert.equal(sanitizeUrl('www.yessign.or.kr/renew'), 'https://www.yessign.or.kr/renew');

  withMockedLocalStorage(() => {
    resetAllInstitutionsToDefault();

    // 프로토타입 오염 키 차단
    saveInstitution({
      id: '__proto__',
      name: '오염 시도',
      shortName: '오염',
      orgCategory: 'OTHER',
      orgCategoryLabel: '기타',
      badgeColor: '',
      badgeBg: '',
      portalName: '포털',
      portalUrl: 'https://evil.example.com',
      menuGuide: '',
      callCenter: '',
      description: '',
    });
    assert.equal(getAllInstitutions().some(i => i.id === '__proto__'), false);

    // 사용자 정의 기관 추가 및 인증서 매칭 우선순위 검증
    const customInst: RenewalInstitution = {
      id: 'CUSTOM_TEST_ORG',
      name: '테스트공단 인증센터',
      shortName: '테스트공단',
      orgCategory: 'OTHER',
      orgCategoryLabel: '사용자 등록 기관',
      badgeColor: 'text-indigo-700',
      badgeBg: 'bg-indigo-50',
      portalName: '테스트공단 포털',
      portalUrl: 'cert.testorg.or.kr/renew',
      menuGuide: '인증서 갱신',
      callCenter: '1588-0000',
      description: '테스트용 기관',
      aliases: ['testorg', '테스트공단'],
      isCustom: true,
    };
    saveInstitution(customInst);

    const matched = matchCertToInstitution(
      makeCert({ issuer: '테스트공단 자체 CA', policy: '사내업무용' }),
      getAllInstitutions()
    );
    assert.equal(matched.id, 'CUSTOM_TEST_ORG');
    assert.equal(matched.portalUrl, 'https://cert.testorg.or.kr/renew');

    const exportedJson = exportInstitutionsJSON();
    resetInstitution('CUSTOM_TEST_ORG');
    assert.equal(getAllInstitutions().some(i => i.id === 'CUSTOM_TEST_ORG'), false);

    const importRes = importInstitutionsJSON(exportedJson);
    assert.equal(importRes.success, true);
    assert.ok(importRes.count > 0);
    assert.equal(getAllInstitutions().some(i => i.id === 'CUSTOM_TEST_ORG'), true);
  });
});

test('Phase1-T9: 통합 전송 계획(buildTransferPlan)이 자가복사, 배치 중복, 덮어쓰기, 백업보존, 건너뛰기를 정확히 분류', () => {
  const pcCertNew = makeCert({
    id: 'pc-new',
    name: '김신규',
    subjectDn: 'cn=김신규,ou=personal4IB,o=yessign,c=kr',
    serialNumber: 'NEW-0001',
    sourceLocation: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=김신규',
    sourceDrive: 'C:',
    files: {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      certSize: 2048,
      keySize: 1536,
      sha256: 'aaaa1111bbbb2222cccc3333dddd4444eeee5555ffff66667777888899990000',
    },
  });
  const pcCertDup1 = makeCert({
    id: 'pc-dup-1',
    name: '이중복',
    subjectDn: 'cn=이중복,ou=personal4IB,o=yessign,c=kr',
    sourceLocation: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=이중복',
    sourceDrive: 'C:',
  });
  const pcCertDup2 = makeCert({
    id: 'pc-dup-2',
    name: '이중복',
    subjectDn: 'cn=이중복,ou=personal4IB,o=yessign,c=kr',
    sourceLocation: 'D:\\NPKI\\yessign\\USER\\cn=이중복',
    sourceDrive: 'D:',
  });
  const alreadyOnE = makeCert({
    id: 'e-self',
    name: '박자기',
    subjectDn: 'cn=박자기,ou=personal4IB,o=yessign,c=kr',
    sourceLocation: 'E:\\NPKI\\yessign\\USER\\cn=박자기',
    sourceDrive: 'E: (이동식 USB)',
  });
  const existingOnE = makeCert({
    id: 'e-existing',
    name: '이중복',
    subjectDn: 'cn=이중복,ou=personal4IB,o=yessign,c=kr',
    sourceLocation: 'E:\\NPKI\\yessign\\USER\\cn=이중복',
    sourceDrive: 'E: (이동식 USB)',
    validTo: '2026-01-01',
    files: {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      certSize: 2048,
      keySize: 1536,
      sha256: '9999999999999999999999999999999999999999999999999999999999999999',
    },
  });

  const targetE = makeDrive({ letter: 'E:', type: 'removable', busType: 'USB' });

  const purePcPlan = buildTransferPlan({
    sources: [pcCertNew, pcCertDup1, pcCertDup2],
    targetDrive: targetE,
    existingCertificates: [existingOnE],
    conflictStrategy: 'overwrite',
    includeManifest: true,
  });

  assert.equal(purePcPlan.direction, 'PC_TO_USB');
  assert.equal(purePcPlan.summary.copyNewCount, 1);
  assert.equal(purePcPlan.summary.overwriteCount, 1);
  assert.equal(purePcPlan.summary.skippedBatchDuplicateCount, 1);
  assert.equal(purePcPlan.summary.executableCount, 2);
  // 2개 실행 인증서 * 2파일(der+key) + 매니페스트 2파일 = 6
  assert.equal(purePcPlan.summary.estimatedFileCount, 6);

  const mixedWithSelfCopy = buildTransferPlan({
    sources: [pcCertNew, pcCertDup1, pcCertDup2, alreadyOnE],
    targetDrive: targetE,
    existingCertificates: [existingOnE],
    conflictStrategy: 'overwrite',
    includeManifest: true,
  });

  assert.equal(mixedWithSelfCopy.direction, 'USB_TO_USB');
  assert.equal(mixedWithSelfCopy.summary.skippedSelfCopyCount, 1);
  assert.equal(mixedWithSelfCopy.summary.executableCount, 2);

  const planSkip = buildTransferPlan({
    sources: [pcCertDup1],
    targetDrive: targetE,
    existingCertificates: [existingOnE],
    conflictStrategy: 'skip',
  });
  assert.equal(planSkip.items[0].action, 'SKIP_DUPLICATE_CONFLICT');
  assert.equal(planSkip.summary.executableCount, 0);

  const planArchive = buildTransferPlan({
    sources: [pcCertDup1],
    targetDrive: targetE,
    existingCertificates: [existingOnE],
    conflictStrategy: 'rename',
  });
  assert.equal(planArchive.items[0].action, 'ARCHIVE_AND_COPY');
  assert.equal(planArchive.summary.archiveCount, 1);
});

test('Phase1-T10: 전송 경로 세그먼트 정화기가 상위 디렉터리 이동(..) 및 예약 문자를 제거', () => {
  assert.equal(sanitizeTransferPathSegment('..\\..\\Windows\\System32'), '____Windows_System32');
  assert.equal(sanitizeTransferPathSegment('홍길동:테스트*?<>|'), '홍길동_테스트_____');
  assert.equal(sanitizeTransferPathSegment('   .   '), 'CertUser');
  assert.equal(sanitizeTransferPathSegment('   '), 'CertUser');
  assert.equal(sanitizeTransferPathSegment('...'), '_');
});
