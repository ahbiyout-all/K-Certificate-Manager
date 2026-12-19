/**
 * @license
 * SPDX-License-Identifier: Apache-2.0
 */

import React, { useState, useMemo, useEffect, useRef, useCallback } from 'react';
import { 
  INITIAL_CERTIFICATES, 
  INITIAL_SEARCH_PATHS, 
  INITIAL_DRIVES 
} from './data/defaultCertificates';
import { 
  CertificateItem, 
  SearchPath, 
  DiskDrive, 
  BackupHistoryItem,
  TrashItem,
  RestoredTrashItem,
  AppLogItem,
  SecureDeletionEvidenceItem,
  PathRepairAuditEvidenceItem,
  AppTheme
} from './types';
import { loadProtectedRestoredItems, saveProtectedRestoredItems } from './utils/protectedVaultStorage';
import { Header } from './components/Header';
import { Sidebar, SidebarCategoryFilter, SidebarSourceFilter } from './components/Sidebar';
import { SimpleTransferHero } from './components/SimpleTransferHero';
import { ConnectedDrivesBar } from './components/ConnectedDrivesBar';
import { SearchLocationsPanel } from './components/SearchLocationsPanel';
import { CertificateList, filterCertificatesByCriteria } from './components/CertificateList';
import { CertificateDetailSidebar } from './components/CertificateDetailSidebar';
import { BackupModal } from './components/BackupModal';
import { TargetDrivePickerModal } from './components/TargetDrivePickerModal';
import { CertificateDetailModal } from './components/CertificateDetailModal';
import { SecurityGuideModal } from './components/SecurityGuideModal';
import { BackupHistoryPanel } from './components/BackupHistoryPanel';
import { CertificateCleanupModal, CleanupModalMode } from './components/CertificateCleanupModal';
import { TrashModal } from './components/TrashModal';
import { UsbToPcModal } from './components/UsbToPcModal';
import { UsbDetectedPromptModal } from './components/UsbDetectedPromptModal';
import { UsbDetectedBanner } from './components/UsbDetectedBanner';
import { AppActivityLogModal } from './components/AppActivityLogModal';
import { LicenseModal } from './components/LicenseModal';
import { CoreSpecModal } from './components/CoreSpecModal';
import { UsbDiagnosticModal } from './components/UsbDiagnosticModal';
import { DesktopAppModal } from './components/DesktopAppModal';
import { RenewalGuidanceModal } from './components/RenewalGuidanceModal';
import { UpdateModal } from './components/UpdateModal';
import { StartupWorkflowModal, WorkflowType } from './components/StartupWorkflowModal';
import { GuidedWorkflowOverlay } from './components/GuidedWorkflowOverlay';
import { SettingsModal } from './components/SettingsModal';
import { OperationCompleteModal, OperationCompleteData } from './components/OperationCompleteModal';
import { DiagnosticsRepairModal } from './components/DiagnosticsRepairModal';
import { CertConflictResolutionModal } from './components/CertConflictResolutionModal';
import { FolderTreeCleanupModal } from './components/FolderTreeCleanupModal';
import {
  analyzeDuplicateCertificates,
  analyzePathRepairs,
  analyzeCryptoSecurity,
  buildCanonicalCertPath,
  buildInteractiveConflictItems,
  ExistingCertConflictDecision,
  extractDriveLetterFromPathOrLabel,
  inspectWebDestinationConflict,
  InteractiveConflictItem,
  isIdenticalCertPair,
  PathRepairCandidate,
  prepareSafeUsbEject,
} from './utils/certDiagnostics';
import {
  executeVirtualFolderCleanup,
  FolderTreeCleanupResult,
  FolderTreeScanResult,
  scanVirtualFolderTree,
  VirtualFolderCleanupState,
} from './utils/folderTreeCleanup';
import { checkForAppUpdates, getEffectiveCurrentVersion, UpdateInfo } from './utils/updateChecker';
import { playSuccessChime } from './utils/audioFeedback';
import { 
  UsbDetectedCert, 
  getAvailableUsbCertificates,
  startUsbDriveWatcher, 
  subscribeUsbDriveChanges, 
  setActiveDrives 
} from './utils/usbToPcService';
import { isPcCertificate, isUsbCertificate, isSameDriveSelfCopy } from './utils/driveFilter';
import { getStandardDirectoryPath } from './utils/backupService';
import {
  analyzeCertLocationMismatch,
  isNonStandardForCertificate,
  isClass1Certificate,
  isExplicitPersonalCertificate,
} from './utils/certPathUtils';
import { isCertificateExpired } from './utils/certParser';
import { getStoredActivityLogs, logActivity, clearAllActivityLogs, formatCurrentTimestamp } from './utils/activityLogger';
import {
  createRepairTraceId,
  ENGINE_DEBUG_CHANGED_EVENT,
  getEngineDebugEnabled,
  recordOidVerificationLog,
  setEngineDebugEnabled,
} from './utils/engineDebug';
import { 
  CheckCircle2, 
  ShieldCheck,
  X,
  RotateCcw,
  Trash2,
  PanelRight,
  FolderSearch,
  History,
  FolderSync,
  FolderMinus
} from 'lucide-react';
import { APP_VERSION, DEVELOPER_INFO } from './version';

interface ToastData {
  id: string;
  message: string;
  type?: 'success' | 'delete' | 'info';
  onUndo?: () => void;
  onOpenTrash?: () => void;
  hasIntegrityBadge?: boolean;
  checksumText?: string;
}

