import { CertificateItem } from '../types';
import { createRepairTraceId } from './engineDebug';

export type CleanupItemKind = 'EMPTY_FOLDER' | 'NESTED_SHELL_FOLDER' | 'TEMP_FILE';

export interface CleanupCandidateItem {
  id: string;
  kind: CleanupItemKind;
  path: string;
  name: string;
  depth: number;
  sizeBytes: number;
  reason: string;
  sourceMode: 'virtual' | 'filesystem';
  handleKey?: string;
}

export interface FolderTreeScanResult {
  traceId: string;
  scannedRoots: string[];
  items: CleanupCandidateItem[];
  emptyFolderCount: number;
  nestedShellCount: number;
  tempFileCount: number;
  protectedFolderCount: number;
  estimatedReclaimBytes: number;
}

export interface FolderTreeCleanupResult {
  traceId: string;
  deletedEmptyFolderCount: number;
  deletedNestedShellCount: number;
  deletedTempFileCount: number;
  deletedPaths: string[];
  skippedCount: number;
  errorCount: number;
  reclaimedBytes: number;
  summary: string;
}

export interface VirtualTempArtifact {
  path: string;
  sizeBytes: number;
}

export interface VirtualFolderCleanupState {
  vacatedDirs: string[];
  virtualTempFiles: VirtualTempArtifact[];
}

export interface RealFsCleanupPlan {
  scanResult: FolderTreeScanResult;
  tempEntries: Map<string, { parentHandle: FileSystemDirectoryHandle; name: string; item: CleanupCandidateItem }>;
  dirEntries: Map<string, { parentHandle: FileSystemDirectoryHandle; name: string; item: CleanupCandidateItem }>;
}

const PROTECTED_LEAF_NAMES = new Set([
  'NPKI',
  'GPKI',
  'EPKI',
  'CA',
  'CRL',
  'ROOT',
  'REPAIRCONFLICTBACKUPS',
]);

const NESTED_OR_SHELL_SEGMENTS = new Set([
  'USER',
  'CERTIFICATE',
  'CLASS1',
  'CLASS2',
  'YESSIGN',
  'SIGNKOREA',
  'KICA',
  'CROSSCERT',
  'TRADESIGN',
  'BACKUP',
  'TEMP',
  'KCERT',
  '인증서',
  '백업',
  '인증서임시백업',
]);

const PROTECTED_CERT_EXTENSIONS = new Set([
  '.der',
  '.cer',
  '.key',
  '.pfx',
  '.p12',
  '.pem',
  '.crt',
  '.jks',
]);

