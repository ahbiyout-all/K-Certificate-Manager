import React, { useState, useMemo } from 'react';
import { HardDrive, ArrowDownLeft, Save } from 'lucide-react';
import { DiskDrive, CertificateItem } from '../types';
import {
  filterPhysicalDrivesOnly,
  isRemovableOrExternalDrive,
  sortDrivesByPriority,
} from '../utils/driveFilter';
import { getDriveColorInfo, extractDriveLetterChar } from '../utils/driveColors';
import { extractDriveLetterFromPathOrLabel } from '../utils/certDiagnostics';

interface ConnectedDrivesBarProps {
  availableDrives: DiskDrive[];
  certificates?: CertificateItem[];
  selectedDriveId: string;
  onSelectDriveId: (id: string) => void;
  onBackupToDrive?: (driveId: string) => void;
  onOpenUsbToPc?: (driveLetter?: string) => void;
}

export const ConnectedDrivesBar: React.FC<ConnectedDrivesBarProps> = ({
  availableDrives,
  certificates = [],
  selectedDriveId,
  onSelectDriveId,
  onBackupToDrive,
  onOpenUsbToPc,
}) => {
  const [filterType, setFilterType] = useState<'removable' | 'all'>('removable');

  const physicalOnlyDrives = useMemo(() => filterPhysicalDrivesOnly(availableDrives), [availableDrives]);

  const filteredDrives = useMemo(() => {
    const scoped = physicalOnlyDrives.filter(d => {
      if (filterType === 'removable') {
        return isRemovableOrExternalDrive(d);
      }
      return true;
    });
    return sortDrivesByPriority(scoped, 'device_priority');
  }, [physicalOnlyDrives, filterType]);

  return (
    <div
      className="wpf-card wpf-native p-3"
      style={{
        backgroundColor: 'var(--wpf-bg-card)',
        border: '1px solid var(--wpf-border)',
        borderRadius: '8px',
      }}
    >
      {/* Top Header Bar */}
      <div className="flex flex-wrap items-center justify-between gap-2 mb-2.5">
        <div className="flex items-center gap-2 shrink-0">
          <HardDrive className="w-4 h-4" style={{ color: 'var(--wpf-accent-text)' }} />
          <span
            className="text-xs font-bold"
            style={{ color: 'var(--wpf-accent-text)' }}
          >
            연결된 드라이브 현황
          </span>
          <span
            className="text-[11px] px-2 py-0.5 rounded-full tabular-nums"
            style={{
              backgroundColor: 'var(--wpf-bg-dark)',
              border: '1px solid var(--wpf-border)',
              color: 'var(--wpf-text-secondary)',
            }}
          >
            총 {filteredDrives.length}개 감지됨
          </span>
        </div>

        {/* Scope Toggle */}
        <div
          className="inline-flex p-0.5 rounded-[6px]"
          style={{
            backgroundColor: 'var(--wpf-bg-dark)',
            border: '1px solid var(--wpf-border)',
          }}
        >
          <button
            type="button"
            onClick={() => setFilterType('removable')}
            className={`px-2.5 py-1 rounded-[4px] text-[11px] font-bold transition-colors cursor-pointer whitespace-nowrap ${
              filterType === 'removable' ? 'bg-[#2563EB] text-white' : ''
            }`}
            style={filterType !== 'removable' ? { color: 'var(--wpf-text-secondary)' } : undefined}
          >
            USB 백업 드라이브
          </button>
          <button
            type="button"
            onClick={() => setFilterType('all')}
            className={`px-2.5 py-1 rounded-[4px] text-[11px] font-bold transition-colors cursor-pointer whitespace-nowrap ${
              filterType === 'all' ? 'bg-[#2563EB] text-white' : ''
            }`}
            style={filterType !== 'all' ? { color: 'var(--wpf-text-secondary)' } : undefined}
          >
            <span>내 컴퓨터 포함 전체</span>
          </button>
        </div>
      </div>

      {/* Drive Cards Grid */}
      <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-2.5">
        {filteredDrives.map(drive => {
          const isSelected = selectedDriveId === drive.id;
          const isUsb = drive.type === 'removable' || drive.busType === 'USB';
          const dColor = getDriveColorInfo(drive.letter);
          const letterClean = extractDriveLetterChar(drive.letter);
          const normalizedDriveColon = extractDriveLetterFromPathOrLabel(drive.letter);
          const certCount = normalizedDriveColon
            ? certificates.filter(c => {
                const locDrive = extractDriveLetterFromPathOrLabel(c.sourceLocation);
                const srcDrive = extractDriveLetterFromPathOrLabel(c.sourceDrive);
                const loc = (c.sourceLocation || '').toUpperCase();
                const drv = (c.sourceDrive || '').toUpperCase();
                return (
                  locDrive === normalizedDriveColon ||
                  srcDrive === normalizedDriveColon ||
                  loc.startsWith(normalizedDriveColon) ||
                  drv.startsWith(normalizedDriveColon) ||
                  drv.includes(`(${normalizedDriveColon})`)
                );
              }).length
            : 0;
          const hasCerts = certCount > 0;

          return (
            <div
              key={drive.id}
              onClick={() => onSelectDriveId(drive.id)}
              className={`wpf-native rounded-[6px] px-3 py-2 cursor-pointer transition-colors flex flex-col justify-between gap-2 ${
                isSelected ? 'ring-1 ring-[#3B82F6]' : ''
              }`}
              style={{
                backgroundColor: 'var(--wpf-bg-dark)',
                border: isSelected ? '1px solid #3B82F6' : '1px solid var(--wpf-border)',
              }}
            >
              <div className="flex items-start justify-between gap-2">
                <div className="min-w-0 flex-1 space-y-1">
                  <div className="flex items-center gap-1.5 flex-wrap">
                    <span
                      className="text-[11px] font-mono font-extrabold px-1.5 py-0.5 rounded-[4px] border shrink-0"
                      style={{
                        backgroundColor: dColor.bgHex,
                        borderColor: dColor.borderHex,
                        color: dColor.textHex,
                      }}
                    >
                      [{dColor.letter}]
                    </span>
                    <span
                      className="text-[13px] font-extrabold truncate max-w-[130px]"
                      style={{ color: 'var(--wpf-text-primary)' }}
                      title={drive.name}
                    >
                      {drive.name.split('(')[0].trim()}
                    </span>
                    <span
                      className="text-[9px] font-semibold px-1.5 py-0.5 rounded-[3px] shrink-0"
                      style={{
                        backgroundColor: 'var(--wpf-badge-cat-bg)',
                        color: 'var(--wpf-badge-cat-text)',
                      }}
                    >
                      {drive.physicalPortDetail || (isUsb ? '외장 USB' : '내부 디스크')}
                    </span>
                  </div>

                  <div
                    className="text-[10px] tabular-nums"
                    style={{ color: 'var(--wpf-text-secondary)' }}
                  >
                    여유 {drive.freeSpace} / {drive.totalSpace}
                  </div>

                  <div>
                    <span
                      className="inline-block text-[10px] font-semibold px-1.5 py-0.5 rounded-[4px]"
                      style={{
                        backgroundColor: hasCerts
                          ? 'var(--wpf-badge-valid-bg)'
                          : 'var(--wpf-badge-expiring-bg)',
                        color: hasCerts
                          ? 'var(--wpf-badge-valid-text)'
                          : 'var(--wpf-badge-expiring-text)',
                      }}
                    >
                      {hasCerts ? `인증서 ${certCount}건 보관` : '빈 드라이브 (백업 추천)'}
                    </span>
                  </div>
                </div>

                {/* Right Quick Actions */}
                <div className="flex flex-col gap-1 shrink-0">
                  <button
                    type="button"
                    onClick={(e) => {
                      e.stopPropagation();
                      if (onBackupToDrive) {
                        onBackupToDrive(drive.id);
                      } else {
                        onSelectDriveId(drive.id);
                      }
                    }}
                    className="wpf-btn-secondary wpf-native px-2.5 py-1 text-[11px] font-semibold flex items-center gap-1 cursor-pointer whitespace-nowrap"
                    title={`${drive.letter} 드라이브로 백업`}
                  >
                    <Save className="w-3 h-3" />
                    <span>백업</span>
                  </button>
                  {isUsb && hasCerts && onOpenUsbToPc && (
                    <button
                      type="button"
                      onClick={(e) => {
                        e.stopPropagation();
                        onOpenUsbToPc(letterClean);
                      }}
                      className="wpf-btn-secondary wpf-native px-2.5 py-1 text-[11px] font-semibold flex items-center gap-1 cursor-pointer whitespace-nowrap"
                      style={{ color: 'var(--wpf-accent-green)' }}
                      title={`${drive.letter} 인증서를 컴퓨터로 가져오기`}
                    >
                      <ArrowDownLeft className="w-3 h-3" />
                      <span>가져오기</span>
                    </button>
                  )}
                </div>
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
};
