/**
 * @license
 * SPDX-License-Identifier: Apache-2.0
 */

import React, { useMemo, useState, useEffect, useRef } from 'react';
import {
  CheckCircle2,
  AlertTriangle,
  XCircle,
  HardDrive,
  Usb,
  Search,
  PanelRightClose,
  PanelRightOpen,
  ArrowRight,
  Monitor,
  ShieldCheck,
  FolderOpen,
  FileKey2,
  RefreshCw,
  Loader2,
} from 'lucide-react';
import { INITIAL_CERTIFICATES, INITIAL_DRIVES } from './data/defaultCertificates';
import { THEME_OPTIONS } from './data/themes';
import { BRANDING_ASSETS } from './data/brandingAssets';
import { AppTheme, CertCategory, CertificateItem } from './types';
import { getDriveColorInfo, extractDriveLetterChar } from './utils/driveColors';
import { APP_VERSION } from './version';

type NavFilter = 'all' | 'NPKI' | 'GPKI' | 'EPKI' | 'expiring' | 'expired';

function getCategoryLabel(category: CertCategory): string {
  switch (category) {
    case 'GPKI_GOV':
      return '공무원 (GPKI)';
    case 'EPKI_EDU':
      return '교육기관 (EPKI)';
    case 'NPKI_CORP':
      return '법인·사업자 (NPKI)';
    case 'NPKI_BANK':
      return '은행·공동 (NPKI)';
    default:
      return '기타';
  }
}

function getCategoryBadgeStyle(category: CertCategory): React.CSSProperties {
  switch (category) {
    case 'GPKI_GOV':
      return {
        backgroundColor: 'var(--wpf-badge-gpki-bg)',
        borderColor: 'var(--wpf-badge-gpki-border)',
        color: 'var(--wpf-badge-gpki-text)',
      };
    case 'EPKI_EDU':
      return {
        backgroundColor: 'var(--wpf-badge-epki-bg)',
        borderColor: 'var(--wpf-badge-epki-border)',
        color: 'var(--wpf-badge-epki-text)',
      };
    case 'NPKI_CORP':
      return {
        backgroundColor: 'var(--wpf-badge-corp-bg)',
        borderColor: 'var(--wpf-badge-corp-border)',
        color: 'var(--wpf-badge-corp-text)',
      };
    default:
      return {
        backgroundColor: 'var(--wpf-badge-cat-bg)',
        borderColor: 'var(--wpf-accent-blue)',
        color: 'var(--wpf-badge-cat-text)',
      };
  }
}

function StatusBadge({ cert }: { cert: CertificateItem }) {
  if (cert.status === 'expired') {
    return (
      <span
        className="inline-flex items-center gap-1 px-2 py-0.5 rounded border text-[11px] font-semibold whitespace-nowrap"
        style={{
          backgroundColor: 'var(--wpf-badge-expired-bg)',
          borderColor: 'var(--wpf-badge-expired-border)',
          color: 'var(--wpf-badge-expired-text)',
        }}
      >
        <XCircle className="w-3 h-3" />
        만료됨
      </span>
    );
  }
  if (cert.status === 'expiring') {
    return (
      <span
        className="inline-flex items-center gap-1 px-2 py-0.5 rounded border text-[11px] font-semibold whitespace-nowrap"
        style={{
          backgroundColor: 'var(--wpf-badge-expiring-bg)',
          borderColor: 'var(--wpf-badge-expiring-border)',
          color: 'var(--wpf-badge-expiring-text)',
        }}
      >
        <AlertTriangle className="w-3 h-3" />
        만료 임박 ({cert.daysRemaining}일)
      </span>
    );
  }
  return (
    <span
      className="inline-flex items-center gap-1 px-2 py-0.5 rounded border text-[11px] font-semibold whitespace-nowrap"
      style={{
        backgroundColor: 'var(--wpf-badge-valid-bg)',
        borderColor: 'var(--wpf-badge-valid-border)',
        color: 'var(--wpf-badge-valid-text)',
      }}
    >
      <CheckCircle2 className="w-3 h-3" />
      정상
    </span>
  );
}

