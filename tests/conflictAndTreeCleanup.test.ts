import test from 'node:test';
import assert from 'node:assert/strict';
import type { CertificateItem } from '../src/types.ts';
import {
  analyzePathRepairs,
  buildInteractiveConflictItems,
  findExistingCertificateAtCanonicalPath,
  type PathRepairCandidate,
} from '../src/utils/certDiagnostics.ts';
import {
  collectVacatedShellDirectories,
  executeVirtualFolderCleanup,
  isProtectedCertRoot,
  isSafeTempArtifact,
  scanVirtualFolderTree,
  type VirtualFolderCleanupState,
} from '../src/utils/folderTreeCleanup.ts';

function makeCert(overrides: Partial<CertificateItem> = {}): CertificateItem {
  return {
    id: overrides.id ?? 'cert-1',
    name: overrides.name ?? '홍길동',
    subjectDn: overrides.subjectDn ?? 'cn=홍길동(Hong)000001,ou=personal4IB,o=yessign,c=kr',
    category: overrides.category ?? 'NPKI_BANK',
    issuer: overrides.issuer ?? '금융결제원 (yessign)',
    policy: overrides.policy ?? '은행/신용카드/보험용 (개인)',
    serialNumber: overrides.serialNumber ?? '1234ABCD',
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

test('findExistingCertificateAtCanonicalPath & buildInteractiveConflictItems distinguish identical vs differing vs clean targets', () => {
  const canonicalPath = 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=홍길동';
  const existing = makeCert({
    id: 'std-1',
    sourceLocation: canonicalPath,
    files: {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      certSize: 2048,
      keySize: 1536,
      sha256: '1111111111111111111111111111111111111111111111111111111111111111',
    },
  });

  const identicalNonStd = makeCert({
    id: 'dup-1',
    name: '홍길동',
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\BACKUP\\NPKI\\yessign\\USER\\cn=홍길동',
    isCustomPath: true,
    files: { ...existing.files },
  });

  const differingNonStd = makeCert({
    id: 'diff-1',
    name: '홍길동',
    serialNumber: '9999ZZZZ',
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\OLD\\cn=홍길동',
    isCustomPath: true,
    files: {
      certName: 'signCert.der',
      keyName: 'signPri.key',
      hasKey: true,
      certSize: 2100,
      keySize: 1600,
      sha256: '2222222222222222222222222222222222222222222222222222222222222222',
    },
  });

  const cleanNonStd = makeCert({
    id: 'clean-1',
    name: '이순신',
    subjectDn: 'cn=이순신(Lee)000002,ou=personal4IB,o=yessign,c=kr',
    sourceLocation: 'C:\\Users\\Admin\\Desktop\\TEMP\\cn=이순신',
    isCustomPath: true,
    serialNumber: '5555EEEE',
  });

  const allCerts = [existing, identicalNonStd, differingNonStd, cleanNonStd];

  // Case-insensitive & trailing-slash normalized lookup
  const found = findExistingCertificateAtCanonicalPath(
    identicalNonStd,
    canonicalPath.toLowerCase() + '\\',
    allCerts
  );
  assert.equal(found?.id, 'std-1');

  const notFound = findExistingCertificateAtCanonicalPath(
    cleanNonStd,
    'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=이순신',
    allCerts
  );
  assert.equal(notFound, undefined);

  const candidates: PathRepairCandidate[] = [
    {
      cert: identicalNonStd,
      issueType: 'NON_STANDARD_PC',
      issueTitle: '비표준 루트',
      issueDescription: '백업 폴더',
      sourcePath: identicalNonStd.sourceLocation,
      canonicalPath,
      targetDrive: 'C:',
      confidence: 'HIGH',
      ambiguityReasons: [],
      ambiguityDescriptions: [],
      needsConfirmation: false,
      defaultChecked: true,
      sharedFolderSiblings: 0,
      plannedFiles: ['signCert.der', 'signPri.key'],
      oidVerificationLog: 'VERIFIED',
      conflict: { status: 'IDENTICAL_SKIP', existingCertId: existing.id, existingCertName: existing.name, summary: '동일 파일' },
    },
    {
      cert: differingNonStd,
      issueType: 'NON_STANDARD_PC',
      issueTitle: '비표준 루트',
      issueDescription: '이전 폴더',
      sourcePath: differingNonStd.sourceLocation,
      canonicalPath,
      targetDrive: 'C:',
      confidence: 'HIGH',
      ambiguityReasons: [],
      ambiguityDescriptions: [],
      needsConfirmation: false,
      defaultChecked: true,
      sharedFolderSiblings: 0,
      plannedFiles: ['signCert.der', 'signPri.key'],
      oidVerificationLog: 'VERIFIED',
      conflict: { status: 'CONFLICT_BACKUP_MERGE', existingCertId: existing.id, existingCertName: existing.name, summary: '다른 파일' },
    },
    {
      cert: cleanNonStd,
      issueType: 'NON_STANDARD_PC',
      issueTitle: '비표준 루트',
      issueDescription: '임시 폴더',
      sourcePath: cleanNonStd.sourceLocation,
      canonicalPath: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=이순신',
      targetDrive: 'C:',
      confidence: 'HIGH',
      ambiguityReasons: [],
      ambiguityDescriptions: [],
      needsConfirmation: false,
      defaultChecked: true,
      sharedFolderSiblings: 0,
      plannedFiles: ['signCert.der', 'signPri.key'],
      oidVerificationLog: 'VERIFIED',
      conflict: { status: 'NONE', summary: '' },
    },
  ];

  const conflicts = buildInteractiveConflictItems(candidates, allCerts);
  assert.equal(conflicts.length, 2);
  assert.equal(conflicts[0].candidate.cert.id, 'dup-1');
  assert.equal(conflicts[0].existingCert.id, 'std-1');
  assert.equal(conflicts[0].isIdentical, true);

  assert.equal(conflicts[1].candidate.cert.id, 'diff-1');
  assert.equal(conflicts[1].existingCert.id, 'std-1');
  assert.equal(conflicts[1].isIdentical, false);

  // Verify analyzePathRepairs detects the same non-standard certificates
  const analyzed = analyzePathRepairs([existing, identicalNonStd]);
  assert.ok(analyzed.some((c) => c.cert.id === 'dup-1'));
});

test('isProtectedCertRoot and isSafeTempArtifact enforce strict safety boundaries', () => {
  // Protected roots & reserved directories
  assert.equal(isProtectedCertRoot('C:\\'), true);
  assert.equal(isProtectedCertRoot('C:\\NPKI'), true);
  assert.equal(isProtectedCertRoot('C:\\GPKI'), true);
  assert.equal(isProtectedCertRoot('C:\\EPKI'), true);
  assert.equal(isProtectedCertRoot('C:\\Users\\Admin\\AppData\\LocalLow'), true);
  assert.equal(isProtectedCertRoot('C:\\Users\\Admin\\AppData\\LocalLow\\NPKI'), true);
  assert.equal(isProtectedCertRoot('C:\\Users\\Admin\\AppData\\LocalLow\\EPKI\\Certificate'), true);
  assert.equal(isProtectedCertRoot('C:\\GPKI\\Certificate'), true);
  assert.equal(isProtectedCertRoot('C:\\GPKI\\Certificate\\CA'), true);
  assert.equal(isProtectedCertRoot('C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\ROOT'), true);
  assert.equal(isProtectedCertRoot('C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\RepairConflictBackups'), true);

  // Deletable nested/empty shells
  assert.equal(isProtectedCertRoot('C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\NPKI'), false);
  assert.equal(isProtectedCertRoot('C:\\GPKI\\BACKUP'), false);
  assert.equal(isProtectedCertRoot('C:\\Users\\Admin\\Desktop\\인증서임시백업\\cn=홍길동'), false);

  // Safe temp artifacts vs protected certificate extensions
  assert.equal(isSafeTempArtifact('signCert.der.kcert_repair.tmp'), true);
  assert.equal(isSafeTempArtifact('copy.tmp'), true);
  assert.equal(isSafeTempArtifact('signCert.der'), false);
  assert.equal(isSafeTempArtifact('signPri.key'), false);
  assert.equal(isSafeTempArtifact('backup.pfx'), false);
  assert.equal(isSafeTempArtifact('cert.p12'), false);
  assert.equal(isSafeTempArtifact('ca.cer'), false);
  assert.equal(isSafeTempArtifact('notes.txt'), false);
});

test('collectVacatedShellDirectories walks upward bottom-up and stops at protected roots or active cert ancestors', () => {
  const activeCerts = [
    'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=유효인증서',
    'C:\\Users\\Admin\\Desktop\\MyBackups\\cn=보관중',
  ];

  const collected = collectVacatedShellDirectories(
    [
      'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\NPKI\\yessign\\USER\\cn=홍길동',
      'C:\\Users\\Admin\\Desktop\\MyBackups\\Old\\cn=삭제됨',
    ],
    activeCerts
  );

  // Stops before LocalLow\NPKI root and before MyBackups (contains active cert cn=보관중)
  assert.ok(collected.includes('C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\NPKI\\yessign\\USER\\cn=홍길동'));
  assert.ok(collected.includes('C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\NPKI'));
  assert.equal(collected.includes('C:\\Users\\Admin\\AppData\\LocalLow\\NPKI'), false);
  assert.ok(collected.includes('C:\\Users\\Admin\\Desktop\\MyBackups\\Old\\cn=삭제됨'));
  assert.ok(collected.includes('C:\\Users\\Admin\\Desktop\\MyBackups\\Old'));
  assert.equal(collected.includes('C:\\Users\\Admin\\Desktop\\MyBackups'), false);

  // Deepest path appears first (bottom-up order)
  assert.equal(
    collected[0],
    'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\NPKI\\yessign\\USER\\cn=홍길동'
  );
});

test('scanVirtualFolderTree and executeVirtualFolderCleanup delete temp files and empty shells while blocking parent deletion if unselected temp file remains', () => {
  const activeCert = makeCert({
    id: 'active-1',
    sourceLocation: 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI\\yessign\\USER\\cn=정상유지',
  });

  const virtualState: VirtualFolderCleanupState = {
    vacatedDirs: [
      'C:\\Users\\Admin\\Desktop\\EmptyBackup\\cn=이동완료',
      'C:\\Users\\Admin\\Desktop\\ProtectedCertDir\\cn=보존됨',
      'C:\\GPKI\\BACKUP\\cn=구버전',
    ],
    virtualTempFiles: [
      {
        path: 'C:\\Users\\Admin\\Desktop\\EmptyBackup\\cn=이동완료\\signCert.der.kcert_repair.tmp',
        sizeBytes: 2048,
      },
      {
        path: 'C:\\Users\\Admin\\Desktop\\ProtectedCertDir\\cn=보존됨\\signCert.der', // must be ignored & protect parent!
        sizeBytes: 2048,
      },
      {
        path: 'C:\\GPKI\\BACKUP\\cn=구버전\\stale.tmp',
        sizeBytes: 512,
      },
    ],
  };

  const scan = scanVirtualFolderTree(
    [activeCert],
    ['C:\\Users\\Admin\\Desktop\\EmptyCustomFolder'],
    virtualState
  );

  // Never includes signCert.der as a temp artifact
  assert.equal(scan.items.some((i) => i.name === 'signCert.der'), false);
  assert.equal(scan.tempFileCount, 2);
  assert.ok(scan.nestedShellCount >= 2);
  assert.ok(scan.emptyFolderCount >= 1);

  // Select all dirs EXCEPT stale.tmp -> GPKI\BACKUP\cn=구버전 and ProtectedCertDir\cn=보존됨 must be skipped!
  const staleTmp = scan.items.find((i) => i.name === 'stale.tmp')!;
  assert.ok(staleTmp);
  const selectedIds = new Set(scan.items.filter((i) => i.id !== staleTmp.id).map((i) => i.id));

  const { result, nextState, deletedCustomPaths } = executeVirtualFolderCleanup(
    scan,
    selectedIds,
    virtualState
  );

  assert.equal(result.deletedTempFileCount, 1);
  assert.equal(result.reclaimedBytes, 2048);
  assert.ok(result.skippedCount >= 3);
  assert.ok(nextState.virtualTempFiles.some((t) => t.path.endsWith('stale.tmp')));
  assert.ok(nextState.virtualTempFiles.some((t) => t.path.endsWith('signCert.der')));
  assert.ok(nextState.vacatedDirs.some((d) => d.includes('GPKI\\BACKUP\\cn=구버전')));
  assert.ok(nextState.vacatedDirs.some((d) => d.includes('ProtectedCertDir\\cn=보존됨')));
  assert.equal(nextState.vacatedDirs.some((d) => d.includes('EmptyBackup')), false);
  assert.ok(deletedCustomPaths.includes('C:\\USERS\\ADMIN\\DESKTOP\\EMPTYCUSTOMFOLDER'));
});