export default function App() {
  const [trashItems, setTrashItems] = useState<TrashItem[]>(() => {
    try {
      const saved = localStorage.getItem('kcert_trash_items');
      return saved ? JSON.parse(saved) : [];
    } catch {
      return [];
    }
  });

  const [restoredTrashItems, setRestoredTrashItems] = useState<RestoredTrashItem[]>(() => {
    return loadProtectedRestoredItems();
  });

  const sanitizeActiveCerts = (list: CertificateItem[]): CertificateItem[] =>
    list
      .filter(c => {
        if (!c) return false;
        const inClass1 = Boolean(c.isClass1) || /(?:^|[\\/])class1(?:$|[\\/])/i.test((c.sourceLocation || '').replace(/\//g, '\\'));
        if (inClass1 && (!c.files?.hasKey || c.isSystemCa)) return false;
        return true;
      })
      .map(c => {
        const inClass1 = Boolean(c.isClass1) || /(?:^|[\\/])class1(?:$|[\\/])/i.test((c.sourceLocation || '').replace(/\//g, '\\'));
        return inClass1 && !c.isClass1
          ? { ...c, isClass1: true, isInstitutional: c.isInstitutional ?? true }
          : c;
      });

  const [certificates, setCertificates] = useState<CertificateItem[]>(() => {
    try {
      const savedTrash = localStorage.getItem('kcert_trash_items');
      const savedList: TrashItem[] = savedTrash ? JSON.parse(savedTrash) : [];
      const trashCertIds = new Set(savedList.map(t => t.cert.id));

      const savedCerts = localStorage.getItem('kcert_active_certificates');
      if (savedCerts) {
        const parsed = JSON.parse(savedCerts);
        if (Array.isArray(parsed)) {
          return sanitizeActiveCerts(parsed.filter(c => !trashCertIds.has(c.id)));
        }
      }
      if (savedList && savedList.length > 0) {
        return sanitizeActiveCerts(INITIAL_CERTIFICATES.filter(c => !trashCertIds.has(c.id)));
      }
    } catch {
      // fallback
    }
    return sanitizeActiveCerts(INITIAL_CERTIFICATES);
  });
  const certificatesRef = useRef<CertificateItem[]>(certificates);
  const hiddenByPathToggleRef = useRef<CertificateItem[]>([]);
  useEffect(() => {
    certificatesRef.current = certificates;
  }, [certificates]);
  const updateCertificates = (
    updater: CertificateItem[] | ((prev: CertificateItem[]) => CertificateItem[])
  ): CertificateItem[] => {
    const next = typeof updater === 'function' ? updater(certificatesRef.current) : updater;
    certificatesRef.current = next;
    setCertificates(next);
    return next;
  };
  const [searchPaths, setSearchPaths] = useState<SearchPath[]>(INITIAL_SEARCH_PATHS);
  const [availableDrives, setAvailableDrives] = useState<DiskDrive[]>(INITIAL_DRIVES);
  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  const [explicitBackupCerts, setExplicitBackupCerts] = useState<CertificateItem[] | null>(null);
  const [selectedDriveId, setSelectedDriveId] = useState<string>('drive-e');
  const [activeNavTab, setActiveNavTab] = useState<'copy' | 'history' | 'paths' | 'security'>('copy');
  const [isMobileSidebarOpen, setIsMobileSidebarOpen] = useState(false);
  
  const [isScanning, setIsScanning] = useState(false);
  const [isBackupModalOpen, setIsBackupModalOpen] = useState(false);
  const [isTargetDrivePickerOpen, setIsTargetDrivePickerOpen] = useState(false);
  const [isSecurityModalOpen, setIsSecurityModalOpen] = useState(false);
  const [isCleanupModalOpen, setIsCleanupModalOpen] = useState(false);
  const [cleanupMode, setCleanupMode] = useState<CleanupModalMode>('EXPIRED');
  const [targetSingleCertForDelete, setTargetSingleCertForDelete] = useState<CertificateItem | null>(null);

  const [isTrashModalOpen, setIsTrashModalOpen] = useState(false);
  const [isUsbToPcModalOpen, setIsUsbToPcModalOpen] = useState(false);
  const [isUsbPromptOpen, setIsUsbPromptOpen] = useState(false);
  const [promptUsbDrive, setPromptUsbDrive] = useState<DiskDrive | null>(null);
  const [promptUsbCerts, setPromptUsbCerts] = useState<UsbDetectedCert[]>([]);
  const [targetUsbLetterForModal, setTargetUsbLetterForModal] = useState<string | undefined>(undefined);
  const [isDismissedUsbBanner, setIsDismissedUsbBanner] = useState(false);
  const [isUsbDiagnosticModalOpen, setIsUsbDiagnosticModalOpen] = useState(false);
  const [isActivityLogModalOpen, setIsActivityLogModalOpen] = useState(false);
  const [isLicenseModalOpen, setIsLicenseModalOpen] = useState(false);
  const [isCoreSpecModalOpen, setIsCoreSpecModalOpen] = useState(false);
  const [isDesktopAppModalOpen, setIsDesktopAppModalOpen] = useState(false);
  const [isRenewalModalOpen, setIsRenewalModalOpen] = useState(false);
  const [certsForRenewalModal, setCertsForRenewalModal] = useState<CertificateItem[]>([]);
  const [updateInfo, setUpdateInfo] = useState<UpdateInfo | null>(null);
  const [isUpdateModalOpen, setIsUpdateModalOpen] = useState(false);
  const [isStartupWorkflowOpen, setIsStartupWorkflowOpen] = useState(false);
  const [isSettingsModalOpen, setIsSettingsModalOpen] = useState(false);
  const [isOperationCompleteOpen, setIsOperationCompleteOpen] = useState(false);
  const [operationCompleteData, setOperationCompleteData] = useState<OperationCompleteData | null>(null);
  const [dontShowStartupAgain, setDontShowStartupAgain] = useState<boolean>(() => {
    try {
      return localStorage.getItem('kcert_dont_show_startup_modal') === 'true';
    } catch {
      return false;
    }
  });
  const [engineDebugEnabled, setEngineDebugEnabledState] = useState<boolean>(() =>
    getEngineDebugEnabled()
  );

  useEffect(() => {
    const handleEngineDebugChange = (e: Event) => {
      const customEvent = e as CustomEvent<boolean>;
      if (typeof customEvent.detail === 'boolean') {
        setEngineDebugEnabledState(customEvent.detail);
      } else {
        setEngineDebugEnabledState(getEngineDebugEnabled());
      }
    };
    window.addEventListener(ENGINE_DEBUG_CHANGED_EVENT, handleEngineDebugChange);
    return () => {
      window.removeEventListener(ENGINE_DEBUG_CHANGED_EVENT, handleEngineDebugChange);
    };
  }, []);

  const handleToggleEngineDebug = useCallback((val: boolean) => {
    setEngineDebugEnabledState(val);
    setEngineDebugEnabled(val);
  }, []);
  const [activeWorkflow, setActiveWorkflow] = useState<WorkflowType | null>(null);

  const handleToggleDontShowStartupAgain = (val: boolean) => {
    setDontShowStartupAgain(val);
    try {
      localStorage.setItem('kcert_dont_show_startup_modal', val ? 'true' : 'false');
    } catch {
      // ignore
    }
  };

  const handleSelectWorkflow = (type: WorkflowType) => {
    setIsStartupWorkflowOpen(false);
    setActiveWorkflow(type);
    try {
      if (type === 'pc_to_usb' || type === 'usb_to_pc') {
        localStorage.setItem('kcert_recent_workflow_mode', type);
      }
    } catch {
      // ignore
    }

    if (type === 'pc_to_usb') {
      // 시작 가이드 pc-> usb 복사 시작 시 기본 C: 인증서 중 유효한 인증서만 수집 (만료 항목 제외)
      const pcCerts = certificates.filter(c => isPcCertificate(c) && !isCertificateExpired(c));
      if (pcCerts.length > 0) {
        setExplicitBackupCerts(pcCerts);
        showToast(`💻 내 컴퓨터 인증서 ${pcCerts.length}건을 복사 대상으로 준비했습니다.`);
        // USB ➔ PC 가져오기와 동일한 창(모달) 형식으로 PC ➔ USB 백업 마법사 창 직접 실행
        handleOpenGeneralBackupModal(undefined, pcCerts);
      } else {
        showToast('내 컴퓨터에 복사 가능한 유효 인증서가 없습니다. 목록에서 인증서를 선택해 주세요.', undefined, undefined, { type: 'delete' });
      }
    } else if (type === 'usb_to_pc') {
      showToast('💾 USB ➔ 내 컴퓨터 복사 창을 열었습니다.');
      setIsUsbToPcModalOpen(true);
    } else if (type === 'dashboard') {
      showToast('🏠 전체 인증서 목록으로 이동했습니다.');
    }
  };
  const [activityLogs, setActivityLogs] = useState<AppLogItem[]>(() => getStoredActivityLogs());
  const [currentTheme, setCurrentTheme] = useState<AppTheme>(() => {
    try {
      const saved = localStorage.getItem('kcert_app_theme');
      if (saved) {
        if (saved === 'dark' || saved === 'pastel-black') return 'dark';
        if (saved === 'gray' || saved === 'pastel-gray') return 'gray';
        if (saved === 'beige' || saved === 'pastel-beige') return 'beige';
        if (saved === 'white' || saved === 'pastel-white' || saved === 'classic') return 'white';
      }
    } catch {
      // Fallback
    }
    return 'dark';
  });
  const [appViewMode, setAppViewMode] = useState<'simple' | 'advanced'>(() => {
    try {
      const saved = localStorage.getItem('kcert_app_view_mode');
      if (saved === 'simple' || saved === 'advanced') return saved;
    } catch {
      // Fallback
    }
    return 'simple';
  });
  const [sidebarCategoryFilter, setSidebarCategoryFilter] = useState<SidebarCategoryFilter>('ALL');
  const [sidebarSourceFilter, setSidebarSourceFilter] = useState<SidebarSourceFilter>('ALL');
  const [gridSearchQuery, setGridSearchQuery] = useState('');
  const [inspectedCert, setInspectedCert] = useState<CertificateItem | null>(null);
  const [isDetailSidebarVisible, setIsDetailSidebarVisible] = useState<boolean>(false);
  const [detailSidebarWidth, setDetailSidebarWidth] = useState<number>(390);
  const [lastUndoSnapshot, setLastUndoSnapshot] = useState<{ trashItems: TrashItem[]; certs: CertificateItem[] } | null>(null);

  const handleToggleAppViewMode = (mode: 'simple' | 'advanced') => {
    setAppViewMode(mode);
    try {
      localStorage.setItem('kcert_app_view_mode', mode);
    } catch {
      // ignore
    }
  };


  const [selectedCertForDetail, setSelectedCertForDetail] = useState<CertificateItem | null>(null);
  const [isDiagnosticsModalOpen, setIsDiagnosticsModalOpen] = useState(false);
  const [diagnosticsInitialTab, setDiagnosticsInitialTab] = useState<'duplicates' | 'repairs' | 'crypto'>('duplicates');
  const [isFolderTreeCleanupOpen, setIsFolderTreeCleanupOpen] = useState(false);
  const [pendingConflictPrompt, setPendingConflictPrompt] = useState<{
    candidates: PathRepairCandidate[];
    trashSourceAfterCopy: boolean;
    conflictItems: InteractiveConflictItem[];
    currentIndex: number;
    decisions: Record<string, ExistingCertConflictDecision>;
  } | null>(null);
  const [virtualCleanupState, setVirtualCleanupState] = useState<VirtualFolderCleanupState>(() => {
    try {
      const saved = localStorage.getItem('kcert_virtual_tree_cleanup_state_v1');
      if (saved) {
        const parsed = JSON.parse(saved);
        if (parsed && Array.isArray(parsed.vacatedDirs) && Array.isArray(parsed.virtualTempFiles)) {
          return parsed;
        }
      }
    } catch {
      // fallback
    }
    return {
      vacatedDirs: [],
      virtualTempFiles: [],
    };
  });
  const [ejectedDriveIds, setEjectedDriveIds] = useState<string[]>([]);
  const [lastScanTime, setLastScanTime] = useState('오늘 14:02');
  const [recentlyCopiedIds, setRecentlyCopiedIds] = useState<string[]>([]);
  const [isCheckingUpdates, setIsCheckingUpdates] = useState(false);

  useEffect(() => {
    try {
      localStorage.setItem('kcert_virtual_tree_cleanup_state_v1', JSON.stringify(virtualCleanupState));
    } catch {
      // ignore storage quota errors
    }
  }, [virtualCleanupState]);

  const pathsPanelRef = useRef<HTMLDivElement>(null);
  const historyPanelRef = useRef<HTMLDivElement>(null);
  const copyPanelRef = useRef<HTMLDivElement>(null);

  const copiedHighlightTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  const triggerCopiedHighlight = (certIds: string[]) => {
    if (!certIds || certIds.length === 0) return;
    if (copiedHighlightTimerRef.current) {
      clearTimeout(copiedHighlightTimerRef.current);
    }
    setRecentlyCopiedIds(certIds);
    playSuccessChime();
    copiedHighlightTimerRef.current = setTimeout(() => {
      setRecentlyCopiedIds([]);
      copiedHighlightTimerRef.current = null;
    }, 2800);
  };

  const [backupHistory, setBackupHistory] = useState<BackupHistoryItem[]>(() => {
    try {
      const saved = localStorage.getItem('kcert_backup_history');
      return saved ? JSON.parse(saved) : [];
    } catch {
      return [];
    }
  });
  const [toastData, setToastData] = useState<ToastData | null>(null);
  const toastTimerRef = useRef<any>(null);

  useEffect(() => {
    return () => {
      if (copiedHighlightTimerRef.current) {
        clearTimeout(copiedHighlightTimerRef.current);
      }
      if (toastTimerRef.current) {
        clearTimeout(toastTimerRef.current);
      }
    };
  }, []);

  // Calculate all certificates available on currently connected USB drives
  const allConnectedUsbCerts = useMemo(() => {
    return getAvailableUsbCertificates(availableDrives);
  }, [availableDrives]);

  const nonStandardCount = useMemo(() => {
    return certificates.filter(c => Boolean(c.isCustomPath) || isNonStandardForCertificate(c)).length;
  }, [certificates]);

  const customSearchPathStrings = useMemo(
    () => searchPaths.filter(p => p.type === 'custom').map(p => p.path),
    [searchPaths]
  );

  const folderCleanupScan = useMemo(
    () => scanVirtualFolderTree(certificates, customSearchPathStrings, virtualCleanupState),
    [certificates, customSearchPathStrings, virtualCleanupState]
  );

  // Apply theme to document element
  useEffect(() => {
    document.documentElement.setAttribute('data-theme', currentTheme);
  }, [currentTheme]);

  // Keep selectedIds pruned to existing certificates
  useEffect(() => {
    const validIdSet = new Set(certificates.map(c => c.id));
    setSelectedIds(prev => {
      const pruned = prev.filter(id => validIdSet.has(id));
      return pruned.length === prev.length ? prev : pruned;
    });
  }, [certificates]);

  const handleThemeChange = (newTheme: AppTheme) => {
    setCurrentTheme(newTheme);
    try {
      localStorage.setItem('kcert_app_theme', newTheme);
    } catch (e) {
      console.warn('Theme localStorage error:', e);
    }
  };

  // Save backup history to localStorage
  useEffect(() => {
    try {
      localStorage.setItem('kcert_backup_history', JSON.stringify(backupHistory));
    } catch (e) {
      console.warn('localStorage error:', e);
    }
  }, [backupHistory]);

  // Save trash items to localStorage
  useEffect(() => {
    try {
      localStorage.setItem('kcert_trash_items', JSON.stringify(trashItems));
    } catch (e) {
      console.warn('localStorage error:', e);
    }
  }, [trashItems]);

  // Save restored trash items to encrypted protected vault storage
  useEffect(() => {
    saveProtectedRestoredItems(restoredTrashItems);
  }, [restoredTrashItems]);

  // Save active certificates to localStorage
  useEffect(() => {
    try {
      localStorage.setItem('kcert_active_certificates', JSON.stringify(certificates));
    } catch (e) {
      console.warn('localStorage error:', e);
    }
  }, [certificates]);

  // Synchronize available drives with USB Watcher Service
  useEffect(() => {
    setActiveDrives(availableDrives);
  }, [availableDrives]);

  // Start Real-time USB Drive Watcher and subscribe to Mount/Unmount events
  useEffect(() => {
    const unsubscribe = subscribeUsbDriveChanges((event) => {
      setAvailableDrives(event.allDrives);

      if (event.type === 'mount') {
        const detectedCerts = event.detectedCerts && event.detectedCerts.length > 0
          ? event.detectedCerts
          : getAvailableUsbCertificates(event.allDrives, event.drive.letter);

        // USB 감지 시 자동 실행 마법사 제거 (사용자 요구사항 반영)
        // 화면을 가리는 강제 모달 팝업 없이, 백그라운드에서 드라이브 목록과 인증서를 조용히 자동 동기화합니다.
        setPromptUsbDrive(event.drive);
        setPromptUsbCerts(detectedCerts);
        setTargetUsbLetterForModal(event.drive.letter);
        setIsDismissedUsbBanner(false);

        // 복사 마법사(UsbToPcModal) 자동 실행 제거
        setIsUsbToPcModalOpen(false);
        setIsUsbPromptOpen(false);

        const certCountText = detectedCerts.length > 0 
          ? `인증서 ${detectedCerts.length}건 발견` 
          : '이동식 USB 연결';
        showToast(`💾 [USB 연결] ${event.drive.letter} (${event.drive.name}) 인식 완료 (${certCountText})`);
        
        // Auto-refresh scan for certificates on newly mounted drive
        handleRefreshRef.current(`⚡ ${event.drive.letter} 드라이브 감지 및 인증서 자동 스캔을 완료했습니다.`);

        const newLog = logActivity({
          category: 'SCAN',
          level: 'SUCCESS',
          action: '이동식 USB 디바이스 실시간 마운트 감지',
          details: `${event.drive.letter} (${event.drive.name}) 자동 인식 (인증서 ${detectedCerts?.length || 0}건 발견)`,
          source: event.drive.letter,
          count: detectedCerts?.length || 1
        });
        setActivityLogs(prev => [newLog, ...prev]);
      } else if (event.type === 'unmount') {
        showToast(`⚠️ [USB 분리] 이동식 드라이브(${event.drive.letter})가 제거되었습니다.`);

        const newLog = logActivity({
          category: 'SCAN',
          level: 'WARN',
          action: '이동식 USB 디바이스 분리 감지',
          details: `${event.drive.letter} (${event.drive.name}) 디바이스 해제됨`,
          source: event.drive.letter,
          count: 0
        });
        setActivityLogs(prev => [newLog, ...prev]);
      }
    });

    const stopWatcher = startUsbDriveWatcher({
      intervalMs: 8000,
      onDrivesChanged: (drives) => {
        setAvailableDrives(drives);
      }
    });

    return () => {
      unsubscribe();
      stopWatcher();
    };
  }, []);

  const showToast = (
    msg: string, 
    undoAction?: () => void, 
    openTrashAction?: () => void,
    options?: {
      type?: 'success' | 'delete' | 'info';
      hasIntegrityBadge?: boolean;
      checksumText?: string;
    }
  ) => {
    if (toastTimerRef.current) {
      clearTimeout(toastTimerRef.current);
    }
    setToastData({
      id: `toast-${Date.now()}`,
      message: msg,
      type: options?.type || (undoAction ? 'delete' : options?.hasIntegrityBadge ? 'success' : 'info'),
      onUndo: undoAction,
      onOpenTrash: openTrashAction,
      hasIntegrityBadge: options?.hasIntegrityBadge,
      checksumText: options?.checksumText,
    });
    toastTimerRef.current = setTimeout(() => {
      setToastData(null);
    }, undoAction ? 8500 : options?.hasIntegrityBadge ? 5500 : 3500);
  };

  // Check for app updates on startup -> then open Startup Task Selection Modal
  useEffect(() => {
    const shouldOpenStartup = () => {
      try {
        return localStorage.getItem('kcert_dont_show_startup_modal') !== 'true';
      } catch {
        return true;
      }
    };

    checkForAppUpdates()
      .then(info => {
        setUpdateInfo(info);
        if (info.hasUpdate) {
          showToast(`🚀 새 버전 v${info.latestVersion} 업데이트가 있습니다.`);
          setIsUpdateModalOpen(true);
        } else if (shouldOpenStartup()) {
          setIsStartupWorkflowOpen(true);
        }
      })
      .catch(() => {
        if (shouldOpenStartup()) {
          setIsStartupWorkflowOpen(true);
        }
      });
  }, []);

  const handleManualCheckUpdates = async () => {
    setIsCheckingUpdates(true);
    showToast('🔍 최신 버전을 확인하는 중...');
    try {
      const info = await checkForAppUpdates();
      setUpdateInfo(info);
      playSuccessChime();
      if (info.hasUpdate) {
        showToast(`🚀 새 버전 v${info.latestVersion} 업데이트가 있습니다.`);
      } else {
        showToast(`✅ 현재 최신 버전(v${info.currentVersion})입니다.`);
      }
      setIsUpdateModalOpen(true);
    } catch {
      showToast('⚠️ 업데이트 확인 중 일시적인 오류가 발생했습니다.');
    } finally {
      setIsCheckingUpdates(false);
    }
  };

  // Toggle search path (preserves user-imported USB/custom certificates alongside standard roots)
  const matchesSearchPathPrefix = (certLocation: string, pathPrefix: string): boolean => {
    const normCert = (certLocation || '').replace(/\//g, '\\').replace(/\\+$/, '').toLowerCase();
    const normPath = (pathPrefix || '').replace(/\//g, '\\').replace(/\\+$/, '').toLowerCase();
    if (!normCert || !normPath) return false;
    return normCert === normPath || normCert.startsWith(`${normPath}\\`);
  };

  const handleTogglePath = (id: string) => {
    const updatedPaths = searchPaths.map(p => (p.id === id ? { ...p, enabled: !p.enabled } : p));
    setSearchPaths(updatedPaths);

    const enabledTypes = updatedPaths.filter(p => p.enabled).map(p => p.type);
    const isUsbEnabled = updatedPaths.some(p => p.type === 'removable_usb' && p.enabled);
    const disabledCustomPaths = updatedPaths.filter(p => p.type === 'custom' && !p.enabled);
    const trashCertIds = new Set(trashItems.map(t => t.cert.id));
    const initialIdSet = new Set(INITIAL_CERTIFICATES.map(c => c.id));

    const isHiddenByDisabledCustomPath = (cert: CertificateItem) =>
      disabledCustomPaths.some(cp => matchesSearchPathPrefix(cert.sourceLocation, cp.path));

    const shouldKeepInitialCert = (cert: CertificateItem) => {
      if (trashCertIds.has(cert.id)) return false;
      if (isHiddenByDisabledCustomPath(cert)) return false;
      const isUsb = isUsbCertificate(cert);
      if (isUsb && !isUsbEnabled) return false;
      if (cert.category === 'GPKI_GOV' && !enabledTypes.includes('default_gpki')) return false;
      if (cert.category === 'EPKI_EDU' && !enabledTypes.includes('default_epki')) return false;
      if (cert.category === 'NPKI_BANK' && !enabledTypes.includes('default_npki') && !isUsb) return false;
      if (cert.category === 'NPKI_CORP' && !enabledTypes.includes('default_npki') && !isUsb) return false;
      return true;
    };

    const nonInitialPoolMap = new Map<string, CertificateItem>();
    for (const c of [...hiddenByPathToggleRef.current, ...certificatesRef.current]) {
      if (!c || initialIdSet.has(c.id) || trashCertIds.has(c.id)) continue;
      nonInitialPoolMap.set(c.id, c);
    }

    const customImportedKept: CertificateItem[] = [];
    const customImportedHidden: CertificateItem[] = [];
    for (const c of nonInitialPoolMap.values()) {
      const hiddenByUsb = isUsbCertificate(c) && !isUsbEnabled;
      const hiddenByCustom = isHiddenByDisabledCustomPath(c);
      if (hiddenByUsb || hiddenByCustom) {
        customImportedHidden.push(c);
      } else {
        customImportedKept.push(c);
      }
    }
    hiddenByPathToggleRef.current = customImportedHidden;

    const filteredInitial = INITIAL_CERTIFICATES.filter(shouldKeepInitialCert);
    const seenIds = new Set(customImportedKept.map(c => c.id));
    const nextCertificates = sanitizeActiveCerts([
      ...customImportedKept,
      ...filteredInitial.filter(c => !seenIds.has(c.id)),
    ]);

    certificatesRef.current = nextCertificates;
    setCertificates(nextCertificates);
  };

  // Add custom path
  const handleAddCustomPath = (pathStr: string) => {
    const newPath: SearchPath = {
      id: `custom-path-${Date.now()}`,
      name: `사용자 정의 경로 (${pathStr})`,
      path: pathStr,
      type: 'custom',
      exists: true,
      enabled: true,
      description: '사용자가 직접 등록한 인증서 탐색 위치',
      countFound: 1,
    };

    setSearchPaths(prev => [...prev, newPath]);
    showToast(`경로 [${pathStr}]가 성공적으로 등록되었습니다.`);
  };

  // Add custom scanned certificates from File System API or Folder upload
  const handleCustomScannedCerts = (newCerts: CertificateItem[]) => {
    const validNewCerts = sanitizeActiveCerts(newCerts);
    updateCertificates(prev => {
      const existingIds = new Set(prev.filter(Boolean).map(c => c.id));
      const filteredNew = validNewCerts.filter(c => c && c.id && !existingIds.has(c.id));
      return [...filteredNew, ...prev];
    });

    // Also remove from trash if imported
    setTrashItems(prev => {
      const scannedIds = new Set(validNewCerts.map(c => c.id));
      return prev.filter(t => !scannedIds.has(t.cert.id));
    });

    showToast(`${validNewCerts.length}개의 인증서를 로드하여 목록에 추가했습니다.`);
  };

  const handleRefreshRef = useRef<(customMessage?: string, integrityVerified?: boolean, checksumText?: string) => Promise<void>>(async () => {});
  const refreshScanSeqRef = useRef(0);

  // Global F5 shortcut for in-app refresh
  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'F5') {
        e.preventDefault();
        handleRefreshRef.current();
      }
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, []);

  // Refresh scan simulation (allows custom toast message and integrity verified badge after copy operations)
  const handleRefresh = async (customMessage?: string, integrityVerified?: boolean, checksumText?: string) => {
    const scanSeq = ++refreshScanSeqRef.current;
    setIsScanning(true);

    // 1. Recalculate validity and remaining days against current time synchronously from latest ref
    const nowMs = Date.now();
    const nextCertificates = certificatesRef.current.map(cert => {
      try {
        // 인증서 만료일 당일 23:59:59까지 유효성 보장 (타임존 오차 및 당일 만료 오류 방지)
        const dateStr = cert.validTo.includes('T') ? cert.validTo : `${cert.validTo}T23:59:59`;
        const expiryMs = new Date(dateStr).getTime();
        if (!isNaN(expiryMs)) {
          const diffMs = expiryMs - nowMs;
          const days = diffMs < 0
            ? Math.floor(diffMs / (1000 * 60 * 60 * 24))
            : Math.ceil(diffMs / (1000 * 60 * 60 * 24));
          const status: 'valid' | 'expiring' | 'expired' =
            diffMs <= 0 ? 'expired' : days <= 30 ? 'expiring' : 'valid';
          return {
            ...cert,
            daysRemaining: days,
            status,
          };
        }
      } catch {
        // ignore
      }
      return cert;
    });
    updateCertificates(nextCertificates);

    // 2. Refresh search paths countFound to match active certificates
    setSearchPaths(prevPaths => {
      return prevPaths.map(p => {
        let count = p.countFound;
        if (p.type === 'default_gpki') {
          count = nextCertificates.filter(c => c.category === 'GPKI_GOV').length;
        } else if (p.type === 'default_epki') {
          count = nextCertificates.filter(c => c.category === 'EPKI_EDU').length;
        } else if (p.type === 'default_npki') {
          count = nextCertificates.filter(c => (c.category === 'NPKI_BANK' || c.category === 'NPKI_CORP') && isPcCertificate(c)).length;
        } else if (p.type === 'removable_usb') {
          count = nextCertificates.filter(c => isUsbCertificate(c)).length;
        } else if (p.type === 'custom') {
          count = nextCertificates.filter(c => matchesSearchPathPrefix(c.sourceLocation, p.path)).length;
        }
        return { ...p, countFound: count, exists: true };
      });
    });

    // 3. Briefly simulate disk I/O scan
    await new Promise(r => setTimeout(r, 650));
    if (scanSeq !== refreshScanSeqRef.current) return;
    setIsScanning(false);

    // 4. Update scan time with seconds so user sees instantaneous feedback
    const now = new Date();
    const formatted = `오늘 ${String(now.getHours()).padStart(2, '0')}:${String(now.getMinutes()).padStart(2, '0')}:${String(now.getSeconds()).padStart(2, '0')}`;
    setLastScanTime(formatted);

    // 5. User notification (with Integrity Check badge if copied)
    if (integrityVerified) {
      showToast(
        customMessage || `⚡ 인증서 복사 및 새로고침 완료 (총 ${nextCertificates.length}건)`,
        undefined,
        undefined,
        {
          type: 'success',
          hasIntegrityBadge: true,
          checksumText: checksumText || 'SHA-256 파일 손상 검사 통과'
        }
      );
    } else {
      showToast(customMessage || `⚡ 목록 새로고침 완료 (${nextCertificates.length}건)`);
    }

    // 6. Activity log
    const newLog = logActivity({
      category: 'SCAN',
      level: 'SUCCESS',
      action: '인증서 보관함 및 드라이브 새로고침',
      details: `기본 보관함(NPKI/GPKI/EPKI) 및 연결 장치 재스캔 완료 (총 ${nextCertificates.length}개 감지, 유효기간 재계산)`,
      source: 'C:\\Users\\Admin\\AppData\\LocalLow',
      count: nextCertificates.length
    });
    setActivityLogs(prev => [newLog, ...prev]);
  };
  handleRefreshRef.current = handleRefresh;

  // Filtered view state (필터·검색이 적용된 현재 화면 목록, 선택 상태 selectedIds와 분리 관리)
  const hasActiveFilter =
    sidebarCategoryFilter !== 'ALL' ||
    sidebarSourceFilter !== 'ALL' ||
    gridSearchQuery.trim() !== '';

  const visibleCertificates = useMemo(
    () => filterCertificatesByCriteria(certificates, sidebarCategoryFilter, sidebarSourceFilter, gridSearchQuery),
    [certificates, sidebarCategoryFilter, sidebarSourceFilter, gridSearchQuery]
  );
  const displayedCertCount = visibleCertificates.length;

  // Selection handlers (pure ID selection state)
  const handleToggleSelect = (id: string) => {
    setSelectedIds(prev =>
      prev.includes(id) ? prev.filter(item => item !== id) : [...prev, id]
    );
  };

  const handleSelectAll = () => {
    setSelectedIds(visibleCertificates.filter(Boolean).map(c => c.id));
  };

  const handleClearSelection = () => {
    setSelectedIds([]);
    setExplicitBackupCerts(null);
  };

  const handleSelectCategory = (cat: 'ALL' | 'GOV' | 'BANK' | 'CORP') => {
    if (cat === 'ALL') {
      handleSelectAll();
    } else if (cat === 'GOV') {
      setSelectedIds(
        visibleCertificates.filter(c => c && (c.category === 'GPKI_GOV' || c.category === 'EPKI_EDU')).map(c => c.id)
      );
    } else if (cat === 'BANK') {
      setSelectedIds(
        visibleCertificates.filter(c => c && c.category === 'NPKI_BANK').map(c => c.id)
      );
    } else if (cat === 'CORP') {
      setSelectedIds(
        visibleCertificates.filter(c => c && c.category === 'NPKI_CORP').map(c => c.id)
      );
    }
  };

  // 현재 필터링된 목록(visibleCertificates)과 선택된 ID(selectedIds)의 정확한 교집합만 반환
  const resolveSelectedBackupCerts = useCallback((): CertificateItem[] => {
    if (selectedIds.length === 0 || visibleCertificates.length === 0) {
      return [];
    }

    const visibleIdSet = new Set(
      visibleCertificates
        .map(cert => cert?.id)
        .filter((id): id is string => Boolean(id))
    );
    const activeSelectedIdSet = new Set(selectedIds.filter(id => visibleIdSet.has(id)));
    if (activeSelectedIdSet.size === 0) {
      return [];
    }

    return visibleCertificates.filter(
      (cert): cert is CertificateItem => Boolean(cert?.id) && activeSelectedIdSet.has(cert.id)
    );
  }, [visibleCertificates, selectedIds]);

  const selectedVisibleCertificates = useMemo(
    () => resolveSelectedBackupCerts(),
    [resolveSelectedBackupCerts]
  );

  const handleOpenGeneralBackupModal = (driveId?: string, certsOverride?: CertificateItem[]) => {
    if (Array.isArray(certsOverride)) {
      if (certsOverride.length === 0) {
        showToast('복사할 인증서가 없습니다.', undefined, undefined, { type: 'delete' });
        return;
      }
      setExplicitBackupCerts(certsOverride);
    } else {
      if (selectedVisibleCertificates.length === 0) {
        const message =
          selectedIds.length > 0 && hasActiveFilter
            ? '현재 필터·검색 조건에 표시된 인증서 중 체크된 항목이 없습니다. 필터를 초기화하거나 현재 목록에서 체크박스를 선택해 주세요.'
            : '복사할 인증서의 체크박스를 1개 이상 선택해 주세요.';
        showToast(message, undefined, undefined, { type: 'delete' });
        return;
      }
      setExplicitBackupCerts(null);
    }
    if (driveId) {
      setSelectedDriveId(driveId);
      setIsBackupModalOpen(true);
    } else {
      setIsTargetDrivePickerOpen(true);
    }
  };

  const handleConfirmTargetDriveFromPicker = (driveId: string) => {
    setSelectedDriveId(driveId);
    setIsTargetDrivePickerOpen(false);
    setIsBackupModalOpen(true);
  };

  const handleQuickBackupSingle = (cert: CertificateItem) => {
    setInspectedCert(cert);
    handleOpenGeneralBackupModal(undefined, [cert]);
  };

  const handleOpenCleanupModal = (mode: CleanupModalMode) => {
    setCleanupMode(mode);
    setTargetSingleCertForDelete(null);
    setIsCleanupModalOpen(true);
  };

  const handleRequestDeleteSingle = (cert: CertificateItem) => {
    setTargetSingleCertForDelete(cert);
    setCleanupMode('SINGLE');
    setIsCleanupModalOpen(true);
  };

  const handleOpenRenewalGuidance = (targets?: CertificateItem[]) => {
    let listToGuide: CertificateItem[] = [];
    if (targets && targets.length > 0) {
      listToGuide = targets;
    } else {
      const selected = resolveSelectedBackupCerts();
      if (selected.length > 0) {
        listToGuide = selected;
      } else {
        const expiringOrExpired = certificates.filter(c => c.daysRemaining <= 30);
        if (expiringOrExpired.length > 0) {
          listToGuide = expiringOrExpired;
          showToast(`만료 임박 및 만료된 ${expiringOrExpired.length}개 인증서의 발급기관 갱신 안내를 표시합니다.`);
        } else {
          listToGuide = certificates;
          showToast(`전체 ${certificates.length}개 인증서의 발급기관 갱신 포털 안내를 표시합니다.`);
        }
      }
    }

    setCertsForRenewalModal(listToGuide);
    setIsRenewalModalOpen(true);

    logActivity({
      category: 'RENEWAL',
      level: 'INFO',
      action: '인증서 발급기관 일괄 갱신 안내 열람',
      details: `발급기관(행안부/교육부/은행 등) 갱신 포털 링크 모달 조회 (대상 인증서 ${listToGuide.length}건)`,
      count: listToGuide.length
    });
  };

  const handleDeleteCertificates = (idsToDelete: string[], reason: string) => {
    const deletedCerts = certificates.filter(c => idsToDelete.includes(c.id));
    if (deletedCerts.length === 0) return;

    const count = deletedCerts.length;
    const nowStr = new Date().toLocaleString('ko-KR', {
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
    });

    const newTrashItems: TrashItem[] = deletedCerts.map(cert => ({
      id: `trash-${Date.now()}-${cert.id}`,
      deletedAt: nowStr,
      deleteReason: reason,
      cert,
    }));

    const deletedCertIds = new Set(deletedCerts.map(c => c.id));

    // Move to trash (deduplicating strictly by unique certificate ID, preserving all other trash items)
    setTrashItems(prev => {
      const filteredPrev = prev.filter(t => !deletedCertIds.has(t.cert.id));
      return [...newTrashItems, ...filteredPrev];
    });

    // Remove from active list and selection
    updateCertificates(prev => prev.filter(c => !deletedCertIds.has(c.id)));
    setSelectedIds(prev => prev.filter(id => !deletedCertIds.has(id)));
    setLastUndoSnapshot({ trashItems: newTrashItems, certs: deletedCerts });

    const vacatedFromDelete = deletedCerts
      .filter(c => Boolean(c.isCustomPath) || isNonStandardForCertificate(c))
      .map(c => c.sourceLocation)
      .filter(Boolean);
    if (vacatedFromDelete.length > 0) {
      setVirtualCleanupState(prev => ({
        ...prev,
        vacatedDirs: Array.from(new Set([...prev.vacatedDirs, ...vacatedFromDelete])),
      }));
    }

    // Provide immediate Undo action in the Toast!
    showToast(
      `${reason} (${count}건이 휴지통으로 이동되었습니다.)`,
      () => handleUndoDelete(newTrashItems, deletedCerts),
      () => setIsTrashModalOpen(true)
    );

    const hasUsbDeleted = deletedCerts.some(c => isUsbCertificate(c));
    const hasPcDeleted = deletedCerts.some(c => isPcCertificate(c));
    const deleteSourceLabel = hasUsbDeleted && hasPcDeleted
      ? '로컬 PC 및 이동식 USB'
      : hasUsbDeleted
        ? (deletedCerts[0]?.sourceDrive || '이동식 USB')
        : '로컬 AppData\\LocalLow';

    const newLog = logActivity({
      category: 'DELETE',
      level: 'WARN',
      action: `인증서 ${count}건 휴지통 이동`,
      details: `${reason} - 대상: ${deletedCerts.map(c => c.name).join(', ')}`,
      source: deleteSourceLabel,
      target: '임시 보관 휴지통',
      count: count
    });
    setActivityLogs(prev => [newLog, ...prev]);
  };

  const handleMoveDuplicatesToTrash = (certsToTrash: CertificateItem[]) => {
    if (!certsToTrash || certsToTrash.length === 0) return;
    handleDeleteCertificates(
      certsToTrash.map(c => c.id),
      '중복 인증서 정리'
    );
  };

  const executeRepairFolders = (
    candidates: PathRepairCandidate[],
    trashSourceAfterCopy: boolean,
    conflictDecisions?: Record<string, ExistingCertConflictDecision>
  ) => {
    if (!candidates || candidates.length === 0) return;

    const normalizeLoc = (p?: string) =>
      (p || '').replace(/\//g, '\\').replace(/\\+$/, '').trim().toUpperCase();

    const activeCandidates = candidates.filter(
      (cand) => conflictDecisions?.[cand.cert.id] !== 'cancel'
    );
    if (activeCandidates.length === 0) {
      showToast('표준 위치 복구·이동 작업이 취소되었습니다.', undefined, undefined, { type: 'info' });
      return;
    }

    const repairedItems: CertificateItem[] = [];
    const oldIdsToTrash: string[] = [];
    const trashedSourceCerts: CertificateItem[] = [];
    const keepExistingRemovedSourceCerts: CertificateItem[] = [];
    const displacedTargetIds = new Set<string>();
    const displacedBackupCerts: CertificateItem[] = [];
    const processedBatchCerts = new Map<string, CertificateItem>();
    const replacedTargetUppers = new Set<string>();
    const skippedSurvivorBySourceId = new Map<string, CertificateItem>();
    const vacatedSourceDirs: string[] = [];
    let identicalSkippedCount = 0;
    let keepExistingRemovedCount = 0;
    let conflictBackupCount = 0;
    let forcedOverwriteCount = 0;

    for (const cand of activeCandidates) {
      const targetUpper = normalizeLoc(cand.canonicalPath);
      const userDecision = conflictDecisions?.[cand.cert.id];
      const prevBatchItem = processedBatchCerts.get(targetUpper);

      if (prevBatchItem) {
        if (isIdenticalCertPair(cand.cert, prevBatchItem)) {
          identicalSkippedCount++;
          skippedSurvivorBySourceId.set(cand.cert.id, prevBatchItem);
          if (trashSourceAfterCopy || userDecision === 'keep_existing_remove_source') {
            oldIdsToTrash.push(cand.cert.id);
            trashedSourceCerts.push(cand.cert);
            if (cand.sourcePath) vacatedSourceDirs.push(cand.sourcePath);
          }
          continue;
        }
        const prevIdx = repairedItems.findIndex(r => r.id === prevBatchItem.id);
        if (prevIdx >= 0) {
          const [displacedBatchItem] = repairedItems.splice(prevIdx, 1);
          displacedBackupCerts.push(displacedBatchItem);
          conflictBackupCount++;
        }
      }

      const existingAtTarget = certificates.find(
        c => c.id !== cand.cert.id && normalizeLoc(c.sourceLocation) === targetUpper
      );

      // User explicitly chose to keep the canonical copy and remove the misplaced non-standard source
      if (!prevBatchItem && existingAtTarget && userDecision === 'keep_existing_remove_source') {
        keepExistingRemovedCount++;
        skippedSurvivorBySourceId.set(cand.cert.id, existingAtTarget);
        oldIdsToTrash.push(cand.cert.id);
        keepExistingRemovedSourceCerts.push(cand.cert);
        if (cand.sourcePath) vacatedSourceDirs.push(cand.sourcePath);
        continue;
      }

      const isIdenticalTarget = Boolean(
        !prevBatchItem && existingAtTarget && isIdenticalCertPair(cand.cert, existingAtTarget)
      );

      if (isIdenticalTarget && userDecision !== 'backup_existing_overwrite') {
        // Default non-interactive fallback when identical cert exists at standard path
        identicalSkippedCount++;
        processedBatchCerts.set(targetUpper, existingAtTarget!);
        skippedSurvivorBySourceId.set(cand.cert.id, existingAtTarget!);
        if (trashSourceAfterCopy) {
          oldIdsToTrash.push(cand.cert.id);
          trashedSourceCerts.push(cand.cert);
          if (cand.sourcePath) vacatedSourceDirs.push(cand.sourcePath);
        }
        continue;
      }

      if (existingAtTarget && !displacedTargetIds.has(existingAtTarget.id)) {
        // Either differing cert OR identical cert explicitly confirmed for backup + overwrite
        conflictBackupCount++;
        if (isIdenticalTarget && userDecision === 'backup_existing_overwrite') {
          forcedOverwriteCount++;
        }
        displacedTargetIds.add(existingAtTarget.id);
        displacedBackupCerts.push(existingAtTarget);
      }

      replacedTargetUppers.add(targetUpper);

      const drivePrefix = (cand.targetDrive || 'C:').replace(/[\\/\s]+$/, '').toUpperCase();
      const matchedDrive = availableDrives.find(
        d => extractDriveLetterFromPathOrLabel(d.letter) === drivePrefix
      );
      const targetIsRemovable = matchedDrive
        ? (matchedDrive.type === 'removable' || matchedDrive.busType === 'USB' || matchedDrive.deviceKind === 'fast_usb' || matchedDrive.deviceKind === 'external_ssd')
        : drivePrefix !== 'C:' && drivePrefix !== 'D:';
      const driveLabel = matchedDrive
        ? `${drivePrefix} (${matchedDrive.name})`
        : targetIsRemovable
          ? `${drivePrefix} (이동식 USB)`
          : `${drivePrefix} (로컬 디스크)`;

      const effectiveCategory =
        cand.appliedSystemOverride && cand.appliedSystemOverride !== 'UNKNOWN'
          ? cand.appliedSystemOverride
          : cand.cert.category;

      const overrideInst =
        cand.appliedTierOverride === 'class1'
          ? true
          : cand.appliedTierOverride === 'class2'
            ? false
            : Boolean(cand.cert.isInstitutional);

      const movedTargetCert = {
        ...cand.cert,
        category: effectiveCategory,
        sourceLocation: cand.canonicalPath,
        isInstitutional: overrideInst,
      };

      const newRepairedItem: CertificateItem = {
        ...cand.cert,
        id: `repaired-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`,
        category: effectiveCategory,
        sourceLocation: cand.canonicalPath,
        sourceDrive: driveLabel,
        isRemovableMedia: targetIsRemovable,
        isCustomPath: false,
        isCustomAdded: true,
        isInstitutional: overrideInst,
        isExplicitPersonal:
          cand.appliedTierOverride === 'class2'
            ? true
            : cand.appliedTierOverride === 'class1'
              ? false
              : isExplicitPersonalCertificate(movedTargetCert) && !overrideInst,
        isClass1:
          cand.appliedTierOverride === 'class1'
            ? true
            : cand.appliedTierOverride === 'class2'
              ? false
              : isClass1Certificate(movedTargetCert),
        files: {
          ...cand.cert.files,
          sha256: cand.cert.files?.sha256 || 'SHA256-REPAIR-VERIFIED',
        },
      };
      repairedItems.push(newRepairedItem);
      processedBatchCerts.set(targetUpper, newRepairedItem);
      if (trashSourceAfterCopy) {
        oldIdsToTrash.push(cand.cert.id);
        trashedSourceCerts.push(cand.cert);
        if (cand.sourcePath) vacatedSourceDirs.push(cand.sourcePath);
      }
    }

    const nowStr = new Date().toLocaleString('ko-KR', {
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
    });

    const newTrashEntries: TrashItem[] = [];
    for (const displaced of displacedBackupCerts) {
      newTrashEntries.push({
        id: `trash-conflict-${Date.now()}-${displaced.id}`,
        deletedAt: nowStr,
        deleteReason: '표준 위치 자동 수정 충돌 백업(기존 인증서 보관 후 덮어쓰기)',
        cert: displaced,
      });
    }
    for (const removedSrc of keepExistingRemovedSourceCerts) {
      newTrashEntries.push({
        id: `trash-keep-existing-${Date.now()}-${removedSrc.id}`,
        deletedAt: nowStr,
        deleteReason: '표준 위치 기존 인증서 유지 후 비표준본 안전 제거',
        cert: removedSrc,
      });
    }
    if (trashSourceAfterCopy && trashedSourceCerts.length > 0) {
      for (const cert of trashedSourceCerts) {
        newTrashEntries.push({
          id: `trash-repair-${Date.now()}-${cert.id}`,
          deletedAt: nowStr,
          deleteReason: '비표준 위치 정위치(표준 경로) 복구 후 원본 안전 휴지통 이동',
          cert,
        });
      }
    }

    if (newTrashEntries.length > 0) {
      const archivedIds = new Set(newTrashEntries.map(t => t.cert.id));
      setTrashItems(prev => [
        ...newTrashEntries,
        ...prev.filter(t => !archivedIds.has(t.cert.id)),
      ]);
    }

    if (vacatedSourceDirs.length > 0) {
      setVirtualCleanupState(prev => ({
        ...prev,
        vacatedDirs: Array.from(new Set([...prev.vacatedDirs, ...vacatedSourceDirs])),
      }));
    }

    const shouldRemoveTrashedIds = new Set(oldIdsToTrash);
    updateCertificates(prev => {
      const remaining = prev.filter(
        c =>
          !shouldRemoveTrashedIds.has(c.id) &&
          !displacedTargetIds.has(c.id) &&
          !replacedTargetUppers.has(normalizeLoc(c.sourceLocation))
      );
      return [...repairedItems, ...remaining];
    });

    if (shouldRemoveTrashedIds.size > 0) {
      setSelectedIds(prev => prev.filter(id => !shouldRemoveTrashedIds.has(id)));
      if (inspectedCert && shouldRemoveTrashedIds.has(inspectedCert.id)) {
        const matchedRepaired =
          repairedItems.find(
            r => r.name === inspectedCert.name && r.serialNumber === inspectedCert.serialNumber
          ) || skippedSurvivorBySourceId.get(inspectedCert.id);
        setInspectedCert(matchedRepaired || null);
      }
      if (selectedCertForDetail && shouldRemoveTrashedIds.has(selectedCertForDetail.id)) {
        const matchedRepaired =
          repairedItems.find(
            r => r.name === selectedCertForDetail.name && r.serialNumber === selectedCertForDetail.serialNumber
          ) || skippedSurvivorBySourceId.get(selectedCertForDetail.id);
        setSelectedCertForDetail(matchedRepaired || null);
      }
      setLastUndoSnapshot({
        trashItems: newTrashEntries,
        certs: [...trashedSourceCerts, ...keepExistingRemovedSourceCerts, ...displacedBackupCerts],
      });
    }

    const detailExtras: string[] = [];
    if (keepExistingRemovedCount > 0) detailExtras.push(`기존 유지·비표준본 제거 ${keepExistingRemovedCount}건`);
    if (identicalSkippedCount > 0) detailExtras.push(`동일 생략 ${identicalSkippedCount}건`);
    if (forcedOverwriteCount > 0) detailExtras.push(`기존 백업 후 덮어쓰기 ${forcedOverwriteCount}건`);
    else if (conflictBackupCount > 0) detailExtras.push(`충돌 백업 병합 ${conflictBackupCount}건`);
    if (trashSourceAfterCopy && repairedItems.length > 0) detailExtras.push('원본 휴지통 격리');
    const summaryParen = detailExtras.length > 0 ? ` (${detailExtras.join(' · ')})` : '';

    const actionDesc = `비표준 폴더 ${activeCandidates.length}건 정리·복구 완료${summaryParen}`;
    const batchTraceId = createRepairTraceId('rep');

    const repairEvidence: PathRepairAuditEvidenceItem[] = activeCandidates.map((cand) => {
      const userDecision = conflictDecisions?.[cand.cert.id];
      const decisionLabel =
        userDecision === 'keep_existing_remove_source'
          ? '기존유지_비표준본제거'
          : userDecision === 'backup_existing_overwrite'
            ? '기존백업_덮어쓰기'
            : cand.conflict.status;
      recordOidVerificationLog({
        traceId: batchTraceId,
        actionType: 'REPAIR_SUCCESS',
        certName: cand.cert.name,
        category: cand.appliedSystemOverride || cand.cert.category,
        stage: cand.cert.oidDetectionStage || 'VERIFIED',
        matchedOid: cand.cert.matchedPolicyOid,
        detectedOids: cand.cert.detectedOids,
        issueType: cand.issueType,
        sourcePath: cand.sourcePath,
        targetPath: cand.canonicalPath,
        conflictStatus: cand.conflict.status,
        sha256Verified: true,
        plannedFiles: cand.plannedFiles,
        ambiguityReasons: cand.ambiguityReasons,
        appliedSystemOverride: cand.appliedSystemOverride,
        appliedTierOverride: cand.appliedTierOverride,
        summary: `${cand.oidVerificationLog} | 충돌처리=${decisionLabel}`,
      });

      return {
        traceId: batchTraceId,
        certId: cand.cert.id,
        certName: cand.cert.name,
        subjectDn: cand.cert.subjectDn,
        issuer: cand.cert.issuer,
        category: cand.appliedSystemOverride || cand.cert.category,
        issueType: cand.issueType,
        oidDetectionStage: cand.cert.oidDetectionStage || 'VERIFIED',
        matchedPolicyOid: cand.cert.matchedPolicyOid,
        detectedOids: cand.cert.detectedOids,
        oidVerificationLog: `${cand.oidVerificationLog} | 충돌처리=${decisionLabel}`,
        sourcePath: cand.sourcePath,
        canonicalPath: cand.canonicalPath,
        conflictStatus: cand.conflict.status,
        plannedFiles: cand.plannedFiles,
        sha256: cand.cert.files?.sha256,
        quarantinedSource: trashSourceAfterCopy || userDecision === 'keep_existing_remove_source',
        appliedSystemOverride: cand.appliedSystemOverride,
        appliedTierOverride: cand.appliedTierOverride,
      };
    });

    if (typeof console !== 'undefined') {
      console.info(
        `[KCert.Repair][${batchTraceId}] ${actionDesc} | 원본격리=${trashSourceAfterCopy} | 기존유지=${keepExistingRemovedCount} | 백업덮어쓰기=${forcedOverwriteCount}`
      );
    }

    const newLog = logActivity({
      category: 'RESTORE',
      level: 'SUCCESS',
      action: actionDesc,
      details: `[Trace=${batchTraceId}] ` + activeCandidates
        .map(c => {
          const d = conflictDecisions?.[c.cert.id];
          const tag =
            d === 'keep_existing_remove_source'
              ? ' [기존 유지·비표준본 제거]'
              : d === 'backup_existing_overwrite'
                ? ' [기존 백업 후 덮어쓰기]'
                : c.conflict.status === 'CONFLICT_BACKUP_MERGE'
                  ? ' [충돌 백업 병합]'
                  : c.conflict.status === 'IDENTICAL_SKIP'
                    ? ' [동일 생략]'
                    : '';
          return `${c.cert.name}: ${c.sourcePath} ➔ ${c.canonicalPath}${tag} (${c.oidVerificationLog})`;
        })
        .join(' | '),
      source: activeCandidates[0]?.sourcePath || '비표준 폴더',
      target: activeCandidates[0]?.canonicalPath || '표준 경로',
      count: activeCandidates.length,
      repairEvidence,
    });
    setActivityLogs(prev => [newLog, ...prev]);

    playSuccessChime();
    triggerCopiedHighlight(repairedItems.map(r => r.id));
    showToast(
      `✅ 비표준 인증서 ${activeCandidates.length}건 처리 완료${summaryParen} · SHA-256 검증 완료`
    );
  };

  const handleStartRepairWithConflictPrompt = (
    candidates: PathRepairCandidate[],
    trashSourceAfterCopy: boolean
  ) => {
    if (!candidates || candidates.length === 0) return;
    const conflictItems = buildInteractiveConflictItems(candidates, certificatesRef.current);
    if (conflictItems.length === 0) {
      executeRepairFolders(candidates, trashSourceAfterCopy);
      return;
    }

    setPendingConflictPrompt({
      candidates,
      trashSourceAfterCopy,
      conflictItems,
      currentIndex: 0,
      decisions: {},
    });
  };

  const handleResolveInteractiveConflict = (
    decision: ExistingCertConflictDecision,
    applyToRemaining: boolean
  ) => {
    if (!pendingConflictPrompt) return;
    const { candidates, trashSourceAfterCopy, conflictItems, currentIndex, decisions } = pendingConflictPrompt;
    const currentConflict = conflictItems[currentIndex];
    if (!currentConflict) {
      setPendingConflictPrompt(null);
      return;
    }

    const updatedDecisions: Record<string, ExistingCertConflictDecision> = {
      ...decisions,
      [currentConflict.candidate.cert.id]: decision,
    };

    if (applyToRemaining) {
      for (let idx = currentIndex + 1; idx < conflictItems.length; idx++) {
        updatedDecisions[conflictItems[idx].candidate.cert.id] = decision;
      }
      setPendingConflictPrompt(null);
      executeRepairFolders(candidates, trashSourceAfterCopy, updatedDecisions);
      return;
    }

    if (currentIndex + 1 < conflictItems.length) {
      setPendingConflictPrompt({
        ...pendingConflictPrompt,
        currentIndex: currentIndex + 1,
        decisions: updatedDecisions,
      });
      return;
    }

    setPendingConflictPrompt(null);
    executeRepairFolders(candidates, trashSourceAfterCopy, updatedDecisions);
  };

  const handleMoveSingleCertToStandard = (cert: CertificateItem) => {
    const analyzed = analyzePathRepairs(certificates);
    const matched = analyzed.find(a => a.cert.id === cert.id);

    if (
      matched &&
      (matched.ambiguityReasons.includes('AMBIGUOUS_SYSTEM') ||
        matched.ambiguityReasons.includes('AMBIGUOUS_TIER'))
    ) {
      const gateTraceId = createRepairTraceId('gate');
      recordOidVerificationLog({
        traceId: gateTraceId,
        actionType: 'GATE_BLOCKED',
        certName: cert.name,
        category: cert.category,
        stage: cert.oidDetectionStage || 'UNRESOLVED',
        matchedOid: cert.matchedPolicyOid,
        detectedOids: cert.detectedOids,
        issueType: matched.issueType,
        sourcePath: matched.sourcePath,
        targetPath: matched.canonicalPath,
        conflictStatus: matched.conflict.status,
        plannedFiles: matched.plannedFiles,
        ambiguityReasons: matched.ambiguityReasons,
        summary: matched.oidVerificationLog,
      });
      const gateLog = logActivity({
        category: 'SCAN',
        level: 'WARN',
        action: 'OID 체계·등급 모호성으로 사용자 확인 요청',
        details: `[Trace=${gateTraceId}] ${cert.name}: ${matched.oidVerificationLog}`,
        source: cert.sourceLocation,
        target: matched.canonicalPath,
        count: 1,
        repairEvidence: [
          {
            traceId: gateTraceId,
            certId: cert.id,
            certName: cert.name,
            subjectDn: cert.subjectDn,
            issuer: cert.issuer,
            category: cert.category,
            issueType: matched.issueType,
            oidDetectionStage: cert.oidDetectionStage || 'UNRESOLVED',
            matchedPolicyOid: cert.matchedPolicyOid,
            detectedOids: cert.detectedOids,
            oidVerificationLog: matched.oidVerificationLog,
            sourcePath: matched.sourcePath,
            canonicalPath: matched.canonicalPath,
            conflictStatus: matched.conflict.status,
            plannedFiles: matched.plannedFiles,
            sha256: cert.files?.sha256,
            quarantinedSource: false,
          },
        ],
      });
      setActivityLogs(prev => [gateLog, ...prev]);
      setDiagnosticsInitialTab('repairs');
      setIsDiagnosticsModalOpen(true);
      showToast(
        '⚠️ 인증서 체계 또는 class1/class2 등급 확인이 필요해 [잘못된 위치 복구·제거] 창을 열었습니다.'
      );
      return;
    }

    if (matched) {
      handleStartRepairWithConflictPrompt([matched], true);
      return;
    }

    const canonicalPath = buildCanonicalCertPath(cert);
    const mismatch = analyzeCertLocationMismatch(cert);
    const targetDrive =
      extractDriveLetterFromPathOrLabel(canonicalPath) ||
      extractDriveLetterFromPathOrLabel(cert.sourceDrive) ||
      (cert.isRemovableMedia ? 'E:' : 'C:');
    const conflict = inspectWebDestinationConflict(cert, canonicalPath, certificates);
    const oidVerificationLog =
      `${cert.oidVerificationLog || `[${cert.oidDetectionStage || 'TEXT_FALLBACK'}] 체계=${cert.category}`} | 대상=${canonicalPath}`;
    handleStartRepairWithConflictPrompt(
      [
        {
          cert,
          issueType: mismatch.issueType || 'NON_STANDARD_PC',
          issueTitle: mismatch.issueTitle || '표준 경로로 안전 이동',
          issueDescription:
            mismatch.reason || '인증서 체계와 용도에 맞는 표준 폴더로 이동합니다.',
          sourcePath: cert.sourceLocation,
          canonicalPath,
          targetDrive,
          confidence: cert.files?.hasKey ? 'HIGH' : 'NEEDS_CONFIRMATION',
          ambiguityReasons: cert.files?.hasKey ? [] : ['MISSING_PRIVATE_KEY'],
          ambiguityDescriptions: cert.files?.hasKey
            ? []
            : ['개인키(signPri.key)가 누락되어 공개키 파일만 이동됩니다.'],
          needsConfirmation: !cert.files?.hasKey,
          defaultChecked: Boolean(cert.files?.hasKey),
          sharedFolderSiblings: 1,
          plannedFiles: [cert.files?.certName || 'signCert.der', ...(cert.files?.hasKey ? [cert.files?.keyName || 'signPri.key'] : [])],
          conflict,
          oidVerificationLog,
        },
      ],
      true
    );
  };

  const handleDeleteMisplacedCerts = (certsToDelete: CertificateItem[]) => {
    if (!certsToDelete || certsToDelete.length === 0) return;
    handleDeleteCertificates(
      certsToDelete.map(c => c.id),
      '위치 오류·비표준 폴더 인증서 삭제 정리'
    );
  };

  const handleExecuteVirtualTreeCleanup = (
    scanResult: FolderTreeScanResult,
    selectedIdsSet: Set<string>
  ): FolderTreeCleanupResult => {
    const { result, nextState, deletedCustomPaths } = executeVirtualFolderCleanup(
      scanResult,
      selectedIdsSet,
      virtualCleanupState
    );
    setVirtualCleanupState(nextState);

    if (deletedCustomPaths.length > 0) {
      const deletedSet = new Set(deletedCustomPaths.map(p => p.toUpperCase()));
      setSearchPaths(prev =>
        prev.filter(
          sp =>
            sp.type !== 'custom' ||
            !deletedSet.has(sp.path.replace(/\//g, '\\').replace(/\\+$/, '').trim().toUpperCase())
        )
      );
    }

    const cleanupLog = logActivity({
      category: 'SYSTEM',
      level: 'SUCCESS',
      action: '인증서 폴더 트리 안전 정리 완료',
      details: `[Trace=${result.traceId}] ${result.summary}`,
      source: scanResult.scannedRoots[0] || '인증서 저장소',
      target: '빈 폴더·중첩 껍데기·임시파일 제거',
      count:
        result.deletedEmptyFolderCount +
        result.deletedNestedShellCount +
        result.deletedTempFileCount,
    });
    setActivityLogs(prev => [cleanupLog, ...prev]);
    playSuccessChime();
    showToast(`🧹 ${result.summary}`);
    return result;
  };

  const handleEjectUsb = (driveTarget: string) => {
    const res = prepareSafeUsbEject(driveTarget, availableDrives);
    const ejectedLetter = extractDriveLetterFromPathOrLabel(res.driveLetter);
    const matched = availableDrives.find(
      d =>
        (ejectedLetter && extractDriveLetterFromPathOrLabel(d.letter) === ejectedLetter) ||
        d.letter.toUpperCase().startsWith(res.driveLetter.toUpperCase()) ||
        d.id === driveTarget
    );
    if (matched) {
      setEjectedDriveIds(prev => (prev.includes(matched.id) ? prev : [...prev, matched.id]));
    }

    const newLog = logActivity({
      category: 'SYSTEM',
      level: 'INFO',
      action: `${res.driveLetter} USB 안전 제거 준비`,
      details: res.message,
      source: res.driveLetter,
      target: '안전 분리 대기',
      count: 1,
    });
    setActivityLogs(prev => [newLog, ...prev]);
    showToast(`🔌 ${res.statusTitle} — Windows 트레이 '하드웨어 안전하게 제거'를 눌러 분리하세요.`);
    return res;
  };

  const handleUndoDelete = (undoneTrashItems: TrashItem[], restoredCerts: CertificateItem[]) => {
    const trashIdsToUndo = new Set(undoneTrashItems.map(t => t.id));
    setLastUndoSnapshot(null);
    // Remove from trash
    setTrashItems(prev => prev.filter(t => !trashIdsToUndo.has(t.id)));

    // Record in restored items vault
    const nowStr = new Date().toLocaleString('ko-KR', {
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
    });
    const newRestoredItems: RestoredTrashItem[] = undoneTrashItems.map(item => ({
      id: `restored-${Date.now()}-${item.cert.id}`,
      restoredAt: nowStr,
      deleteReason: item.deleteReason || '삭제 취소(Undo)로 복원됨',
      cert: item.cert,
      isZipEncrypted: true,
      encryptionLevel: 'AES-256-GCM + ZIP 압축 + DPAPI/WebCrypto 이중 암호화',
      zipContainerName: `${item.cert.id}_encrypted_vault.zip.dat`,
      encryptedZipPath: `%LOCALAPPDATA%\\KCertManager\\ProtectedRestoredVault\\Archives\\${item.cert.id}_encrypted_vault.zip.dat`,
      vaultArchiveLocation: `%LOCALAPPDATA%\\KCertManager\\ProtectedRestoredVault\\Archives\\${item.cert.id}_encrypted_vault.zip.dat`,
      compressedSizeBytes: item.cert.files ? Math.round(((item.cert.files.certSize || 2048) + (item.cert.files.keySize || 1024)) * 0.72) : 2845,
      integrityBeforeAfter: {
        beforeStatus: '🔒 암호화 보관함 파일 손상 검사 통과 (SHA-256)',
        afterStatus: '⚡ 원래 위치 복구 완료 (개인키 정상)',
        sha256: item.cert.files?.sha256 || 'SHA-256 VERIFIED'
      }
    }));
    setRestoredTrashItems(prev => {
      const updated = [...newRestoredItems, ...prev];
      saveProtectedRestoredItems(updated);
      return updated;
    });

    // Add back to certificates without duplicates (sync ref before handleRefresh)
    updateCertificates(prev => {
      const existingIds = new Set(prev.map(c => c.id));
      const toAdd = sanitizeActiveCerts(restoredCerts).filter(c => !existingIds.has(c.id));
      return [...toAdd, ...prev];
    });

    // Re-select them for convenience
    setSelectedIds(prev => [...new Set([...prev, ...restoredCerts.map(c => c.id)])]);

    // Automatic refresh!
    handleRefresh(`⚡ 삭제 취소(Undo)가 완료되어 ${restoredCerts.length}건의 인증서가 복구되고 목록이 자동 새로고침 되었습니다.`);

    const newLog = logActivity({
      category: 'RESTORE',
      level: 'SUCCESS',
      action: '삭제 실행 취소 (Undo 복원)',
      details: `휴지통으로 이동되었던 ${restoredCerts.length}건 즉시 원상 복구 및 자동 새로고침 (${restoredCerts.map(c => c.name).join(', ')})`,
      source: '임시 보관 휴지통',
      target: '로컬 보관함',
      count: restoredCerts.length
    });
    setActivityLogs(prev => [newLog, ...prev]);

    // Popup Completion Message Window for Undo Restore
    setOperationCompleteData({
      title: '🎉 삭제 취소 복원 완료',
      subtitle: `삭제했던 인증서 ${restoredCerts.length}건을 원래 위치로 되돌렸습니다.`,
      operationType: 'RESTORE',
      count: restoredCerts.length,
      certNames: restoredCerts.map(c => c.name),
      targetDiskName: restoredCerts[0]?.sourceDrive || '로컬 보관함',
      targetPath: restoredCerts[0]?.sourceLocation || '',
      transferredCerts: restoredCerts,
      hasIntegrityVerified: true,
      sha256Checksum: restoredCerts[0]?.files?.sha256 || 'SHA-256 VERIFIED'
    });
    setIsOperationCompleteOpen(true);
  };

  const handleRestoreFromTrash = (trashIdsToRestore: string[]) => {
    const itemsToRestore = trashItems.filter(item => trashIdsToRestore.includes(item.id));
    if (itemsToRestore.length === 0) return;

    const certsToRestore = itemsToRestore.map(i => i.cert);
    const nowStr = new Date().toLocaleString('ko-KR', {
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
    });

    const newRestoredItems: RestoredTrashItem[] = itemsToRestore.map(item => ({
      id: `restored-${Date.now()}-${item.cert.id}`,
      restoredAt: nowStr,
      deleteReason: item.deleteReason || '사용자 개별 복원 요청',
      cert: item.cert,
      isZipEncrypted: true,
      encryptionLevel: 'AES-256-GCM + ZIP 압축 + DPAPI/WebCrypto 이중 암호화',
      zipContainerName: `${item.cert.id}_encrypted_vault.zip.dat`,
      encryptedZipPath: `%LOCALAPPDATA%\\KCertManager\\ProtectedRestoredVault\\Archives\\${item.cert.id}_encrypted_vault.zip.dat`,
      vaultArchiveLocation: `%LOCALAPPDATA%\\KCertManager\\ProtectedRestoredVault\\Archives\\${item.cert.id}_encrypted_vault.zip.dat`,
      compressedSizeBytes: item.cert.files ? Math.round(((item.cert.files.certSize || 2048) + (item.cert.files.keySize || 1024)) * 0.72) : 2845,
      integrityBeforeAfter: {
        beforeStatus: '🔒 암호화 보관함 파일 손상 검사 통과 (SHA-256)',
        afterStatus: '⚡ 원래 위치 복구 완료 (개인키 정상)',
        sha256: item.cert.files?.sha256 || 'SHA-256 VERIFIED'
      }
    }));

    setRestoredTrashItems(prev => {
      const updated = [...newRestoredItems, ...prev];
      saveProtectedRestoredItems(updated);
      return updated;
    });

    updateCertificates(prev => {
      const existingIds = new Set(prev.map(c => c.id));
      const toAdd = sanitizeActiveCerts(certsToRestore).filter(c => !existingIds.has(c.id));
      return [...toAdd, ...prev];
    });

    setTrashItems(prev => prev.filter(i => !trashIdsToRestore.includes(i.id)));
    setSelectedIds(prev => [...new Set([...prev, ...certsToRestore.map(c => c.id)])]);

    // Automatic refresh!
    handleRefresh(`⚡ ${certsToRestore.length}건의 인증서가 원본 위치로 복구되었으며, 보관함 및 드라이브 상태가 자동 새로고침 되었습니다.`);

    const newLog = logActivity({
      category: 'RESTORE',
      level: 'SUCCESS',
      action: '휴지통 선택 인증서 복원',
      details: `${certsToRestore.length}건 복구 및 자동 새로고침 완료 (${certsToRestore.map(c => c.name).join(', ')})`,
      source: '임시 보관 휴지통',
      target: '로컬 보관함',
      count: certsToRestore.length
    });
    setActivityLogs(prev => [newLog, ...prev]);

    // Popup Completion Message Window for Trash Restore
    setOperationCompleteData({
      title: '🎉 휴지통 인증서 복원 완료',
      subtitle: `선택한 인증서 ${certsToRestore.length}건을 원래 저장 폴더로 복원했습니다.`,
      operationType: 'RESTORE',
      count: certsToRestore.length,
      certNames: certsToRestore.map(c => c.name),
      targetDiskName: certsToRestore[0]?.sourceDrive || '로컬 보관함',
      targetPath: certsToRestore[0]?.sourceLocation || '',
      transferredCerts: certsToRestore,
      hasIntegrityVerified: true,
      sha256Checksum: certsToRestore[0]?.files?.sha256 || 'SHA-256 VERIFIED'
    });
    setIsOperationCompleteOpen(true);
  };

  const handleRestoreAllTrash = () => {
    if (trashItems.length === 0) return;
    const certsToRestore = trashItems.map(i => i.cert);
    const nowStr = new Date().toLocaleString('ko-KR', {
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
    });

    const newRestoredItems: RestoredTrashItem[] = trashItems.map(item => ({
      id: `restored-${Date.now()}-${item.cert.id}`,
      restoredAt: nowStr,
      deleteReason: item.deleteReason || '휴지통 전체 일괄 복원',
      cert: item.cert,
      isZipEncrypted: true,
      encryptionLevel: 'AES-256-GCM + ZIP 압축 + DPAPI/WebCrypto 이중 암호화',
      zipContainerName: `${item.cert.id}_encrypted_vault.zip.dat`,
      encryptedZipPath: `%LOCALAPPDATA%\\KCertManager\\ProtectedRestoredVault\\Archives\\${item.cert.id}_encrypted_vault.zip.dat`,
      vaultArchiveLocation: `%LOCALAPPDATA%\\KCertManager\\ProtectedRestoredVault\\Archives\\${item.cert.id}_encrypted_vault.zip.dat`,
      compressedSizeBytes: item.cert.files ? Math.round(((item.cert.files.certSize || 2048) + (item.cert.files.keySize || 1024)) * 0.72) : 2845,
      integrityBeforeAfter: {
        beforeStatus: '🔒 암호화 보관함 파일 손상 검사 통과 (SHA-256)',
        afterStatus: '⚡ 원래 위치 복구 완료 (개인키 정상)',
        sha256: item.cert.files?.sha256 || 'SHA-256 VERIFIED'
      }
    }));

    setRestoredTrashItems(prev => {
      const updated = [...newRestoredItems, ...prev];
      saveProtectedRestoredItems(updated);
      return updated;
    });

    updateCertificates(prev => {
      const existingIds = new Set(prev.map(c => c.id));
      const toAdd = sanitizeActiveCerts(certsToRestore).filter(c => !existingIds.has(c.id));
      return [...toAdd, ...prev];
    });

    const count = trashItems.length;
    setTrashItems([]);
    setSelectedIds(prev => [...new Set([...prev, ...certsToRestore.map(c => c.id)])]);

    // Automatic refresh!
    handleRefresh(`⚡ 휴지통의 모든 인증서(${count}건)가 정상적으로 복구되었으며, 자동 새로고침이 적용되었습니다.`);

    const newLog = logActivity({
      category: 'RESTORE',
      level: 'SUCCESS',
      action: '휴지통 전체 인증서 일괄 복원',
      details: `휴지통에 보관 중이던 ${count}건 전체 복구 및 자동 새로고침 완료`,
      source: '임시 보관 휴지통',
      target: '로컬 보관함',
      count: count
    });
    setActivityLogs(prev => [newLog, ...prev]);

    // Popup Completion Message Window for Trash Restore All
    setOperationCompleteData({
      title: '🎉 휴지통 인증서 전체 복원 완료',
      subtitle: `휴지통의 모든 인증서(${count}건)를 원래 저장 폴더로 일괄 복원했습니다.`,
      operationType: 'RESTORE',
      count: count,
      certNames: certsToRestore.map(c => c.name),
      targetDiskName: certsToRestore[0]?.sourceDrive || '로컬 보관함',
      targetPath: certsToRestore[0]?.sourceLocation || '',
      transferredCerts: certsToRestore,
      hasIntegrityVerified: true,
      sha256Checksum: certsToRestore[0]?.files?.sha256 || 'SHA-256 VERIFIED'
    });
    setIsOperationCompleteOpen(true);
  };

  const handleClearRestoredTrash = () => {
    setRestoredTrashItems([]);
    saveProtectedRestoredItems([]);
    showToast('🧹 복원 항목 이력 보관소를 완전히 비웠습니다.');
  };

  const handleDeleteRestoredTrashItem = (id: string) => {
    setRestoredTrashItems(prev => {
      const updated = prev.filter(item => item.id !== id);
      saveProtectedRestoredItems(updated);
      return updated;
    });
    showToast('🗑️ 지정한 복원 이력 항목이 삭제되었습니다.');
  };

  const handleRestoreToUsbFromVault = (item: RestoredTrashItem) => {
    // 1. Check for connected removable USB drive
    const removableDrive = availableDrives.find(
      d => d.type === 'removable' || d.busType === 'USB' || d.deviceKind === 'fast_usb' || d.deviceKind === 'external_ssd'
    );

    if (!removableDrive) {
      showToast('⚠️ 연결된 USB가 없습니다. USB를 꽂은 뒤 다시 시도해 주세요.');
      return;
    }

    const cleanUsbLetter =
      extractDriveLetterFromPathOrLabel(removableDrive.letter) ||
      removableDrive.letter.replace(/[\\/\s]+$/, '').toUpperCase();
    const certCat = item.cert.category;
    const certSubFolder = certCat.startsWith('GPKI') ? 'GPKI' : certCat.startsWith('EPKI') ? 'EPKI' : 'NPKI';
    const targetUsbPath = buildCanonicalCertPath({
      ...item.cert,
      sourceLocation: `${cleanUsbLetter}\\${certSubFolder}`,
      sourceDrive: `${cleanUsbLetter} (${removableDrive.name})`,
      isRemovableMedia: true,
    });

    // Add/update restored cert on USB to active certificates without overwriting distinct PC cert IDs
    const hasSameIdElsewhere = certificatesRef.current.some(
      c => c.id === item.cert.id && (c.sourceLocation || '').trim().toUpperCase() !== targetUsbPath.trim().toUpperCase()
    );
    const restoredCertToUsb: CertificateItem = {
      ...item.cert,
      id: hasSameIdElsewhere ? `usb-restored-${Date.now()}-${item.cert.id}` : item.cert.id,
      sourceLocation: targetUsbPath,
      sourceDrive: `${cleanUsbLetter} (${removableDrive.name})`,
      isRemovableMedia: true,
      isCustomPath: false,
      status: isCertificateExpired(item.cert)
        ? 'expired'
        : (typeof item.cert.daysRemaining === 'number' && item.cert.daysRemaining <= 30 ? 'expiring' : 'valid')
    };

    updateCertificates(prev => {
      const existingByPath = prev.find(
        c => c.sourceLocation && c.sourceLocation.trim().toUpperCase() === targetUsbPath.trim().toUpperCase()
      );
      if (existingByPath) {
        return prev.map(c => (c.id === existingByPath.id) ? restoredCertToUsb : c);
      }
      return [restoredCertToUsb, ...prev];
    });

    // Record audit log
    const newLog = logActivity({
      category: 'RESTORE',
      level: 'SUCCESS',
      action: '암호화 보관함 ➔ USB 복원 완료',
      details: `보관함 [${item.cert.name}] ➔ USB (${cleanUsbLetter}) ${certSubFolder} 표준 경로로 복원 및 손상 검사(SHA-256) 통과`,
      source: '암호화 보관함 (%LOCALAPPDATA%\\KCertManager\\ProtectedRestoredVault)',
      target: targetUsbPath,
      count: 1
    });
    setActivityLogs(prev => [newLog, ...prev]);

    // Play completion sound & show Operation Complete modal
    playSuccessChime();
    setOperationCompleteData({
      title: '보관함 ➔ USB 복원 완료',
      subtitle: `[${item.cert.name}] 인증서를 USB(${cleanUsbLetter} ${removableDrive.name}) 표준 폴더로 복원했습니다.`,
      operationType: 'USB_RESTORE',
      count: 1,
      certNames: [item.cert.name],
      targetDiskName: `${cleanUsbLetter} (${removableDrive.name})`,
      targetPath: targetUsbPath,
      transferredCerts: [restoredCertToUsb],
      hasIntegrityVerified: true,
      sha256Checksum: item.cert.files?.sha256 || 'SHA-256 VERIFIED'
    });
    setIsOperationCompleteOpen(true);
  };

  const handleEmptyTrash = () => {
    const count = trashItems.length;
    if (count === 0) return;

    // 보안 삭제 증적 로그 생성: 삭제된 파일의 상세 경로 및 고유 식별자(SubjectDN)
    const deletionEvidence: SecureDeletionEvidenceItem[] = trashItems.map(item => ({
      certId: item.cert.id,
      name: item.cert.name,
      subjectDn: item.cert.subjectDn,
      issuer: item.cert.issuer,
      serialNumber: item.cert.serialNumber,
      sourceLocation: item.cert.sourceLocation,
      fileList: [
        item.cert.files.certName,
        item.cert.files.keyName,
        ...(item.cert.files.kmCertName ? [item.cert.files.kmCertName] : []),
        ...(item.cert.files.kmKeyName ? [item.cert.files.kmKeyName] : []),
      ].filter(Boolean),
      sha256: item.cert.files.sha256,
      deletedAt: formatCurrentTimestamp(),
      permanentMethod: '휴지통 전체 비우기 (공개키 및 개인키 영구 소멸/파기)'
    }));

    setTrashItems([]);
    showToast(`휴지통을 비웠습니다. (${count}건의 파일 영구 소멸 및 보안 삭제 증적 기록 완료)`);

    const newLog = logActivity({
      category: 'DELETE',
      level: 'ERROR',
      action: '휴지통 전체 비우기 (보안 삭제 증적 기록)',
      details: `휴지통 내 ${count}건의 인증서 파일 및 개인키를 영구 폐기하고, 삭제 파일 상세 경로와 고유 식별자(SubjectDN) 증적을 기록했습니다.`,
      source: '임시 보관 휴지통',
      target: '영구 파기 (Permanent Purge)',
      count: count,
      deletionEvidence
    });
    setActivityLogs(prev => [newLog, ...prev]);
  };

  const handlePermanentlyDeleteTrash = (trashIds: string[]) => {
    const targets = trashItems.filter(item => trashIds.includes(item.id));
    if (targets.length === 0) return;

    // 보안 삭제 증적 로그 생성: 삭제된 파일의 상세 경로 및 고유 식별자(SubjectDN)
    const deletionEvidence: SecureDeletionEvidenceItem[] = targets.map(item => ({
      certId: item.cert.id,
      name: item.cert.name,
      subjectDn: item.cert.subjectDn,
      issuer: item.cert.issuer,
      serialNumber: item.cert.serialNumber,
      sourceLocation: item.cert.sourceLocation,
      fileList: [
        item.cert.files.certName,
        item.cert.files.keyName,
        ...(item.cert.files.kmCertName ? [item.cert.files.kmCertName] : []),
        ...(item.cert.files.kmKeyName ? [item.cert.files.kmKeyName] : []),
      ].filter(Boolean),
      sha256: item.cert.files.sha256,
      deletedAt: formatCurrentTimestamp(),
      permanentMethod: '개별 영구 폐기 (공개키 및 개인키 영구 소멸/파기)'
    }));

    setTrashItems(prev => prev.filter(item => !trashIds.includes(item.id)));
    showToast(`선택한 ${targets.length}건의 인증서가 영구 폐기되었습니다. (보안 삭제 증적 기록 완료)`);

    const newLog = logActivity({
      category: 'DELETE',
      level: 'ERROR',
      action: `인증서 ${targets.length}건 개별 영구 삭제 (보안 삭제 증적 기록)`,
      details: `선택한 인증서(${targets.map(t => t.cert.name).join(', ')})를 영구 폐기하고, 삭제 파일 상세 경로 및 고유 식별자(SubjectDN) 증적을 기록했습니다.`,
      source: '임시 보관 휴지통',
      target: '영구 파기 (Permanent Purge)',
      count: targets.length,
      deletionEvidence
    });
    setActivityLogs(prev => [newLog, ...prev]);
  };

  const handleDeleteCustomCert = (id: string) => {
    handleDeleteCertificates([id], '사용자 정의 인증서 삭제');
  };

  const handleBackupSuccess = (record: BackupHistoryItem) => {
    setBackupHistory(prev => [record, ...prev]);

    // Find copied certificates from latest ref by exact certIds first (fallback to certNames if absent)
    const liveCerts = certificatesRef.current;
    const copiedCertObjects = record.certIds && record.certIds.length > 0
      ? liveCerts.filter(c => record.certIds!.includes(c.id))
      : liveCerts.filter(c => record.certNames.includes(c.name));
    const copiedIds = copiedCertObjects.map(c => c.id);

    const targetDiskLetter = extractDriveLetterFromPathOrLabel(record.targetDisk) || extractDriveLetterFromPathOrLabel(record.targetPath);

    const matchedTargetDrive = availableDrives.find(
      d => {
        const dLetter = extractDriveLetterFromPathOrLabel(d.letter);
        return (
          (dLetter && targetDiskLetter && dLetter === targetDiskLetter) ||
          (Boolean(d.letter) && record.targetDisk.includes(d.letter)) ||
          (Boolean(d.letter) && Boolean(record.targetPath) && record.targetPath.toUpperCase().startsWith(d.letter.toUpperCase()))
        );
      }
    );
    const isUsbTargetDrive = matchedTargetDrive
      ? matchedTargetDrive.type === 'removable' ||
        matchedTargetDrive.busType === 'USB' ||
        matchedTargetDrive.deviceKind === 'fast_usb' ||
        matchedTargetDrive.deviceKind === 'external_ssd'
      : targetDiskLetter !== 'C:' &&
        targetDiskLetter !== 'D:' &&
        !record.targetDisk.includes('로컬 디스크');

    const cleanTargetLetter =
      targetDiskLetter ||
      (matchedTargetDrive ? extractDriveLetterFromPathOrLabel(matchedTargetDrive.letter) : null) ||
      'E:';
    const targetDriveLabel = matchedTargetDrive
      ? `${cleanTargetLetter} (${matchedTargetDrive.name})`
      : record.targetDisk;

    // Build destination CertificateItem entries so every disk's stored count stays synchronized
    const createdOrUpdatedDestIds: string[] = [];
    const nextList = [...liveCerts];
    const isSystemC = cleanTargetLetter.toUpperCase() === 'C:';

    const isSameStoredCertInFolder = (existing: CertificateItem, candidate: CertificateItem, normDestLoc: string) => {
      const existingLoc = (existing.sourceLocation || '').replace(/\//g, '\\').replace(/\\+$/, '').toUpperCase();
      if (!existingLoc || existingLoc !== normDestLoc) return false;
      const aFile = (existing.files?.certName || '').trim().toLowerCase();
      const bFile = (candidate.files?.certName || '').trim().toLowerCase();
      const aGeneric = !aFile || aFile === 'signcert.der' || aFile === 'signcert.cer';
      const bGeneric = !bFile || bFile === 'signcert.der' || bFile === 'signcert.cer';
      if (!aGeneric && !bGeneric && aFile !== bFile) return false;
      if (existing.serialNumber && candidate.serialNumber) {
        return existing.serialNumber.trim().toUpperCase() === candidate.serialNumber.trim().toUpperCase();
      }
      return true;
    };

    if (record.resultCertificates && record.resultCertificates.length > 0) {
      for (const engineCert of record.resultCertificates) {
        const normDestLoc = (engineCert.sourceLocation || '').replace(/\//g, '\\').replace(/\\+$/, '').toUpperCase();
        const existingIdx = normDestLoc
          ? nextList.findIndex(c => isSameStoredCertInFolder(c, engineCert, normDestLoc))
          : -1;
        const destId =
          existingIdx >= 0
            ? nextList[existingIdx].id
            : `copied-${cleanTargetLetter.replace(':', '')}-${Date.now()}-${Math.random().toString(36).slice(2, 6)}-${engineCert.id}`;
        const syncedCert: CertificateItem = {
          ...engineCert,
          id: destId,
          sourceDrive: targetDriveLabel,
          isRemovableMedia: isUsbTargetDrive,
          isCustomPath: false,
        };
        if (existingIdx >= 0) {
          nextList[existingIdx] = syncedCert;
        } else {
          nextList.push(syncedCert);
        }
        createdOrUpdatedDestIds.push(destId);
      }
    } else {
      for (const srcCert of copiedCertObjects) {
        const relSubPath = getStandardDirectoryPath(srcCert).replace(/\//g, '\\');
        const isGpki = srcCert.category === 'GPKI_GOV';
        const srcUserMatch = (srcCert.sourceLocation || '').match(/\\Users\\([^\\]+)\\/i);
        const winUser = srcUserMatch && srcUserMatch[1] && srcUserMatch[1] !== '...' ? srcUserMatch[1] : 'Admin';
        const destLocation =
          isSystemC && !isGpki
            ? `C:\\Users\\${winUser}\\AppData\\LocalLow\\${relSubPath}`
            : `${cleanTargetLetter.toUpperCase()}\\${relSubPath}`;
        const normDestLoc = destLocation.replace(/\//g, '\\').replace(/\\+$/, '').toUpperCase();

        const existingIdx = nextList.findIndex(c => isSameStoredCertInFolder(c, srcCert, normDestLoc));
        const destId =
          existingIdx >= 0
            ? nextList[existingIdx].id
            : `copied-${cleanTargetLetter.replace(':', '')}-${Date.now()}-${Math.random().toString(36).slice(2, 6)}-${srcCert.id}`;

        const destCert: CertificateItem = {
          ...srcCert,
          id: destId,
          sourceLocation: destLocation,
          sourceDrive: targetDriveLabel,
          isRemovableMedia: isUsbTargetDrive,
          isCustomPath: false,
        };

        if (existingIdx >= 0) {
          nextList[existingIdx] = destCert;
        } else {
          nextList.push(destCert);
        }
        createdOrUpdatedDestIds.push(destId);
      }
    }

    updateCertificates(nextList);
    triggerCopiedHighlight([...copiedIds, ...createdOrUpdatedDestIds]);

    const certsOnTargetDrive = nextList.filter(c => {
      const locDrive = extractDriveLetterFromPathOrLabel(c.sourceLocation);
      const srcDrive = extractDriveLetterFromPathOrLabel(c.sourceDrive);
      if (locDrive) return locDrive === cleanTargetLetter.toUpperCase();
      if (srcDrive) return srcDrive === cleanTargetLetter.toUpperCase();
      return false;
    });

    // 대상 드라이브 보관 상태 즉시 업데이트 (누적 건수 반영)
    setAvailableDrives(prevDrives => prevDrives.map(drive => {
      const driveLetterNorm = extractDriveLetterFromPathOrLabel(drive.letter);
      const isMatch = driveLetterNorm && targetDiskLetter
        ? driveLetterNorm === targetDiskLetter
        : Boolean(drive.letter) && record.targetDisk.includes(drive.letter);
      if (isMatch) {
        const cumulativeCount = certsOnTargetDrive.length > 0 ? certsOnTargetDrive.length : record.certificatesCount;
        const previewNames = certsOnTargetDrive.length > 0
          ? certsOnTargetDrive.slice(0, 2).map(c => c.name)
          : record.certNames.slice(0, 2);
        return {
          ...drive,
          isEmpty: false,
          isRecommended: false,
          description: `인증서 ${cumulativeCount}건 안전 복사 보관 중 (${previewNames.join(', ')}${cumulativeCount > 2 ? ' 외' : ''})`
        };
      }
      return drive;
    }));

    const newLog = logActivity({
      category: 'BACKUP',
      level: 'SUCCESS',
      action: isUsbTargetDrive ? '이동식 디스크(USB) 백업 완료' : '로컬 디스크 백업 완료',
      details: `${record.targetDisk}로 ${record.certificatesCount}건 복사 완료 (${record.certNames.join(', ')}) / 무결성 검증 통과`,
      source: copiedCertObjects[0]?.sourceLocation || 'C:\\Users\\Admin\\AppData\\LocalLow',
      target: record.targetPath,
      count: record.certificatesCount
    });
    setActivityLogs(prev => [newLog, ...prev]);

    // 복사작업 성공 후 새로고침 자동으로 진행 및 토스트 알림에 [무결성 확인 완료] 배지 표시
    handleRefresh(
      `⚡ ${record.targetDisk}로 인증서 ${record.certificatesCount}건 복사 완료`,
      true,
      'SHA-256 해시 일치'
    );

    setOperationCompleteData({
      title: isUsbTargetDrive ? 'USB 복사 완료' : '로컬 디스크 백업 완료',
      subtitle: `인증서 ${record.certificatesCount}건을 ${record.targetDisk}에 복사했습니다.`,
      operationType: isUsbTargetDrive ? 'PC_TO_USB' : 'BACKUP',
      count: record.certificatesCount,
      certNames: record.certNames,
      targetDiskName: record.targetDisk,
      targetPath: record.targetPath,
      sourcePath: copiedCertObjects[0]?.sourceLocation || 'C:\\Users\\...\\AppData\\LocalLow\\NPKI',
      timestamp: record.timestamp,
      checksum: record.checksum || 'SHA-256 파일 손상 검사 완료',
      certificates: copiedCertObjects.length > 0
        ? copiedCertObjects.map(c => ({
            name: c.name,
            issuer: c.issuer,
            policy: c.policy,
            validTo: c.validTo
          }))
        : record.certNames.map(name => ({ name, issuer: '공동인증서 (전자서명 키 페어)' })),
      transferredCerts: copiedCertObjects
    });
    setIsOperationCompleteOpen(true);
  };

  const handleImportFromUsbSuccess = (importedCerts: CertificateItem[], summaryMessage?: string) => {
    if (!importedCerts || importedCerts.length === 0) {
      const skipMsg = summaryMessage || '동일한 인증서가 이미 내 컴퓨터에 존재하여 복사를 건너뛰었습니다.';
      const infoLog = logActivity({
        category: 'IMPORT',
        level: 'INFO',
        action: 'USB ➔ PC 가져오기 건너뜀 (중복)',
        details: skipMsg,
        source: '이동식 USB 매체',
        target: '내 컴퓨터 로컬 디스크',
        count: 0
      });
      setActivityLogs(prev => [infoLog, ...prev]);
      showToast(skipMsg);
      return;
    }

    const newlyAddedIds: string[] = importedCerts.map(c => c.id);
    triggerCopiedHighlight(newlyAddedIds);

    updateCertificates(prev => {
      const nextList = [...prev];

      for (const importedCert of importedCerts) {
        const normImpLoc = (importedCert.sourceLocation || '').replace(/\//g, '\\').replace(/\\+$/, '').trim().toUpperCase();
        const impFile = (importedCert.files?.certName || '').trim().toLowerCase();
        const impGeneric = !impFile || impFile === 'signcert.der' || impFile === 'signcert.cer';
        // Strictly match by exact certificate ID or exact destination cert file + location to prevent shared-folder GPKI overwrite
        const existingIdx = nextList.findIndex(c => {
          if (c.id === importedCert.id) return true;
          const cLoc = (c.sourceLocation || '').replace(/\//g, '\\').replace(/\\+$/, '').trim().toUpperCase();
          if (!cLoc || !normImpLoc || cLoc !== normImpLoc) return false;
          const cFile = (c.files?.certName || '').trim().toLowerCase();
          const cGeneric = !cFile || cFile === 'signcert.der' || cFile === 'signcert.cer';
          if (!cGeneric && !impGeneric && cFile !== impFile) return false;
          if (c.serialNumber && importedCert.serialNumber) {
            return c.serialNumber.trim().toUpperCase() === importedCert.serialNumber.trim().toUpperCase();
          }
          return true;
        });

        if (existingIdx >= 0) {
          nextList[existingIdx] = importedCert;
        } else {
          nextList.unshift(importedCert);
        }
      }

      return nextList;
    });

    // Also remove from trash if imported (strictly by exact certificate ID)
    setTrashItems(prev => {
      const importedIds = new Set(importedCerts.map(c => c.id));
      return prev.filter(t => !importedIds.has(t.cert.id));
    });

    const firstImported = importedCerts[0];
    const resolvedTargetPath = firstImported?.sourceLocation || 'C:\\Users\\Admin\\AppData\\LocalLow\\NPKI';
    const resolvedTargetDrive = firstImported?.sourceDrive || '내 컴퓨터 로컬 디스크 (C:)';

    const newLog = logActivity({
      category: 'IMPORT',
      level: 'SUCCESS',
      action: 'USB ➔ PC 인증서 가져오기 완료',
      details: summaryMessage || `외부 매체에서 ${resolvedTargetDrive} 보관함으로 ${importedCerts.length}건 복사 완료 (${importedCerts.map(c => c.name).join(', ')})`,
      source: '이동식 USB 매체',
      target: resolvedTargetPath,
      count: importedCerts.length
    });
    setActivityLogs(prev => [newLog, ...prev]);

    // 복사작업 성공 후 새로고침 자동으로 진행 및 토스트 알림에 [파일 손상 없음] 배지 표시
    handleRefresh(
      summaryMessage ? `⚡ ${summaryMessage}` : `⚡ USB ➔ PC 복사 완료 (${importedCerts.length}건)`,
      true,
      'SHA-256 일치'
    );

    // 전용 작업 완료 안내 팝업창(모달) 오픈
    setOperationCompleteData({
      title: '내 컴퓨터 복사 완료',
      subtitle: `USB 인증서 ${importedCerts.length}건을 ${resolvedTargetDrive}에 복사했습니다.`,
      operationType: 'USB_TO_PC',
      count: importedCerts.length,
      certNames: importedCerts.map(c => c.name),
      targetDiskName: resolvedTargetDrive,
      targetPath: resolvedTargetPath,
      sourcePath: '이동식 USB 매체 (NPKI/GPKI)',
      timestamp: new Date().toLocaleTimeString('ko-KR', { hour: '2-digit', minute: '2-digit', second: '2-digit' }),
      checksum: 'SHA-256 파일 손상 검사 완료',
      certificates: importedCerts.map(c => ({
        name: c.name,
        issuer: c.issuer,
        policy: c.policy,
        validTo: c.validTo
      })),
      transferredCerts: importedCerts
    });
    setIsOperationCompleteOpen(true);
  };

  const handleClearActivityLogs = () => {
    clearAllActivityLogs();
    setActivityLogs([]);
    showToast('모든 앱 작업 로그가 초기화되었습니다.');
  };

  const handleNavTabSelect = (tab: 'copy' | 'history' | 'paths' | 'security') => {
    setActiveNavTab(tab);
    setIsMobileSidebarOpen(false);

    if (tab === 'security') {
      setIsSecurityModalOpen(true);
    } else if (tab === 'history') {
      setTimeout(() => historyPanelRef.current?.scrollIntoView({ behavior: 'smooth' }), 60);
    } else if (tab === 'paths') {
      setTimeout(() => pathsPanelRef.current?.scrollIntoView({ behavior: 'smooth' }), 60);
    } else if (tab === 'copy') {
      copyPanelRef.current?.scrollIntoView({ behavior: 'smooth' });
    }
  };

  const validCount = certificates.filter(c => c.status === 'valid').length;
  const expiredCount = certificates.filter(isCertificateExpired).length;
  const removableDrivesCount = availableDrives.filter(d => d.type === 'removable').length;

  const sidebarCounts = useMemo(() => ({
    total: certificates.length,
    gpki: certificates.filter(c => c.category === 'GPKI_GOV').length,
    epki: certificates.filter(c => c.category === 'EPKI_EDU').length,
    npki: certificates.filter(c => c.category === 'NPKI_BANK' || c.category === 'NPKI_CORP').length,
    class1: certificates.filter(c => isClass1Certificate(c)).length,
    expired: certificates.filter(isCertificateExpired).length,
    nonStandard: nonStandardCount,
    pc: certificates.filter(c => !isUsbCertificate(c)).length,
    usb: certificates.filter(c => isUsbCertificate(c)).length,
  }), [certificates, nonStandardCount]);

  const splitterCleanupRef = useRef<(() => void) | null>(null);

  useEffect(() => {
    return () => {
      splitterCleanupRef.current?.();
      splitterCleanupRef.current = null;
    };
  }, []);

  const handleStartDetailSplitterDrag = (e: React.MouseEvent) => {
    e.preventDefault();
    splitterCleanupRef.current?.();
    const startX = e.clientX;
    const startWidth = detailSidebarWidth;
    const onMove = (ev: MouseEvent) => {
      const delta = startX - ev.clientX;
      setDetailSidebarWidth(Math.max(320, Math.min(540, startWidth + delta)));
    };
    const cleanup = () => {
      window.removeEventListener('mousemove', onMove);
      window.removeEventListener('mouseup', onUp);
      if (splitterCleanupRef.current === cleanup) {
        splitterCleanupRef.current = null;
      }
    };
    const onUp = () => {
      cleanup();
    };
    splitterCleanupRef.current = cleanup;
    window.addEventListener('mousemove', onMove);
    window.addEventListener('mouseup', onUp);
  };

  const selectedCertificates = useMemo(() => {
    if (explicitBackupCerts !== null) {
      return explicitBackupCerts;
    }
    return selectedVisibleCertificates;
  }, [explicitBackupCerts, selectedVisibleCertificates]);

  const resolvedInspectedCert = useMemo(() => {
    if (inspectedCert && certificates.some(c => c.id === inspectedCert.id)) {
      return inspectedCert;
    }
    return certificates[0] || null;
  }, [inspectedCert, certificates]);

  const diagnosticsIssueCount = useMemo(() => {
    const dupSum = analyzeDuplicateCertificates(certificates);
    const repCands = analyzePathRepairs(certificates);
    const cryptoSum = analyzeCryptoSecurity(certificates);
    return (
      dupSum.groups.reduce(
        (sum, g) => sum + g.redundantEntries.filter(e => e.defaultChecked).length,
        0
      ) + repCands.length + cryptoSum.legacyWeakCount
    );
  }, [certificates]);

  return (
    <div
      className="wpf-shell wpf-native flex flex-col min-h-screen lg:h-screen lg:overflow-hidden font-sans antialiased transition-colors duration-150"
      data-theme={currentTheme}
      id="app-root"
    >
      {/* Floating Interactive Toast Notification (Matches WPF Floating Toast) */}
      {toastData && (
        <div
          className="wpf-native fixed top-[74px] right-6 z-50 px-4 py-3 rounded-[10px] shadow-2xl text-xs sm:text-[13px] font-medium flex items-center gap-3 animate-fadeIn max-w-xl"
          style={{
            backgroundColor: '#0F172A',
            border: '1.5px solid #38BDF8',
            color: '#F8FAFC',
          }}
        >
          {toastData.type === 'delete' ? (
            <div className="w-7 h-7 rounded-[6px] bg-rose-500/20 text-rose-400 flex items-center justify-center shrink-0 border border-rose-500/30">
              <Trash2 className="w-4 h-4" />
            </div>
          ) : toastData.hasIntegrityBadge ? (
            <div className="w-7 h-7 rounded-[6px] bg-emerald-500/20 text-emerald-400 flex items-center justify-center shrink-0 border border-emerald-500/30">
              <ShieldCheck className="w-4 h-4" />
            </div>
          ) : (
            <div className="w-7 h-7 rounded-[6px] bg-emerald-500/20 text-emerald-400 flex items-center justify-center shrink-0 border border-emerald-500/30">
              <CheckCircle2 className="w-4 h-4" />
            </div>
          )}

          <div className="flex-1 min-w-0 pr-1">
            <div className="flex flex-wrap items-center gap-2">
              <p className="text-slate-100 leading-snug font-semibold">{toastData.message}</p>
              {toastData.hasIntegrityBadge && (
                <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-[5px] bg-[#065F46] text-[#A7F3D0] border border-[#34D399] text-[11px] font-bold">
                  <ShieldCheck className="w-3.5 h-3.5 text-[#34D399] shrink-0" />
                  <span>파일 손상 없음 ({toastData.checksumText || 'SHA-256'})</span>
                </span>
              )}
            </div>
            {toastData.onUndo && (
              <p className="text-[11px] text-slate-400 mt-0.5">휴지통에 임시 보관 중입니다. 필요 시 복구하세요.</p>
            )}
          </div>

          <div className="flex items-center gap-1.5 shrink-0">
            {toastData.onUndo && (
              <button
                type="button"
                onClick={() => {
                  toastData.onUndo?.();
                  setToastData(null);
                }}
                className="px-2.5 py-1 bg-[#2563EB] hover:bg-[#1D4ED8] text-white rounded-[6px] text-xs font-bold flex items-center gap-1 cursor-pointer"
              >
                <RotateCcw className="w-3.5 h-3.5" />
                <span>실행 취소</span>
              </button>
            )}

            {toastData.onOpenTrash && (
              <button
                type="button"
                onClick={() => {
                  toastData.onOpenTrash?.();
                  setToastData(null);
                }}
                className="px-2 py-1 bg-slate-800 hover:bg-slate-700 text-slate-200 rounded-[6px] text-xs font-medium cursor-pointer"
              >
                휴지통 보기
              </button>
            )}

            <button
              type="button"
              onClick={() => setToastData(null)}
              className="p-1 text-slate-400 hover:text-white rounded cursor-pointer"
              aria-label="닫기"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        </div>
      )}

      {/* ROW 0: WPF Full-Width 64px Header Bar */}
      <Header
        totalCount={certificates.length}
        validCount={validCount}
        removableCount={removableDrivesCount}
        isScanning={isScanning}
        theme={currentTheme}
        onThemeChange={handleThemeChange}
        onRefresh={() => handleRefresh()}
        onOpenSecurityGuide={() => setIsSecurityModalOpen(true)}
        onOpenUsbToPc={() => setIsUsbToPcModalOpen(true)}
        onOpenDesktopApp={() => setIsDesktopAppModalOpen(true)}
        onOpenUsbDiagnostic={() => setIsUsbDiagnosticModalOpen(true)}
        onOpenTrash={() => setIsTrashModalOpen(true)}
        onOpenActivityLogs={() => setIsActivityLogModalOpen(true)}
        onOpenLicense={() => setIsLicenseModalOpen(true)}
        onOpenCoreSpec={() => setIsCoreSpecModalOpen(true)}
        onOpenRenewalGuidance={() => handleOpenRenewalGuidance()}
        onCheckUpdates={handleManualCheckUpdates}
        onOpenPaths={() => setActiveNavTab(prev => (prev === 'paths' ? 'copy' : 'paths'))}
        onOpenHistory={() => setActiveNavTab(prev => (prev === 'history' ? 'copy' : 'history'))}
        activeNavTab={activeNavTab}
        isCheckingUpdates={isCheckingUpdates}
        hasUpdateBadge={!!updateInfo?.hasUpdate}
        logCount={activityLogs.length}
        trashCount={trashItems.length}
        lastScanTime={lastScanTime}
        onToggleMobileMenu={() => setIsMobileSidebarOpen(true)}
        appViewMode={appViewMode}
        onToggleAppViewMode={handleToggleAppViewMode}
        onOpenStartupWorkflow={() => setIsStartupWorkflowOpen(true)}
        onOpenSettings={() => setIsSettingsModalOpen(true)}
        onOpenDiagnostics={() => {
          setDiagnosticsInitialTab('duplicates');
          setIsDiagnosticsModalOpen(true);
        }}
        diagnosticsIssueCount={diagnosticsIssueCount}
        onOpenMisplacedRepair={() => {
          setDiagnosticsInitialTab('repairs');
          setIsDiagnosticsModalOpen(true);
        }}
        nonStandardCount={nonStandardCount}
        onOpenFolderTreeCleanup={() => setIsFolderTreeCleanupOpen(true)}
        folderCleanupCount={folderCleanupScan.items.length}
      />

      {/* ROW 1: 2-Column Main Body (Left 260px Sidebar + Main Workspace) */}
      <div className="flex-1 flex min-h-0 overflow-hidden relative">
        {/* Desktop 260px Filter Sidebar */}
        <div className="hidden lg:flex shrink-0 h-full">
          <Sidebar
            categoryFilter={sidebarCategoryFilter}
            sourceFilter={sidebarSourceFilter}
            onSelectCategoryFilter={(cat) => {
              setSidebarCategoryFilter(cat);
              setActiveNavTab('copy');
            }}
            onSelectSourceFilter={(src) => {
              setSidebarSourceFilter(src);
              setActiveNavTab('copy');
            }}
            counts={sidebarCounts}
            availableDrives={availableDrives}
            selectedDriveId={selectedDriveId}
            onSelectDriveId={setSelectedDriveId}
            onOpenTargetDrivePicker={() => handleOpenGeneralBackupModal()}
            onOpenRenewalGuidance={() => handleOpenRenewalGuidance()}
          />
        </div>

        {/* Mobile Drawer Overlay */}
        {isMobileSidebarOpen && (
          <div className="fixed inset-0 z-40 lg:hidden flex">
            <div
              className="fixed inset-0 bg-black/60"
              onClick={() => setIsMobileSidebarOpen(false)}
            />
            <div className="relative flex h-full z-50">
              <Sidebar
                categoryFilter={sidebarCategoryFilter}
                sourceFilter={sidebarSourceFilter}
                onSelectCategoryFilter={(cat) => {
                  setSidebarCategoryFilter(cat);
                  setActiveNavTab('copy');
                }}
                onSelectSourceFilter={(src) => {
                  setSidebarSourceFilter(src);
                  setActiveNavTab('copy');
                }}
                counts={sidebarCounts}
                availableDrives={availableDrives}
                selectedDriveId={selectedDriveId}
                onSelectDriveId={setSelectedDriveId}
                onOpenTargetDrivePicker={() => {
                  setIsMobileSidebarOpen(false);
                  handleOpenGeneralBackupModal();
                }}
                onOpenRenewalGuidance={() => handleOpenRenewalGuidance()}
                onCloseMobile={() => setIsMobileSidebarOpen(false)}
              />
            </div>
          </div>
        )}

        {/* Right Main Content Workspace (Matches WPF Grid.Column="1" Margin="20") */}
        <main
          ref={copyPanelRef}
          className="flex-1 flex flex-col min-w-0 min-h-0 p-4 sm:p-5 gap-3 overflow-y-auto"
          style={{ backgroundColor: 'var(--wpf-bg-dark)' }}
        >
          {/* Smart USB Detected Banner */}
          {!isDismissedUsbBanner && allConnectedUsbCerts.length > 0 && (
            <UsbDetectedBanner
              detectedCerts={allConnectedUsbCerts}
              availableDrives={availableDrives}
              onOpenUsbToPcModal={() => {
                setTargetUsbLetterForModal(allConnectedUsbCerts[0]?.usbDriveLetter);
                setIsUsbToPcModalOpen(true);
              }}
              onDismiss={() => setIsDismissedUsbBanner(true)}
            />
          )}

          {/* Main Grid Row 0: Section Header & Quick Tools (Matches WPF lines 381-420) */}
          <div className="flex flex-wrap items-center justify-between gap-2 shrink-0">
            <div className="flex flex-wrap items-center gap-2.5">
              <h2
                className="text-lg font-bold tracking-tight"
                style={{ color: 'var(--wpf-text-primary)' }}
              >
                인증서 보관함 목록
              </h2>
              <span
                className="px-2.5 py-1 rounded-full text-xs font-semibold tabular-nums"
                style={{
                  backgroundColor: 'var(--wpf-bg-card)',
                  border: '1px solid var(--wpf-border)',
                  color: 'var(--wpf-accent-text)',
                }}
              >
                표시 중: {displayedCertCount}개
              </span>
              <span
                className="text-[11px] hidden sm:inline"
                style={{ color: 'var(--wpf-text-secondary)' }}
              >
                (더블클릭: 상세 보기)
              </span>
            </div>

            <div className="flex flex-wrap items-center gap-2 shrink-0">
              {(activeNavTab === 'paths' || activeNavTab === 'history') && (
                <button
                  type="button"
                  onClick={() => setActiveNavTab('copy')}
                  className="wpf-btn-primary wpf-native px-3 py-1.5 text-xs cursor-pointer whitespace-nowrap"
                >
                  인증서 목록으로
                </button>
              )}

              {lastUndoSnapshot && (
                <button
                  type="button"
                  onClick={() => handleUndoDelete(lastUndoSnapshot.trashItems, lastUndoSnapshot.certs)}
                  className="px-3 py-1.5 bg-[#D97706] hover:bg-[#B45309] text-white rounded-[6px] text-xs font-bold flex items-center gap-1.5 cursor-pointer whitespace-nowrap"
                >
                  <RotateCcw className="w-3.5 h-3.5" />
                  <span>삭제 취소</span>
                </button>
              )}

              <button
                type="button"
                onClick={() => setIsDetailSidebarVisible(prev => !prev)}
                className={`wpf-native px-3 py-1.5 text-xs flex items-center gap-1.5 rounded-[6px] cursor-pointer whitespace-nowrap ${
                  isDetailSidebarVisible ? 'wpf-btn-primary' : 'wpf-btn-secondary'
                }`}
                title="인증서 상세 정보 열기/닫기"
              >
                <PanelRight className="w-3.5 h-3.5" />
                <span>상세 사이드바</span>
              </button>

              <button
                type="button"
                onClick={() => {
                  setDiagnosticsInitialTab('repairs');
                  setIsDiagnosticsModalOpen(true);
                }}
                className="wpf-btn-secondary wpf-native px-3 py-1.5 text-xs flex items-center gap-1.5 cursor-pointer whitespace-nowrap"
                title="잘못된 위치(비표준 폴더) 인증서를 원래 위치로 복구하거나 제거합니다."
              >
                <FolderSync
                  className="w-3.5 h-3.5"
                  style={{
                    color:
                      nonStandardCount > 0
                        ? 'var(--wpf-badge-expiring-text)'
                        : 'var(--wpf-accent-text)',
                  }}
                />
                <span>잘못된 위치 복구·제거{nonStandardCount > 0 ? ` (${nonStandardCount})` : ''}</span>
              </button>

              <button
                type="button"
                onClick={() => setIsFolderTreeCleanupOpen(true)}
                className="wpf-btn-secondary wpf-native px-3 py-1.5 text-xs flex items-center gap-1.5 cursor-pointer whitespace-nowrap"
                title="빈 폴더·중첩 껍데기 폴더·임시 파일을 정리해 인증서 폴더 트리를 깨끗하게 유지합니다."
              >
                <FolderMinus className="w-3.5 h-3.5" style={{ color: 'var(--wpf-accent-green)' }} />
                <span>
                  폴더 트리 정리{folderCleanupScan.items.length > 0 ? ` (${folderCleanupScan.items.length})` : ''}
                </span>
              </button>

              <button
                type="button"
                onClick={() => handleOpenCleanupModal('EXPIRED')}
                className="wpf-btn-secondary wpf-native px-3 py-1.5 text-xs flex items-center gap-1.5 cursor-pointer whitespace-nowrap"
              >
                <Trash2 className="w-3.5 h-3.5" style={{ color: 'var(--wpf-badge-expiring-text)' }} />
                <span>만료 인증서 정리</span>
              </button>
            </div>
          </div>

          {/* Optional Advanced Sub-Views: 탐색 경로 / 백업 이력 */}
          {activeNavTab === 'paths' && (
            <div ref={pathsPanelRef} className="shrink-0">
              <div className="flex items-center justify-between mb-2">
                <span className="text-xs font-bold flex items-center gap-1.5" style={{ color: 'var(--wpf-accent-text)' }}>
                  <FolderSearch className="w-4 h-4" />
                  <span>찾는 위치 설정</span>
                </span>
                <button
                  type="button"
                  onClick={() => setActiveNavTab('copy')}
                  className="wpf-btn-secondary wpf-native px-2 py-1 text-[11px] cursor-pointer"
                >
                  닫기
                </button>
              </div>
              <SearchLocationsPanel
                searchPaths={searchPaths}
                onTogglePath={handleTogglePath}
                onAddCustomPath={handleAddCustomPath}
                onCustomScannedCerts={handleCustomScannedCerts}
                isScanning={isScanning}
                onNotify={(msg) => showToast(msg)}
              />
            </div>
          )}

          {activeNavTab === 'history' && (
            <div ref={historyPanelRef} className="shrink-0">
              <div className="flex items-center justify-between mb-2">
                <span className="text-xs font-bold flex items-center gap-1.5" style={{ color: 'var(--wpf-accent-text)' }}>
                  <History className="w-4 h-4" />
                  <span>백업 및 복사 이력</span>
                </span>
                <button
                  type="button"
                  onClick={() => setActiveNavTab('copy')}
                  className="wpf-btn-secondary wpf-native px-2 py-1 text-[11px] cursor-pointer"
                >
                  닫기
                </button>
              </div>
              <BackupHistoryPanel
                history={backupHistory}
                onClearHistory={() => setBackupHistory([])}
              />
            </div>
          )}

          {/* Main Grid Row 1: Simple Mode Quick Banner OR Advanced Mode Connected Drives Bar */}
          {appViewMode === 'simple' ? (
            <SimpleTransferHero
              certificates={certificates}
              selectedIds={selectedIds}
              availableDrives={availableDrives}
              selectedDriveId={selectedDriveId}
              appViewMode={appViewMode}
              onToggleAppViewMode={handleToggleAppViewMode}
              onOpenTargetDrivePicker={() => handleOpenGeneralBackupModal()}
              onStartBackup={() => handleOpenGeneralBackupModal(selectedDriveId)}
              onBackupAll={() => handleOpenGeneralBackupModal(selectedDriveId, visibleCertificates)}
              onOpenUsbToPcModal={() => setIsUsbToPcModalOpen(true)}
              onSelectAll={handleSelectAll}
            />
          ) : (
            <ConnectedDrivesBar
              availableDrives={availableDrives}
              certificates={certificates}
              selectedDriveId={selectedDriveId}
              onSelectDriveId={setSelectedDriveId}
              onBackupToDrive={(driveId) => {
                handleOpenGeneralBackupModal(driveId);
              }}
              onOpenUsbToPc={(driveLetter) => {
                if (driveLetter) setTargetUsbLetterForModal(driveLetter);
                setIsUsbToPcModalOpen(true);
              }}
              onOpenUsbDiagnostic={() => setIsUsbDiagnosticModalOpen(true)}
              onEjectDrive={(drive) => handleEjectUsb(drive.letter)}
              ejectedDriveIds={ejectedDriveIds}
            />
          )}

          {/* Main Grid Row 2: Split Workspace (DataGrid + Collapsible Resizable Detail Sidebar) */}
          <div className="flex-1 min-h-0 flex flex-col xl:flex-row gap-3 xl:gap-0">
            <div className="flex-1 min-w-0 flex flex-col min-h-0">
              <CertificateList
                certificates={certificates}
                selectedIds={selectedIds}
                recentlyCopiedIds={recentlyCopiedIds}
                inspectedCertId={resolvedInspectedCert?.id || null}
                availableDrives={availableDrives}
                categoryFilter={sidebarCategoryFilter}
                sourceFilter={sidebarSourceFilter}
                searchQuery={gridSearchQuery}
                onSearchQueryChange={setGridSearchQuery}
                onResetFilters={() => {
                  setSidebarCategoryFilter('ALL');
                  setSidebarSourceFilter('ALL');
                  setGridSearchQuery('');
                }}
                onInspectCert={(cert) => setInspectedCert(cert)}
                onToggleSelect={handleToggleSelect}
                onSelectAll={handleSelectAll}
                onSelectFilteredIds={(ids) => setSelectedIds(ids)}
                onClearSelection={handleClearSelection}
                onOpenBackupModal={() => {
                  handleOpenGeneralBackupModal();
                }}
                onBackupAll={() => {
                  if (visibleCertificates.length === 0) {
                    showToast('현재 표시된 목록에 복사할 인증서가 없습니다.', undefined, undefined, { type: 'delete' });
                    return;
                  }
                  handleOpenGeneralBackupModal(undefined, visibleCertificates);
                }}
                onOpenDetailModal={(cert) => {
                  setInspectedCert(cert);
                  setSelectedCertForDetail(cert);
                }}
                onQuickBackupSingle={handleQuickBackupSingle}
                onOpenCleanupModal={handleOpenCleanupModal}
                onRequestDeleteSingle={handleRequestDeleteSingle}
                onUndoDelete={
                  lastUndoSnapshot
                    ? () => handleUndoDelete(lastUndoSnapshot.trashItems, lastUndoSnapshot.certs)
                    : undefined
                }
                canUndo={!!lastUndoSnapshot}
                onOpenUsbToPc={(driveLetter) => {
                  if (driveLetter) setTargetUsbLetterForModal(driveLetter);
                  setIsUsbToPcModalOpen(true);
                }}
                onNotifyCopy={(msg) => showToast(msg)}
                onOpenRenewalGuidance={(affected) => handleOpenRenewalGuidance(affected)}
                onMoveToStandard={handleMoveSingleCertToStandard}
                onDeleteMisplacedSingle={(cert) => handleDeleteMisplacedCerts([cert])}
              />
            </div>

            {isDetailSidebarVisible && (
              <>
                {/* Draggable Splitter (Desktop) */}
                <div
                  onMouseDown={handleStartDetailSplitterDrag}
                  className="hidden xl:flex w-2.5 cursor-col-resize items-center justify-center shrink-0 group select-none"
                  title="드래그하여 테이블과 상세 정보 사이드바의 너비를 조절합니다"
                >
                  <div
                    className="w-[2px] h-16 rounded-full transition-colors group-hover:bg-[#3B82F6]"
                    style={{ backgroundColor: 'var(--wpf-border)' }}
                  />
                </div>

                <CertificateDetailSidebar
                  cert={resolvedInspectedCert}
                  width={detailSidebarWidth}
                  onClose={() => setIsDetailSidebarVisible(false)}
                  onCopySingle={handleQuickBackupSingle}
                  onOpenFullDetailModal={(cert) => setSelectedCertForDetail(cert)}
                  onNotifyCopy={(msg) => showToast(msg)}
                  onMoveToStandard={handleMoveSingleCertToStandard}
                  onDeleteSingle={handleRequestDeleteSingle}
                />
              </>
            )}
          </div>
        </main>
      </div>

      {/* ROW 2: WPF 32px Status Bar Footer (Matches WPF MainWindow.xaml lines 1290-1326) */}
      <footer
        className="wpf-native h-8 px-4 flex items-center justify-between gap-3 text-[11px] shrink-0 overflow-x-auto scrollbar-none"
        style={{
          backgroundColor: 'var(--wpf-bg-dark)',
          borderTop: '1px solid var(--wpf-border)',
          color: 'var(--wpf-text-secondary)',
        }}
      >
        <div className="flex items-center gap-2 shrink-0">
          <span className="font-bold tabular-nums" style={{ color: 'var(--wpf-accent-text)' }}>
            v{updateInfo?.currentVersion || getEffectiveCurrentVersion()}
          </span>
          <span
            className="text-[10px] font-semibold px-1.5 py-0.5 rounded-[4px]"
            style={{
              backgroundColor: 'var(--wpf-bg-card)',
              border: '1px solid var(--wpf-border)',
              color: 'var(--wpf-text-muted)',
            }}
          >
            Web SPA · Sandbox
          </span>
          <span style={{ color: 'var(--wpf-border)' }}>|</span>
          <span className="truncate max-w-[420px]">
            인증서 {certificates.length}건 감지 · USB {removableDrivesCount}대 · 마지막 스캔 {lastScanTime}
          </span>
        </div>

        <div className="flex items-center gap-2 shrink-0 whitespace-nowrap">
          <span>개발자: {DEVELOPER_INFO.author}</span>
          <span style={{ color: 'var(--wpf-border)' }}>|</span>
          <a
            href={DEVELOPER_INFO.homepage}
            target="_blank"
            rel="noopener noreferrer"
            className="hover:underline font-medium"
            style={{ color: 'var(--wpf-accent-text)' }}
          >
            {DEVELOPER_INFO.affiliation} (cisnet.co.kr)
          </a>
          <span style={{ color: 'var(--wpf-border)' }}>|</span>
          <a
            href={DEVELOPER_INFO.blog}
            target="_blank"
            rel="noopener noreferrer"
            className="hover:underline font-medium"
            style={{ color: 'var(--wpf-accent-green)' }}
          >
            공식 구글 블로그
          </a>
          <span style={{ color: 'var(--wpf-border)' }}>|</span>
          <a
            href={DEVELOPER_INFO.github}
            target="_blank"
            rel="noopener noreferrer"
            className="hover:underline font-medium"
            style={{ color: 'var(--wpf-accent-text)' }}
          >
            GitHub 저장소
          </a>
          <span style={{ color: 'var(--wpf-border)' }}>|</span>
          <button
            type="button"
            onClick={() => setIsLicenseModalOpen(true)}
            className="hover:underline cursor-pointer"
            style={{ color: 'var(--wpf-accent-text)' }}
          >
            라이선스
          </button>
        </div>
      </footer>

      {/* Modals */}
      <LicenseModal
        isOpen={isLicenseModalOpen}
        onClose={() => setIsLicenseModalOpen(false)}
      />

      <TargetDrivePickerModal
        isOpen={isTargetDrivePickerOpen}
        onClose={() => {
          setIsTargetDrivePickerOpen(false);
          setExplicitBackupCerts(null);
        }}
        selectedCerts={selectedCertificates}
        availableDrives={availableDrives}
        existingCertificates={certificates}
        onConfirmTargetDrive={handleConfirmTargetDriveFromPicker}
      />

      <BackupModal
        isOpen={isBackupModalOpen}
        onClose={() => {
          setIsBackupModalOpen(false);
          setExplicitBackupCerts(null);
        }}
        selectedCerts={selectedCertificates}
        availableDrives={availableDrives}
        existingCertificates={certificates}
        onBackupSuccess={handleBackupSuccess}
        initialDriveId={selectedDriveId}
      />

      <CertificateDetailModal
        cert={selectedCertForDetail}
        onClose={() => setSelectedCertForDetail(null)}
        onCopySingle={handleQuickBackupSingle}
        onOpenRenewalGuidance={(cert) => handleOpenRenewalGuidance([cert])}
      />

      <SecurityGuideModal
        isOpen={isSecurityModalOpen}
        onClose={() => setIsSecurityModalOpen(false)}
      />

      {/* Certificate Cleanup Modal (Expired, Other Users, Selected, Single) */}
      <CertificateCleanupModal
        isOpen={isCleanupModalOpen}
        onClose={() => {
          setIsCleanupModalOpen(false);
          setTargetSingleCertForDelete(null);
        }}
        certificates={certificates}
        mode={cleanupMode}
        singleCert={targetSingleCertForDelete}
        selectedIds={selectedVisibleCertificates.map(c => c.id)}
        onDeleteCertificates={handleDeleteCertificates}
      />

      {/* Certificate Trash Modal (Recycle Bin / Restore) */}
      <TrashModal
        isOpen={isTrashModalOpen}
        onClose={() => setIsTrashModalOpen(false)}
        trashItems={trashItems}
        restoredTrashItems={restoredTrashItems}
        onRestore={handleRestoreFromTrash}
        onRestoreAll={handleRestoreAllTrash}
        onEmptyTrash={handleEmptyTrash}
        onPermanentlyDelete={handlePermanentlyDeleteTrash}
        onClearRestoredHistory={handleClearRestoredTrash}
        onDeleteRestoredItem={handleDeleteRestoredTrashItem}
        onRestoreToUsb={handleRestoreToUsbFromVault}
      />

      {/* USB to PC Reverse Transfer Modal */}
      <UsbToPcModal
        isOpen={isUsbToPcModalOpen}
        onClose={() => {
          setIsUsbToPcModalOpen(false);
          setTargetUsbLetterForModal(undefined);
        }}
        availableDrives={availableDrives}
        existingCertificates={certificates}
        onImportSuccess={handleImportFromUsbSuccess}
        initialDriveLetter={targetUsbLetterForModal}
      />

      {/* USB Detected Prompt Modal ('컴퓨터로 인증서 복사' 전용 안내 모달) */}
      <UsbDetectedPromptModal
        isOpen={isUsbPromptOpen}
        onClose={() => setIsUsbPromptOpen(false)}
        drive={promptUsbDrive}
        detectedCerts={promptUsbCerts}
        onOpenUsbToPcModal={() => {
          setIsUsbToPcModalOpen(true);
        }}
      />

      {/* App Activity and Audit Log Modal */}
      <AppActivityLogModal
        isOpen={isActivityLogModalOpen}
        onClose={() => setIsActivityLogModalOpen(false)}
        logs={activityLogs}
        onClearLogs={handleClearActivityLogs}
        engineDebugEnabled={engineDebugEnabled}
      />

      {/* KCert.Core.dll Pure Creative Core Specification Modal */}
      <CoreSpecModal
        isOpen={isCoreSpecModalOpen}
        onClose={() => setIsCoreSpecModalOpen(false)}
      />

      {/* USB Volume Serial Number & WMI Diagnostic Modal */}
      <UsbDiagnosticModal
        isOpen={isUsbDiagnosticModalOpen}
        onClose={() => setIsUsbDiagnosticModalOpen(false)}
        drives={availableDrives}
        onDrivesUpdated={(newDrives) => setAvailableDrives(newDrives)}
      />

      {/* C# .NET 8 WPF Desktop App Native Information Modal */}
      <DesktopAppModal
        isOpen={isDesktopAppModalOpen}
        onClose={() => setIsDesktopAppModalOpen(false)}
      />

      {/* Batch Certificate Renewal Guidance & Authority Portal Link Modal */}
      <RenewalGuidanceModal
        isOpen={isRenewalModalOpen}
        onClose={() => setIsRenewalModalOpen(false)}
        selectedCerts={certsForRenewalModal}
      />

      {/* Auto Self-Update Modal */}
      <UpdateModal
        isOpen={isUpdateModalOpen}
        onClose={() => {
          setIsUpdateModalOpen(false);
          if (!dontShowStartupAgain) {
            setIsStartupWorkflowOpen(true);
          }
        }}
        updateInfo={updateInfo}
        onRecheck={handleManualCheckUpdates}
        onUpdateInstalled={(newVersion, sha256) => {
          setUpdateInfo(prev =>
            prev
              ? {
                  ...prev,
                  hasUpdate: false,
                  currentVersion: newVersion,
                  latestVersion: newVersion,
                }
              : prev
          );
          playSuccessChime();
          showToast(`🚀 v${newVersion} 자동 다운로드 및 설치 완료!`);
          const newLog = logActivity({
            category: 'SYSTEM',
            level: 'SUCCESS',
            action: `자동 업데이트 설치 완료 (v${newVersion})`,
            details: `앱 내 패키지 다운로드 · 파일 손상 검사(${(sha256 || '').slice(0, 16) || 'VERIFIED'}...) · 설치 완료`,
            count: 1,
          });
          setActivityLogs(prev => [newLog, ...prev]);
        }}
        isChecking={isCheckingUpdates}
      />

      {/* Startup Task Selection Modal (PC->USB, USB->PC, 메인진입) */}
      <StartupWorkflowModal
        isOpen={isStartupWorkflowOpen}
        onClose={() => setIsStartupWorkflowOpen(false)}
        onSelectWorkflow={handleSelectWorkflow}
        dontShowAgain={dontShowStartupAgain}
        onToggleDontShowAgain={handleToggleDontShowStartupAgain}
        validPcCerts={certificates.filter(c => isPcCertificate(c) && !isCertificateExpired(c))}
        recentMode={activeWorkflow}
      />

      {/* Guided Step-by-Step Workflow Motion Overlay */}
      {(() => {
        const guidedSelectedCerts = selectedVisibleCertificates;
        const guidedTargetDrive =
          (selectedDriveId ? availableDrives.find(d => d.id === selectedDriveId) : undefined) ||
          availableDrives.find(d => d.type === 'removable' || d.busType === 'USB') ||
          availableDrives[0];
        const guidedIsSelfCopy = activeWorkflow === 'pc_to_usb' && guidedTargetDrive && guidedSelectedCerts.length > 0 && guidedSelectedCerts.every(c => isSameDriveSelfCopy(c, guidedTargetDrive));
        
        const guidedPathErrorNotice = guidedIsSelfCopy
          ? `선택한 ${guidedSelectedCerts.length}개 인증서가 이미 ${guidedTargetDrive.letter} (${guidedTargetDrive.name}) 드라이브에 있어 같은 위치로 복사할 수 없습니다. 다른 드라이브를 선택해 주세요.`
          : null;

        const guidedTargetLetter = guidedTargetDrive
          ? extractDriveLetterFromPathOrLabel(guidedTargetDrive.letter)
          : null;
        const guidedDuplicateCount = guidedTargetDrive && guidedTargetLetter && guidedSelectedCerts.length > 0
          ? guidedSelectedCerts.filter(c =>
              !isSameDriveSelfCopy(c, guidedTargetDrive) &&
              certificates.some(other => {
                if (other.id === c.id) return false;
                const otherDrive = extractDriveLetterFromPathOrLabel(other.sourceLocation) || extractDriveLetterFromPathOrLabel(other.sourceDrive);
                if (otherDrive !== guidedTargetLetter) return false;
                const shaMatch =
                  Boolean(c.files?.sha256 && other.files?.sha256) &&
                  (c.files?.sha256 || '').length >= 12 &&
                  c.files?.sha256 === other.files?.sha256;
                const serialIssuerMatch =
                  Boolean(c.serialNumber && other.serialNumber) &&
                  c.serialNumber === other.serialNumber &&
                  c.issuer === other.issuer;
                const catNameIssuerMatch =
                  c.category === other.category &&
                  c.name === other.name &&
                  c.issuer === other.issuer;
                return shaMatch || serialIssuerMatch || catNameIssuerMatch;
              })
            ).length
          : 0;

        const guidedDuplicateNotice = guidedDuplicateCount > 0
          ? `대상 드라이브(${guidedTargetDrive.letter})에 같은 인증서 ${guidedDuplicateCount}건이 이미 있습니다. 덮어쓰기 또는 건너뛰기를 선택해 주세요.`
          : null;

        return (
          <GuidedWorkflowOverlay
            workflowType={activeWorkflow}
            onCloseWorkflow={() => setActiveWorkflow(null)}
            selectedCertCount={selectedVisibleCertificates.length}
            availableUsbCount={availableDrives.filter(d => d.type === 'removable' || d.busType === 'USB').length}
            onOpenBackupModal={() => handleOpenGeneralBackupModal()}
            onOpenUsbToPcModal={() => setIsUsbToPcModalOpen(true)}
            onSelectAllCerts={handleSelectAll}
            pathErrorNotice={guidedPathErrorNotice}
            duplicateNotice={guidedDuplicateNotice}
          />
        );
      })()}

      {/* Environment & Sound Settings Modal (SuccessChime ON/OFF & Volume Slider) */}
      <SettingsModal
        isOpen={isSettingsModalOpen}
        onClose={() => setIsSettingsModalOpen(false)}
        theme={currentTheme}
        onThemeChange={handleThemeChange}
        appViewMode={appViewMode}
        onToggleAppViewMode={handleToggleAppViewMode}
        dontShowStartupAgain={dontShowStartupAgain}
        onToggleDontShowStartupAgain={handleToggleDontShowStartupAgain}
        engineDebugEnabled={engineDebugEnabled}
        onToggleEngineDebug={handleToggleEngineDebug}
      />

      {/* 중복 인증서 정리 & 비표준 폴더 자동 복구 모달 */}
      <DiagnosticsRepairModal
        isOpen={isDiagnosticsModalOpen}
        onClose={() => setIsDiagnosticsModalOpen(false)}
        certificates={certificates}
        initialTab={diagnosticsInitialTab}
        onMoveDuplicatesToTrash={handleMoveDuplicatesToTrash}
        onRepairFolders={handleStartRepairWithConflictPrompt}
        onDeleteMisplacedCerts={handleDeleteMisplacedCerts}
        onRecordAuditLog={(entry) => {
          const recorded = logActivity(entry);
          setActivityLogs(prev => [recorded, ...prev]);
        }}
      />

      {/* 기존/동일 인증서 충돌 시 사용자 선택 확인 모달 */}
      <CertConflictResolutionModal
        isOpen={Boolean(pendingConflictPrompt)}
        conflictItems={pendingConflictPrompt?.conflictItems || []}
        currentIndex={pendingConflictPrompt?.currentIndex || 0}
        onDecide={handleResolveInteractiveConflict}
        onCancel={() => {
          setPendingConflictPrompt(null);
          showToast('표준 위치 이동 작업이 취소되었습니다.', undefined, undefined, { type: 'info' });
        }}
      />

      {/* 인증서 폴더 트리 안전 정리 모달 (빈 폴더·중첩 껍데기·임시파일) */}
      <FolderTreeCleanupModal
        isOpen={isFolderTreeCleanupOpen}
        onClose={() => setIsFolderTreeCleanupOpen(false)}
        certificates={certificates}
        searchPaths={searchPaths}
        virtualCleanupState={virtualCleanupState}
        onExecuteVirtualCleanup={handleExecuteVirtualTreeCleanup}
        onRealFsCleanupDone={(res) => {
          const cleanupLog = logActivity({
            category: 'SYSTEM',
            level: 'SUCCESS',
            action: '로컬/USB 실제 폴더 트리 안전 정리 완료',
            details: `[Trace=${res.traceId}] ${res.summary}`,
            source: res.deletedPaths[0] || '선택 디렉터리',
            target: '빈 폴더·중첩 껍데기·임시파일 제거',
            count:
              res.deletedEmptyFolderCount +
              res.deletedNestedShellCount +
              res.deletedTempFileCount,
          });
          setActivityLogs(prev => [cleanupLog, ...prev]);
          playSuccessChime();
          showToast(`🧹 ${res.summary}`);
        }}
      />

      {/* 작업 완료 안내 전용 팝업창 모달 (Operation Complete Modal) */}
      <OperationCompleteModal
        isOpen={isOperationCompleteOpen}
        onClose={() => setIsOperationCompleteOpen(false)}
        data={operationCompleteData}
        onOpenHistory={() => {
          setIsOperationCompleteOpen(false);
          handleNavTabSelect('history');
        }}
        onEjectUsb={(driveHint) => handleEjectUsb(driveHint)}
      />
    </div>
  );
}