function DriveBadge({ source }: { source: string }) {
  const color = getDriveColorInfo(source);
  const letter = extractDriveLetterChar(source);
  return (
    <span
      className="inline-flex items-center justify-center px-2 py-0.5 rounded border text-[11px] font-extrabold font-mono whitespace-nowrap"
      style={{
        backgroundColor: color.bgHex,
        borderColor: color.borderHex,
        color: color.textHex,
      }}
    >
      [{letter}:]
    </span>
  );
}

export default function App() {
  const [theme, setTheme] = useState<AppTheme>('dark');
  const [uiMode, setUiMode] = useState<'simple' | 'advanced'>('advanced');
  const [navFilter, setNavFilter] = useState<NavFilter>('all');
  const [driveFilter, setDriveFilter] = useState<string>('all');
  const [searchQuery, setSearchQuery] = useState('');
  const [showDetailPanel, setShowDetailPanel] = useState(true);
  const [selectedCertId, setSelectedCertId] = useState<string>(INITIAL_CERTIFICATES[0]?.id ?? '');
  const [isScanningDrives, setIsScanningDrives] = useState(false);
  const [scanStageText, setScanStageText] = useState('');
  const [scanProgress, setScanProgress] = useState(0);
  const [lastScanMessage, setLastScanMessage] = useState('');
  const [scanCycle, setScanCycle] = useState(0);
  const scanTimersRef = useRef<number[]>([]);

  useEffect(() => {
    document.documentElement.setAttribute('data-theme', theme);
  }, [theme]);

  useEffect(() => {
    return () => {
      scanTimersRef.current.forEach((id) => window.clearTimeout(id));
      scanTimersRef.current = [];
    };
  }, []);

  const previewDrives = useMemo(() => INITIAL_DRIVES.slice(0, 4), []);

  const handleSimulateRefresh = () => {
    if (isScanningDrives) return;

    scanTimersRef.current.forEach((id) => window.clearTimeout(id));
    scanTimersRef.current = [];

    setIsScanningDrives(true);
    setLastScanMessage('');
    setScanStageText('USB 드라이브 연결 확인 중...');
    setScanProgress(35);

    const t1 = window.setTimeout(() => {
      setScanStageText('NPKI · GPKI · EPKI 인증서 탐색 중...');
      setScanProgress(80);
    }, 650);

    const t2 = window.setTimeout(() => {
      setScanProgress(100);
      setIsScanningDrives(false);
      setScanStageText('');
      setScanCycle((c) => c + 1);
      const timeText = new Date().toLocaleTimeString('ko-KR', {
        hour: '2-digit',
        minute: '2-digit',
        second: '2-digit',
      });
      setLastScanMessage(`탐색 완료 · 드라이브 ${previewDrives.length}개 · 인증서 ${INITIAL_CERTIFICATES.length}건 (${timeText})`);
    }, 1450);

    scanTimersRef.current = [t1, t2];
  };

  const filteredCerts = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    return INITIAL_CERTIFICATES.filter((cert) => {
      if (navFilter === 'NPKI' && !cert.category.startsWith('NPKI')) return false;
      if (navFilter === 'GPKI' && cert.category !== 'GPKI_GOV') return false;
      if (navFilter === 'EPKI' && cert.category !== 'EPKI_EDU') return false;
      if (navFilter === 'expiring' && cert.status !== 'expiring') return false;
      if (navFilter === 'expired' && cert.status !== 'expired') return false;

      if (driveFilter !== 'all') {
        const certLetter = extractDriveLetterChar(cert.sourceDrive || cert.sourceLocation);
        if (certLetter !== driveFilter) return false;
      }

      if (q) {
        const haystack = `${cert.name} ${cert.issuer} ${cert.policy} ${cert.sourceLocation}`.toLowerCase();
        if (!haystack.includes(q)) return false;
      }
      return true;
    });
  }, [navFilter, driveFilter, searchQuery]);

  const selectedCert = useMemo(
    () =>
      filteredCerts.find((c) => c.id === selectedCertId) ??
      filteredCerts[0] ??
      null,
    [filteredCerts, selectedCertId]
  );

  const counts = useMemo(
    () => ({
      all: INITIAL_CERTIFICATES.length,
      NPKI: INITIAL_CERTIFICATES.filter((c) => c.category.startsWith('NPKI')).length,
      GPKI: INITIAL_CERTIFICATES.filter((c) => c.category === 'GPKI_GOV').length,
      EPKI: INITIAL_CERTIFICATES.filter((c) => c.category === 'EPKI_EDU').length,
      expiring: INITIAL_CERTIFICATES.filter((c) => c.status === 'expiring').length,
      expired: INITIAL_CERTIFICATES.filter((c) => c.status === 'expired').length,
    }),
    []
  );

  const navItems: Array<{ id: NavFilter; label: string; count: number }> = [
    { id: 'all', label: '전체 인증서', count: counts.all },
    { id: 'NPKI', label: '은행·공동 (NPKI)', count: counts.NPKI },
    { id: 'GPKI', label: '공무원 (GPKI)', count: counts.GPKI },
    { id: 'EPKI', label: '교육기관 (EPKI)', count: counts.EPKI },
    { id: 'expiring', label: '만료 임박', count: counts.expiring },
    { id: 'expired', label: '만료됨', count: counts.expired },
  ];

  const driveLetters = useMemo(() => {
    const letters = new Set<string>(['C', 'D', 'E', 'F']);
    INITIAL_CERTIFICATES.forEach((c) => letters.add(extractDriveLetterChar(c.sourceDrive || c.sourceLocation)));
    return Array.from(letters).sort();
  }, []);

  return (
    <div className="wpf-shell min-h-screen flex flex-col">
      {/* WPF Header Bar */}
      <header
        className="border-b px-4 py-2.5 flex flex-wrap items-center justify-between gap-3"
        style={{ backgroundColor: 'var(--wpf-bg-card)', borderColor: 'var(--wpf-border)' }}
      >
        <div className="flex items-center gap-3">
          <img
            src={BRANDING_ASSETS.appIcon}
            alt="K-인증서 매니저"
            className="w-8 h-8 rounded-md object-cover border"
            style={{ borderColor: 'var(--wpf-border)' }}
          />
          <div>
            <div className="flex items-center gap-2">
              <h1 className="text-sm font-bold tracking-tight" style={{ color: 'var(--wpf-text-primary)' }}>
                K-인증서 매니저
              </h1>
              <span
                className="text-[11px] font-mono px-1.5 py-0.5 rounded border"
                style={{
                  backgroundColor: 'var(--wpf-bg-dark)',
                  borderColor: 'var(--wpf-border)',
                  color: 'var(--wpf-text-secondary)',
                }}
              >
                v{APP_VERSION}
              </span>
              <span
                className="text-[11px] font-semibold px-2 py-0.5 rounded border"
                style={{
                  backgroundColor: 'var(--wpf-badge-cat-bg)',
                  borderColor: 'var(--wpf-accent-blue)',
                  color: 'var(--wpf-badge-cat-text)',
                }}
              >
                WPF 레이아웃 미리보기
              </span>
            </div>
            <p className="text-[11px]" style={{ color: 'var(--wpf-text-muted)' }}>
              실제 인증서 탐색·복사·휴지통 기능은 Windows 데스크톱(WPF) 앱에서 동작합니다.
            </p>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          {/* Simple / Advanced Mode Toggle */}
          <div
            className="inline-flex rounded-md p-0.5 border"
            style={{ backgroundColor: 'var(--wpf-bg-dark)', borderColor: 'var(--wpf-border)' }}
          >
            <button
              type="button"
              onClick={() => setUiMode('simple')}
              className={`px-2.5 py-1 text-xs rounded ${
                uiMode === 'simple' ? 'wpf-nav-radio-active' : 'wpf-nav-radio'
              }`}
            >
              간편 모드
            </button>
            <button
              type="button"
              onClick={() => setUiMode('advanced')}
              className={`px-2.5 py-1 text-xs rounded ${
                uiMode === 'advanced' ? 'wpf-nav-radio-active' : 'wpf-nav-radio'
              }`}
            >
              상세 모드
            </button>
          </div>

          {/* 4-Theme Switcher */}
          <div
            className="inline-flex items-center gap-1 rounded-md p-1 border"
            style={{ backgroundColor: 'var(--wpf-bg-dark)', borderColor: 'var(--wpf-border)' }}
            aria-label="테마 선택"
          >
            {THEME_OPTIONS.map((opt) => (
              <button
                key={opt.id}
                type="button"
                onClick={() => setTheme(opt.id)}
                title={`${opt.name} (${opt.subName})`}
                className="px-2 py-0.5 text-[11px] rounded border transition-colors"
                style={{
                  backgroundColor: theme === opt.id ? 'var(--wpf-accent-blue)' : 'transparent',
                  borderColor: theme === opt.id ? 'var(--wpf-accent-blue-hover)' : 'transparent',
                  color: theme === opt.id ? '#FFFFFF' : 'var(--wpf-text-secondary)',
                }}
              >
                {opt.name.replace(' 테마', '')}
              </button>
            ))}
          </div>
        </div>
      </header>

      {/* Main Body */}
      <div className="flex-1 flex min-h-0 overflow-hidden">
        {/* Left Navigation Sidebar */}
        <aside
          className="w-56 shrink-0 border-r p-3 flex flex-col gap-4 overflow-y-auto"
          style={{ backgroundColor: 'var(--wpf-bg-card)', borderColor: 'var(--wpf-border)' }}
        >
          <div>
            <div
              className="text-[11px] font-semibold px-2 mb-1.5"
              style={{ color: 'var(--wpf-text-muted)' }}
            >
              인증서 분류
            </div>
            <nav className="flex flex-col gap-1">
              {navItems.map((item) => {
                const active = navFilter === item.id;
                return (
                  <button
                    key={item.id}
                    type="button"
                    onClick={() => setNavFilter(item.id)}
                    className={`w-full flex items-center justify-between px-2.5 py-1.5 text-xs text-left ${
                      active ? 'wpf-nav-radio-active' : 'wpf-nav-radio'
                    }`}
                  >
                    <span>{item.label}</span>
                    <span className="font-mono text-[11px] opacity-85">{item.count}</span>
                  </button>
                );
              })}
            </nav>
          </div>

          <div className="border-t pt-3" style={{ borderColor: 'var(--wpf-border)' }}>
            <div
              className="text-[11px] font-semibold px-2 mb-1.5"
              style={{ color: 'var(--wpf-text-muted)' }}
            >
              저장 위치 필터
            </div>
            <div className="flex flex-wrap gap-1.5 px-1">
              <button
                type="button"
                onClick={() => setDriveFilter('all')}
                className="px-2 py-0.5 rounded border text-[11px] font-semibold"
                style={{
                  backgroundColor: driveFilter === 'all' ? 'var(--wpf-accent-blue)' : 'var(--wpf-bg-dark)',
                  borderColor: driveFilter === 'all' ? 'var(--wpf-accent-blue-hover)' : 'var(--wpf-border)',
                  color: driveFilter === 'all' ? '#FFFFFF' : 'var(--wpf-text-secondary)',
                }}
              >
                전체
              </button>
              {driveLetters.map((letter) => {
                const c = getDriveColorInfo(letter);
                const selected = driveFilter === letter;
                return (
                  <button
                    key={letter}
                    type="button"
                    onClick={() => setDriveFilter(letter)}
                    className="px-2 py-0.5 rounded border text-[11px] font-extrabold font-mono"
                    style={{
                      backgroundColor: c.bgHex,
                      borderColor: selected ? 'var(--wpf-text-primary)' : c.borderHex,
                      color: c.textHex,
                      boxShadow: selected ? '0 0 0 1px var(--wpf-text-primary)' : 'none',
                    }}
                  >
                    {letter}:
                  </button>
                );
              })}
            </div>
          </div>

          <div
            className="mt-auto rounded-md border p-2.5 text-[11px] leading-relaxed"
            style={{
              backgroundColor: 'var(--wpf-bg-dark)',
              borderColor: 'var(--wpf-border)',
              color: 'var(--wpf-text-secondary)',
            }}
          >
            <div className="flex items-center gap-1.5 font-semibold mb-1" style={{ color: 'var(--wpf-accent-text)' }}>
              <ShieldCheck className="w-3.5 h-3.5" />
              샘플 화면 안내
            </div>
            이 웹 화면은 UI 구성과 드라이브 색상(E: 노란색 등)을 확인하기 위한 읽기 전용 미리보기입니다.
          </div>
        </aside>

        {/* Center Workspace */}
        <main className="flex-1 min-w-0 p-4 overflow-y-auto flex flex-col gap-3">
          {uiMode === 'simple' ? (
            <section className="max-w-3xl mx-auto w-full py-6 flex flex-col gap-4">
              <div className="wpf-card p-5">
                <h2 className="text-base font-bold mb-1" style={{ color: 'var(--wpf-text-primary)' }}>
                  간편 모드 레이아웃
                </h2>
                <p className="text-xs mb-4" style={{ color: 'var(--wpf-text-secondary)' }}>
                  처음 사용하는 분을 위한 핵심 전송 화면 구성입니다. 실제 파일 복사는 Windows WPF 앱에서 실행됩니다.
                </p>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                  <div className="wpf-well p-4 flex flex-col gap-2">
                    <div className="flex items-center gap-2 text-sm font-bold" style={{ color: 'var(--wpf-text-primary)' }}>
                      <Monitor className="w-4 h-4" style={{ color: 'var(--wpf-accent-text)' }} />
                      <span>PC</span>
                      <ArrowRight className="w-3.5 h-3.5" />
                      <Usb className="w-4 h-4" style={{ color: 'var(--wpf-accent-green)' }} />
                      <span>USB 백업</span>
                    </div>
                    <p className="text-xs" style={{ color: 'var(--wpf-text-secondary)' }}>
                      내 컴퓨터(C:\GPKI, AppData\LocalLow\NPKI·EPKI)의 유효한 인증서를 USB로 복사합니다.
                    </p>
                  </div>
                  <div className="wpf-well p-4 flex flex-col gap-2">
                    <div className="flex items-center gap-2 text-sm font-bold" style={{ color: 'var(--wpf-text-primary)' }}>
                      <Usb className="w-4 h-4" style={{ color: 'var(--wpf-accent-green)' }} />
                      <span>USB</span>
                      <ArrowRight className="w-3.5 h-3.5" />
                      <Monitor className="w-4 h-4" style={{ color: 'var(--wpf-accent-text)' }} />
                      <span>PC 가져오기</span>
                    </div>
                    <p className="text-xs" style={{ color: 'var(--wpf-text-secondary)' }}>
                      이동식 USB의 인증서를 현재 PC의 표준 폴더로 중복 확인 후 안전하게 가져옵니다.
                    </p>
                  </div>
                </div>
              </div>

              <div className="wpf-card p-4 flex items-center justify-between gap-3">
                <div className="text-xs" style={{ color: 'var(--wpf-text-secondary)' }}>
                  현재 샘플 데이터: 총 <strong style={{ color: 'var(--wpf-text-primary)' }}>{counts.all}건</strong>{' '}
                  (만료 임박 {counts.expiring}건 · 만료됨 {counts.expired}건)
                </div>
                <button
                  type="button"
                  onClick={() => setUiMode('advanced')}
                  className="wpf-btn-primary px-3 py-1.5 text-xs"
                >
                  상세 목록 레이아웃 보기
                </button>
              </div>
            </section>
          ) : (
            <>
              {/* Connected Drives Bar */}
              <section className="wpf-card p-3" aria-busy={isScanningDrives}>
                <div className="flex flex-wrap items-center justify-between gap-2 mb-2">
                  <div className="flex items-center gap-2 text-xs font-bold" style={{ color: 'var(--wpf-accent-text)' }}>
                    <HardDrive className="w-4 h-4" />
                    <span>연결된 드라이브 현황 (샘플)</span>
                    {isScanningDrives && (
                      <span
                        className="inline-flex items-center gap-1 px-2 py-0.5 rounded border text-[11px] font-medium"
                        style={{
                          backgroundColor: 'var(--wpf-badge-cat-bg)',
                          borderColor: 'var(--wpf-accent-blue)',
                          color: 'var(--wpf-badge-cat-text)',
                        }}
                      >
                        <Loader2 className="w-3 h-3 animate-spin" />
                        {scanStageText}
                      </span>
                    )}
                    {!isScanningDrives && lastScanMessage && (
                      <span className="text-[11px] font-normal" style={{ color: 'var(--wpf-accent-green)' }}>
                        {lastScanMessage}
                      </span>
                    )}
                  </div>
                  <div className="flex items-center gap-2">
                    <span className="text-[11px]" style={{ color: 'var(--wpf-text-muted)' }}>
                      {isScanningDrives ? '탐색 중...' : `${previewDrives.length}개 표시됨`}
                    </span>
                    <button
                      type="button"
                      onClick={handleSimulateRefresh}
                      disabled={isScanningDrives}
                      className="wpf-btn-secondary inline-flex items-center gap-1.5 px-2.5 py-1 text-[11px] disabled:opacity-60 disabled:cursor-not-allowed"
                      title="USB 연결 및 인증서 탐색 시뮬레이션"
                    >
                      <RefreshCw className={`w-3.5 h-3.5 ${isScanningDrives ? 'animate-spin' : ''}`} />
                      <span>{isScanningDrives ? '탐색 중...' : '새로고침'}</span>
                    </button>
                  </div>
                </div>

                {/* Scan Progress Bar */}
                {isScanningDrives && (
                  <div
                    className="h-1.5 w-full rounded-full overflow-hidden mb-2.5"
                    style={{ backgroundColor: 'var(--wpf-bg-dark)' }}
                  >
                    <div
                      className="h-full rounded-full transition-all duration-500 ease-out"
                      style={{
                        width: `${scanProgress}%`,
                        backgroundColor: 'var(--wpf-accent-blue)',
                      }}
                    />
                  </div>
                )}

                <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-2">
                  {isScanningDrives
                    ? previewDrives.map((drive) => (
                        <div
                          key={`skeleton-${drive.id}`}
                          className="wpf-well px-3 py-2 animate-pulse flex flex-col gap-1.5"
                        >
                          <div className="flex items-center gap-1.5">
                            <div
                              className="h-5 w-9 rounded"
                              style={{ backgroundColor: 'var(--wpf-bg-hover)' }}
                            />
                            <div
                              className="h-3.5 flex-1 rounded"
                              style={{ backgroundColor: 'var(--wpf-bg-hover)' }}
                            />
                          </div>
                          <div
                            className="h-3 w-2/3 rounded"
                            style={{ backgroundColor: 'var(--wpf-bg-hover)' }}
                          />
                        </div>
                      ))
                    : previewDrives.map((drive) => {
                        const color = getDriveColorInfo(drive.letter);
                        return (
                          <div
                            key={`${drive.id}-${scanCycle}`}
                            className={`wpf-well px-3 py-2 flex items-center justify-between gap-2 ${
                              scanCycle > 0 ? 'animate-fadeIn' : ''
                            }`}
                          >
                            <div className="min-w-0">
                              <div className="flex items-center gap-1.5">
                                <span
                                  className="px-1.5 py-0.5 rounded border text-[11px] font-extrabold font-mono"
                                  style={{
                                    backgroundColor: color.bgHex,
                                    borderColor: color.borderHex,
                                    color: color.textHex,
                                  }}
                                >
                                  [{color.letter}]
                                </span>
                                <span className="text-xs font-semibold truncate" style={{ color: 'var(--wpf-text-primary)' }}>
                                  {drive.name}
                                </span>
                              </div>
                              <div className="text-[11px] mt-1" style={{ color: 'var(--wpf-text-muted)' }}>
                                {drive.type === 'removable' ? '이동식 저장장치' : '로컬 드라이브'} · 여유 {drive.freeSpace}
                              </div>
                            </div>
                          </div>
                        );
                      })}
                </div>
              </section>

              {/* Toolbar */}
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div className="relative flex-1 min-w-[220px] max-w-md">
                  <Search
                    className="w-3.5 h-3.5 absolute left-2.5 top-1/2 -translate-y-1/2"
                    style={{ color: 'var(--wpf-text-muted)' }}
                  />
                  <input
                    type="text"
                    value={searchQuery}
                    onChange={(e) => setSearchQuery(e.target.value)}
                    placeholder="소유자, 발급기관, 용도 검색..."
                    className="wpf-native w-full pl-8 pr-3 py-1.5 rounded-md border text-xs outline-none"
                    style={{
                      backgroundColor: 'var(--wpf-bg-card)',
                      borderColor: 'var(--wpf-border)',
                      color: 'var(--wpf-text-primary)',
                    }}
                  />
                </div>
                <div className="flex items-center gap-2">
                  <span className="text-xs" style={{ color: 'var(--wpf-text-secondary)' }}>
                    표시 <strong className="font-mono">{filteredCerts.length}</strong>건
                  </span>
                  <button
                    type="button"
                    onClick={() => setShowDetailPanel((v) => !v)}
                    className="wpf-btn-secondary inline-flex items-center gap-1.5 px-2.5 py-1.5 text-xs"
                  >
                    {showDetailPanel ? (
                      <>
                        <PanelRightClose className="w-3.5 h-3.5" />
                        상세 패널 숨기기
                      </>
                    ) : (
                      <>
                        <PanelRightOpen className="w-3.5 h-3.5" />
                        상세 패널 보기
                      </>
                    )}
                  </button>
                </div>
              </div>

              {/* Certificate Table */}
              <section className="wpf-card overflow-hidden flex-1 min-h-0 flex flex-col">
                <div className="overflow-auto flex-1">
                  <table className="w-full text-left border-collapse text-xs">
                    <thead>
                      <tr
                        className="border-b sticky top-0"
                        style={{
                          backgroundColor: 'var(--wpf-bg-dark)',
                          borderColor: 'var(--wpf-border)',
                          color: 'var(--wpf-text-secondary)',
                        }}
                      >
                        <th className="px-3 py-2 font-semibold w-10 text-center">#</th>
                        <th className="px-3 py-2 font-semibold w-32">상태</th>
                        <th className="px-3 py-2 font-semibold w-20">저장위치</th>
                        <th className="px-3 py-2 font-semibold w-36">구분</th>
                        <th className="px-3 py-2 font-semibold">소유자 / 발급기관</th>
                        <th className="px-3 py-2 font-semibold w-28 text-right">만료일</th>
                      </tr>
                    </thead>
                    <tbody>
                      {filteredCerts.map((cert, idx) => {
                        const isSelected = selectedCert?.id === cert.id;
                        return (
                          <tr
                            key={cert.id}
                            onClick={() => setSelectedCertId(cert.id)}
                            className="border-b cursor-pointer transition-colors"
                            style={{
                              borderColor: 'var(--wpf-border)',
                              backgroundColor: isSelected ? 'var(--wpf-selected-row)' : 'transparent',
                              color: isSelected ? 'var(--wpf-selected-row-text)' : 'var(--wpf-text-primary)',
                            }}
                          >
                            <td className="px-3 py-2.5 text-center font-mono opacity-75">{idx + 1}</td>
                            <td className="px-3 py-2.5">
                              <StatusBadge cert={cert} />
                            </td>
                            <td className="px-3 py-2.5">
                              <DriveBadge source={cert.sourceDrive || cert.sourceLocation} />
                            </td>
                            <td className="px-3 py-2.5">
                              <span
                                className="inline-block px-2 py-0.5 rounded border text-[11px] font-semibold whitespace-nowrap"
                                style={getCategoryBadgeStyle(cert.category)}
                              >
                                {getCategoryLabel(cert.category)}
                              </span>
                            </td>
                            <td className="px-3 py-2.5">
                              <div className="font-semibold truncate">{cert.name}</div>
                              <div
                                className="text-[11px] truncate"
                                style={{
                                  color: isSelected ? 'var(--wpf-selected-row-secondary)' : 'var(--wpf-text-muted)',
                                }}
                              >
                                {cert.issuer} · {cert.policy}
                              </div>
                            </td>
                            <td className="px-3 py-2.5 text-right font-mono whitespace-nowrap">
                              {cert.validTo}
                            </td>
                          </tr>
                        );
                      })}
                      {filteredCerts.length === 0 && (
                        <tr>
                          <td
                            colSpan={6}
                            className="px-4 py-10 text-center text-xs"
                            style={{ color: 'var(--wpf-text-muted)' }}
                          >
                            조건에 맞는 샘플 인증서가 없습니다.
                          </td>
                        </tr>
                      )}
                    </tbody>
                  </table>
                </div>
              </section>
            </>
          )}
        </main>

        {/* Right Detail Sidebar */}
        {uiMode === 'advanced' && showDetailPanel && (
          <aside
            className="w-72 shrink-0 border-l p-4 overflow-y-auto flex flex-col gap-3"
            style={{ backgroundColor: 'var(--wpf-bg-card)', borderColor: 'var(--wpf-border)' }}
          >
            <h2 className="text-xs font-bold" style={{ color: 'var(--wpf-accent-text)' }}>
              선택한 인증서 정보
            </h2>
            {selectedCert ? (
              <>
                <div className="wpf-well p-3 flex flex-col gap-2">
                  <div className="flex items-center justify-between gap-2">
                    <DriveBadge source={selectedCert.sourceDrive || selectedCert.sourceLocation} />
                    <StatusBadge cert={selectedCert} />
                  </div>
                  <div className="text-sm font-bold break-words" style={{ color: 'var(--wpf-text-primary)' }}>
                    {selectedCert.name}
                  </div>
                  <span
                    className="self-start px-2 py-0.5 rounded border text-[11px] font-semibold"
                    style={getCategoryBadgeStyle(selectedCert.category)}
                  >
                    {getCategoryLabel(selectedCert.category)}
                  </span>
                </div>

                <dl className="flex flex-col gap-2.5 text-xs">
                  <div>
                    <dt className="text-[11px]" style={{ color: 'var(--wpf-text-muted)' }}>
                      발급기관
                    </dt>
                    <dd className="font-medium" style={{ color: 'var(--wpf-text-primary)' }}>
                      {selectedCert.issuer}
                    </dd>
                  </div>
                  <div>
                    <dt className="text-[11px]" style={{ color: 'var(--wpf-text-muted)' }}>
                      용도
                    </dt>
                    <dd style={{ color: 'var(--wpf-text-primary)' }}>{selectedCert.policy}</dd>
                  </div>
                  <div>
                    <dt className="text-[11px]" style={{ color: 'var(--wpf-text-muted)' }}>
                      유효기간
                    </dt>
                    <dd className="font-mono" style={{ color: 'var(--wpf-text-primary)' }}>
                      {selectedCert.validFrom} ~ {selectedCert.validTo}
                    </dd>
                  </div>
                  <div>
                    <dt className="text-[11px] flex items-center gap-1" style={{ color: 'var(--wpf-text-muted)' }}>
                      <FolderOpen className="w-3 h-3" />
                      저장 경로
                    </dt>
                    <dd
                      className="font-mono text-[11px] break-all mt-0.5 p-2 rounded border"
                      style={{
                        backgroundColor: 'var(--wpf-bg-dark)',
                        borderColor: 'var(--wpf-border)',
                        color: 'var(--wpf-text-secondary)',
                      }}
                    >
                      {selectedCert.sourceLocation}
                    </dd>
                  </div>
                  <div>
                    <dt className="text-[11px] flex items-center gap-1" style={{ color: 'var(--wpf-text-muted)' }}>
                      <FileKey2 className="w-3 h-3" />
                      파일 구성
                    </dt>
                    <dd className="font-mono text-[11px] mt-0.5" style={{ color: 'var(--wpf-text-secondary)' }}>
                      {selectedCert.files.certName} / {selectedCert.files.hasKey ? selectedCert.files.keyName : '개인키 없음'}
                    </dd>
                  </div>
                </dl>
              </>
            ) : (
              <p className="text-xs" style={{ color: 'var(--wpf-text-muted)' }}>
                목록에서 인증서를 선택하세요.
              </p>
            )}
          </aside>
        )}
      </div>
    </div>
  );
}