export function normalizeTreePath(rawPath?: string): string {
  return (rawPath || '').replace(/\//g, '\\').replace(/\\+$/, '').trim();
}

export function getPathDepth(rawPath: string): number {
  const norm = normalizeTreePath(rawPath);
  if (!norm) return 0;
  return norm.split('\\').filter(Boolean).length;
}

export function getBaseName(rawPath: string): string {
  const norm = normalizeTreePath(rawPath);
  const parts = norm.split('\\').filter(Boolean);
  return parts[parts.length - 1] || norm;
}

export function getParentPath(rawPath: string): string {
  const norm = normalizeTreePath(rawPath);
  const idx = norm.lastIndexOf('\\');
  if (idx <= 0) return '';
  return norm.slice(0, idx);
}

export function isSafeTempArtifact(fileName: string): boolean {
  const lower = (fileName || '').trim().toLowerCase();
  if (!lower) return false;
  for (const ext of PROTECTED_CERT_EXTENSIONS) {
    if (lower.endsWith(ext)) return false;
  }
  return lower.endsWith('.kcert_repair.tmp') || lower.endsWith('.tmp');
}

export function isProtectedCertRoot(rawPath: string): boolean {
  const norm = normalizeTreePath(rawPath);
  if (!norm) return true;
  const upper = norm.toUpperCase();

  // Drive root such as C: or C:\
  if (/^[A-Z]:$/.test(upper)) return true;

  // Windows / UserProfile / AppData / LocalLow
  if (/^[A-Z]:\\USERS$/i.test(upper)) return true;
  if (/^[A-Z]:\\USERS\\[^\\]+$/i.test(upper)) return true;
  if (/^[A-Z]:\\USERS\\[^\\]+\\(APPDATA|DESKTOP|DOCUMENTS|DOWNLOADS)$/i.test(upper)) return true;
  if (/^[A-Z]:\\USERS\\[^\\]+\\APPDATA\\(LOCALLOW|LOCAL|ROAMING)$/i.test(upper)) return true;
  if (/^[A-Z]:\\PROGRAMDATA$/i.test(upper)) return true;

  // Standard top-level certificate system roots (never delete C:\GPKI, LocalLow\NPKI, LocalLow\EPKI, D:\NPKI, etc.)
  if (/^[A-Z]:\\(NPKI|GPKI|EPKI)$/i.test(upper)) return true;
  if (/^[A-Z]:\\USERS\\[^\\]+\\APPDATA\\LOCALLOW\\(NPKI|EPKI|GPKI)$/i.test(upper)) return true;
  if (/^[A-Z]:\\PROGRAMDATA\\(NPKI|EPKI|GPKI)$/i.test(upper)) return true;
  if (/^[A-Z]:\\(GPKI|EPKI)\\CERTIFICATE$/i.test(upper)) return true;
  if (/^[A-Z]:\\USERS\\[^\\]+\\APPDATA\\LOCALLOW\\(EPKI|GPKI)\\CERTIFICATE$/i.test(upper)) return true;

  const leafUpper = getBaseName(norm).toUpperCase();
  if (leafUpper === 'CA' || leafUpper === 'CRL' || leafUpper === 'ROOT' || leafUpper === 'REPAIRCONFLICTBACKUPS') {
    return true;
  }
  if (PROTECTED_LEAF_NAMES.has(leafUpper)) {
    const parent = getParentPath(norm).toUpperCase();
    // Allow deleting redundant nested duplicate like ...\NPKI\NPKI or ...\Desktop\인증서임시백업\NPKI
    // while strictly protecting genuine root NPKI/GPKI/EPKI folders directly under drive or LocalLow
    if (
      /^[A-Z]:$/.test(parent) ||
      /\\APPDATA\\LOCALLOW$/i.test(parent) ||
      /\\PROGRAMDATA$/i.test(parent)
    ) {
      return true;
    }
  }

  return false;
}

function isNestedDuplicateOrShellPath(dirPath: string, hasChildTarget: boolean): boolean {
  const norm = normalizeTreePath(dirPath);
  const upper = norm.toUpperCase();
  if (
    /\\(NPKI\\NPKI|GPKI\\GPKI|EPKI\\EPKI|GPKI\\BACKUP|NPKI\\BACKUP|EPKI\\BACKUP)(?:\\|$)/i.test(
      upper
    )
  ) {
    return true;
  }
  const leafUpper = getBaseName(norm).toUpperCase();
  if (NESTED_OR_SHELL_SEGMENTS.has(leafUpper) || leafUpper.startsWith('CN=')) {
    return true;
  }
  return hasChildTarget;
}

function hasActiveCertUnderPath(dirPath: string, activeCertPathsUpper: string[]): boolean {
  const dirUpper = normalizeTreePath(dirPath).toUpperCase();
  if (!dirUpper) return false;
  const dirPrefix = `${dirUpper}\\`;
  return activeCertPathsUpper.some(
    (certLoc) => certLoc === dirUpper || certLoc.startsWith(dirPrefix)
  );
}

/**
 * Given vacated non-standard source directories, collects those directories and any empty
 * non-protected shell ancestor folders upward (for bottom-up cleanup).
 */
export function collectVacatedShellDirectories(
  removedSourceDirs: string[],
  remainingCertLocations: string[]
): string[] {
  const activeUppers = remainingCertLocations
    .map((p) => normalizeTreePath(p).toUpperCase())
    .filter(Boolean);

  const collected = new Map<string, string>();

  for (const rawSrc of removedSourceDirs) {
    let cursor = normalizeTreePath(rawSrc);
    let safetyHops = 0;
    while (cursor && safetyHops < 12) {
      safetyHops++;
      if (isProtectedCertRoot(cursor)) break;
      if (hasActiveCertUnderPath(cursor, activeUppers)) break;

      const key = cursor.toUpperCase();
      if (!collected.has(key)) {
        collected.set(key, cursor);
      }

      const parent = getParentPath(cursor);
      if (!parent || parent === cursor) break;
      cursor = parent;
    }
  }

  return Array.from(collected.values()).sort(
    (a, b) => getPathDepth(b) - getPathDepth(a) || b.length - a.length
  );
}

export function scanVirtualFolderTree(
  certs: CertificateItem[],
  customSearchPaths: string[],
  virtualState: VirtualFolderCleanupState
): FolderTreeScanResult {
  const traceId = createRepairTraceId('clean');
  const activeCertPathsUpper = certs
    .map((c) => normalizeTreePath(c.sourceLocation).toUpperCase())
    .filter(Boolean);

  const scannedRootsSet = new Set<string>([
    'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI',
    'C:\\Users\\Admin\\AppData\\LocalLow\\EPKI',
    'C:\\GPKI',
  ]);
  for (const p of customSearchPaths) {
    const norm = normalizeTreePath(p);
    if (norm) scannedRootsSet.add(norm);
  }
  for (const v of virtualState.vacatedDirs) {
    const norm = normalizeTreePath(v);
    if (norm) scannedRootsSet.add(norm);
  }

  const candidateMap = new Map<string, CleanupCandidateItem>();

  // 1. Safe temporary repair artifacts (.kcert_repair.tmp / .tmp)
  for (const tmp of virtualState.virtualTempFiles) {
    const normTmp = normalizeTreePath(tmp.path);
    const fileName = getBaseName(normTmp);
    if (!normTmp || !isSafeTempArtifact(fileName)) continue;

    const key = `TMP:${normTmp.toUpperCase()}`;
    if (!candidateMap.has(key)) {
      candidateMap.set(key, {
        id: `tmp-${candidateMap.size + 1}`,
        kind: 'TEMP_FILE',
        path: normTmp,
        name: fileName,
        depth: getPathDepth(normTmp),
        sizeBytes: Math.max(0, tmp.sizeBytes || 0),
        reason: '인증서 복구·이동 중 남겨진 임시 스테이징 파일 (.tmp)',
        sourceMode: 'virtual',
      });
    }
  }

  // 2. Vacated directories & nested empty shell ancestors + empty custom paths
  const combinedCandidateDirs = [
    ...collectVacatedShellDirectories(
      virtualState.vacatedDirs,
      certs.map((c) => c.sourceLocation)
    ),
    ...customSearchPaths
      .map((p) => normalizeTreePath(p))
      .filter((p) => p && !isProtectedCertRoot(p) && !hasActiveCertUnderPath(p, activeCertPathsUpper)),
  ];

  // Track which dirs have child dirs also slated for cleanup
  const dirPathsNormalized = Array.from(
    new Set(combinedCandidateDirs.map((d) => normalizeTreePath(d)).filter(Boolean))
  ).sort((a, b) => getPathDepth(b) - getPathDepth(a) || b.length - a.length);

  for (const dirPath of dirPathsNormalized) {
    if (isProtectedCertRoot(dirPath)) continue;
    if (hasActiveCertUnderPath(dirPath, activeCertPathsUpper)) continue;

    const upperPrefix = `${dirPath.toUpperCase()}\\`;
    const hasChildCleanup = dirPathsNormalized.some((other) =>
      other.toUpperCase().startsWith(upperPrefix)
    );
    const isNestedShell = isNestedDuplicateOrShellPath(dirPath, hasChildCleanup);

    const key = `DIR:${dirPath.toUpperCase()}`;
    if (!candidateMap.has(key)) {
      candidateMap.set(key, {
        id: `dir-${candidateMap.size + 1}`,
        kind: isNestedShell ? 'NESTED_SHELL_FOLDER' : 'EMPTY_FOLDER',
        path: dirPath,
        name: getBaseName(dirPath),
        depth: getPathDepth(dirPath),
        sizeBytes: 0,
        reason: isNestedShell
          ? '인증서 이동·정리 후 남겨진 중첩/빈 껍데기 하위 폴더'
          : '유효 인증서 파일이 전혀 남아 있지 않은 빈 폴더',
        sourceMode: 'virtual',
      });
    }
  }

  const items = Array.from(candidateMap.values()).sort((a, b) => {
    if (a.kind === 'TEMP_FILE' && b.kind !== 'TEMP_FILE') return -1;
    if (a.kind !== 'TEMP_FILE' && b.kind === 'TEMP_FILE') return 1;
    return b.depth - a.depth || b.path.length - a.path.length;
  });

  const emptyFolderCount = items.filter((i) => i.kind === 'EMPTY_FOLDER').length;
  const nestedShellCount = items.filter((i) => i.kind === 'NESTED_SHELL_FOLDER').length;
  const tempFileCount = items.filter((i) => i.kind === 'TEMP_FILE').length;
  const protectedFolderCount = scannedRootsSet.size + new Set(activeCertPathsUpper).size;
  const estimatedReclaimBytes = items.reduce((sum, i) => sum + i.sizeBytes, 0);

  if (typeof console !== 'undefined') {
    console.info(
      `[KCert.TreeCleanup][${traceId}] 가상트리 스캔 완료: 빈폴더=${emptyFolderCount}, 중첩껍데기=${nestedShellCount}, 임시파일=${tempFileCount}, 보호폴더=${protectedFolderCount}`
    );
  }

  return {
    traceId,
    scannedRoots: Array.from(scannedRootsSet),
    items,
    emptyFolderCount,
    nestedShellCount,
    tempFileCount,
    protectedFolderCount,
    estimatedReclaimBytes,
  };
}

export function executeVirtualFolderCleanup(
  scanResult: FolderTreeScanResult,
  selectedIds: Set<string>,
  virtualState: VirtualFolderCleanupState
): {
  result: FolderTreeCleanupResult;
  nextState: VirtualFolderCleanupState;
  deletedCustomPaths: string[];
} {
  const selectedItems = scanResult.items.filter((i) => selectedIds.has(i.id));
  const tempTargets = selectedItems.filter((i) => i.kind === 'TEMP_FILE');
  const dirTargets = selectedItems
    .filter((i) => i.kind !== 'TEMP_FILE')
    .sort((a, b) => b.depth - a.depth || b.path.length - a.path.length);

  const deletedTempUppers = new Set<string>();
  const deletedDirUppers = new Set<string>();
  const deletedPaths: string[] = [];
  let reclaimedBytes = 0;

  for (const tmp of tempTargets) {
    const upper = tmp.path.toUpperCase();
    deletedTempUppers.add(upper);
    deletedPaths.push(tmp.path);
    reclaimedBytes += tmp.sizeBytes;
  }

  let deletedEmptyFolderCount = 0;
  let deletedNestedShellCount = 0;
  let skippedCount = 0;

  // Check if any unselected temp file blocks deleting a parent directory
  const remainingTempUppers = virtualState.virtualTempFiles
    .map((t) => normalizeTreePath(t.path).toUpperCase())
    .filter((u) => !deletedTempUppers.has(u));

  for (const dir of dirTargets) {
    const upper = dir.path.toUpperCase();
    if (isProtectedCertRoot(dir.path)) {
      skippedCount++;
      continue;
    }
    const blockedByRemainingTemp = remainingTempUppers.some((t) =>
      t.startsWith(`${upper}\\`)
    );
    if (blockedByRemainingTemp) {
      skippedCount++;
      continue;
    }

    deletedDirUppers.add(upper);
    deletedPaths.push(dir.path);
    if (dir.kind === 'NESTED_SHELL_FOLDER') {
      deletedNestedShellCount++;
    } else {
      deletedEmptyFolderCount++;
    }
  }

  const nextState: VirtualFolderCleanupState = {
    vacatedDirs: virtualState.vacatedDirs.filter(
      (d) => !deletedDirUppers.has(normalizeTreePath(d).toUpperCase())
    ),
    virtualTempFiles: virtualState.virtualTempFiles.filter(
      (t) => !deletedTempUppers.has(normalizeTreePath(t.path).toUpperCase())
    ),
  };

  const deletedTempFileCount = deletedTempUppers.size;
  const summary = `빈 폴더 ${deletedEmptyFolderCount}개 · 중첩 껍데기 ${deletedNestedShellCount}개 · 임시 파일 ${deletedTempFileCount}개 정리 완료`;

  if (typeof console !== 'undefined') {
    console.info(
      `[KCert.TreeCleanup][${scanResult.traceId}] ${summary} (보호건너뜀=${skippedCount})`
    );
  }

  return {
    result: {
      traceId: scanResult.traceId,
      deletedEmptyFolderCount,
      deletedNestedShellCount,
      deletedTempFileCount,
      deletedPaths,
      skippedCount,
      errorCount: 0,
      reclaimedBytes,
      summary,
    },
    nextState,
    deletedCustomPaths: Array.from(deletedDirUppers),
  };
}

/**
 * Real browser File System Access API folder tree scanner.
 * Strictly post-order: marks directories deletable ONLY if every file inside is a `.tmp`/`.kcert_repair.tmp`
 * artifact and every child directory is itself empty/deletable, never touching roots or CA/CRL/ROOT folders.
 */
export async function scanDirectoryHandleForCleanup(
  rootHandle: FileSystemDirectoryHandle,
  rootLabel?: string
): Promise<RealFsCleanupPlan> {
  const traceId = createRepairTraceId('fsclean');
  const displayRoot = normalizeTreePath(rootLabel || rootHandle.name || '선택폴더');

  const tempEntries = new Map<
    string,
    { parentHandle: FileSystemDirectoryHandle; name: string; item: CleanupCandidateItem }
  >();
  const dirEntries = new Map<
    string,
    { parentHandle: FileSystemDirectoryHandle; name: string; item: CleanupCandidateItem }
  >();
  const items: CleanupCandidateItem[] = [];
  let protectedFolderCount = 1;

  async function walk(
    dirHandle: FileSystemDirectoryHandle,
    parentHandle: FileSystemDirectoryHandle | null,
    currentPath: string,
    depth: number,
    isRoot: boolean
  ): Promise<{ isEmptyOrWillEmpty: boolean; hadChildDeleted: boolean }> {
    let hasPermanentFile = false;
    let hasPermanentSubdir = false;
    let hadChildDeleted = false;

    const childDirs: Array<{ handle: FileSystemDirectoryHandle; name: string }> = [];
    const iterableHandle = dirHandle as FileSystemDirectoryHandle & {
      entries(): AsyncIterableIterator<[string, FileSystemHandle]>;
    };

    for await (const [entryName, handle] of iterableHandle.entries()) {
      if (handle.kind === 'file') {
        if (isSafeTempArtifact(entryName)) {
          let sizeBytes = 0;
          try {
            const f = await (handle as FileSystemFileHandle).getFile();
            sizeBytes = f.size;
          } catch {
            sizeBytes = 0;
          }
          const fullPath = `${currentPath}\\${entryName}`;
          const id = `fstmp-${items.length + 1}`;
          const item: CleanupCandidateItem = {
            id,
            kind: 'TEMP_FILE',
            path: fullPath,
            name: entryName,
            depth: depth + 1,
            sizeBytes,
            reason: '임시 스테이징 파일 (.tmp / .kcert_repair.tmp)',
            sourceMode: 'filesystem',
          };
          items.push(item);
          tempEntries.set(id, { parentHandle: dirHandle, name: entryName, item });
        } else {
          hasPermanentFile = true;
        }
      } else if (handle.kind === 'directory') {
        childDirs.push({ handle: handle as FileSystemDirectoryHandle, name: entryName });
      }
    }

    for (const child of childDirs) {
      const childPath = `${currentPath}\\${child.name}`;
      const childRes = await walk(child.handle, dirHandle, childPath, depth + 1, false);
      if (!childRes.isEmptyOrWillEmpty) {
        hasPermanentSubdir = true;
      } else {
        hadChildDeleted = true;
      }
    }

    const leafUpper = dirHandle.name.toUpperCase();
    const isReservedSystemFolder =
      isRoot ||
      isProtectedCertRoot(currentPath) ||
      leafUpper === 'CA' ||
      leafUpper === 'CRL' ||
      leafUpper === 'ROOT' ||
      leafUpper === 'REPAIRCONFLICTBACKUPS';

    if (hasPermanentFile || hasPermanentSubdir || isReservedSystemFolder) {
      protectedFolderCount++;
      return { isEmptyOrWillEmpty: false, hadChildDeleted };
    }

    if (parentHandle) {
      const isNestedShell = isNestedDuplicateOrShellPath(currentPath, hadChildDeleted);
      const id = `fsdir-${items.length + 1}`;
      const item: CleanupCandidateItem = {
        id,
        kind: isNestedShell ? 'NESTED_SHELL_FOLDER' : 'EMPTY_FOLDER',
        path: currentPath,
        name: dirHandle.name,
        depth,
        sizeBytes: 0,
        reason: isNestedShell
          ? '빈 중첩·껍데기 인증서 폴더'
          : '파일이 없는 빈 폴더',
        sourceMode: 'filesystem',
      };
      items.push(item);
      dirEntries.set(id, { parentHandle, name: dirHandle.name, item });
      return { isEmptyOrWillEmpty: true, hadChildDeleted: true };
    }

    return { isEmptyOrWillEmpty: false, hadChildDeleted };
  }

  await walk(rootHandle, null, displayRoot, getPathDepth(displayRoot), true);

  items.sort((a, b) => {
    if (a.kind === 'TEMP_FILE' && b.kind !== 'TEMP_FILE') return -1;
    if (a.kind !== 'TEMP_FILE' && b.kind === 'TEMP_FILE') return 1;
    return b.depth - a.depth || b.path.length - a.path.length;
  });

  const scanResult: FolderTreeScanResult = {
    traceId,
    scannedRoots: [displayRoot],
    items,
    emptyFolderCount: items.filter((i) => i.kind === 'EMPTY_FOLDER').length,
    nestedShellCount: items.filter((i) => i.kind === 'NESTED_SHELL_FOLDER').length,
    tempFileCount: items.filter((i) => i.kind === 'TEMP_FILE').length,
    protectedFolderCount,
    estimatedReclaimBytes: items.reduce((s, i) => s + i.sizeBytes, 0),
  };

  return { scanResult, tempEntries, dirEntries };
}

export async function executeDirectoryHandleCleanup(
  plan: RealFsCleanupPlan,
  selectedIds: Set<string>
): Promise<FolderTreeCleanupResult> {
  const deletedPaths: string[] = [];
  let deletedEmptyFolderCount = 0;
  let deletedNestedShellCount = 0;
  let deletedTempFileCount = 0;
  let skippedCount = 0;
  let errorCount = 0;
  let reclaimedBytes = 0;

  // 1. Delete temp files first
  for (const [id, entry] of plan.tempEntries.entries()) {
    if (!selectedIds.has(id)) continue;
    try {
      await entry.parentHandle.removeEntry(entry.name);
      deletedTempFileCount++;
      reclaimedBytes += entry.item.sizeBytes;
      deletedPaths.push(entry.item.path);
    } catch {
      errorCount++;
    }
  }

  // 2. Delete empty / nested-shell folders strictly bottom-up
  const sortedDirs = Array.from(plan.dirEntries.entries())
    .filter(([id]) => selectedIds.has(id))
    .sort(([, a], [, b]) => b.item.depth - a.item.depth || b.item.path.length - a.item.path.length);

  for (const [, entry] of sortedDirs) {
    try {
      // Never pass { recursive: true } — browser throws if folder is non-empty!
      await entry.parentHandle.removeEntry(entry.name);
      deletedPaths.push(entry.item.path);
      if (entry.item.kind === 'NESTED_SHELL_FOLDER') {
        deletedNestedShellCount++;
      } else {
        deletedEmptyFolderCount++;
      }
    } catch {
      skippedCount++;
    }
  }

  const extraParts: string[] = [];
  if (skippedCount > 0) extraParts.push(`건너뜀 ${skippedCount}개`);
  if (errorCount > 0) extraParts.push(`오류 ${errorCount}개`);
  const summary =
    `실제 디스크 폴더 정리 완료: 빈 폴더 ${deletedEmptyFolderCount}개 · 중첩 껍데기 ${deletedNestedShellCount}개 · 임시 파일 ${deletedTempFileCount}개 삭제` +
    (extraParts.length > 0 ? ` (${extraParts.join(' · ')})` : '');

  return {
    traceId: plan.scanResult.traceId,
    deletedEmptyFolderCount,
    deletedNestedShellCount,
    deletedTempFileCount,
    deletedPaths,
    skippedCount,
    errorCount,
    reclaimedBytes,
    summary,
  };
}
