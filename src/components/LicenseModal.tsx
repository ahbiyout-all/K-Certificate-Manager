import React from 'react';
import { Shield, X } from 'lucide-react';
import { APP_VERSION, DEVELOPER_INFO } from '../version';

interface LicenseModalProps {
  isOpen: boolean;
  onClose: () => void;
}

const OPEN_SOURCE_LIST = [
  { name: 'React 19 & React DOM', license: 'MIT' },
  { name: 'Vite 6', license: 'MIT' },
  { name: 'Tailwind CSS v4', license: 'MIT' },
  { name: 'Lucide React', license: 'ISC' },
  { name: 'TypeScript', license: 'Apache-2.0' },
];

export const LicenseModal: React.FC<LicenseModalProps> = ({ isOpen, onClose }) => {
  if (!isOpen) return null;

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-slate-900/60 backdrop-blur-xs"
      onClick={onClose}
    >
      <div
        className="bg-white rounded-2xl shadow-2xl border border-slate-200 w-full max-w-lg overflow-hidden"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="px-5 py-4 bg-slate-900 text-white flex items-center justify-between">
          <div className="flex items-center gap-2.5">
            <Shield className="w-5 h-5 text-sky-400 shrink-0" />
            <div>
              <h2 className="text-sm font-bold">프로그램 정보 · 라이선스</h2>
              <p className="text-[11px] text-slate-400">K-인증서 매니저 v{APP_VERSION}</p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="p-1.5 text-slate-400 hover:text-white hover:bg-slate-800 rounded-lg cursor-pointer"
            aria-label="닫기"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="p-5 space-y-4 text-xs text-slate-700 leading-relaxed">
          <div className="space-y-1">
            <div className="font-bold text-slate-900">사용 허가 (무료 배포)</div>
            <p>
              개인·공공기관·교육기관·기업 모두 무료로 사용할 수 있으며, 소프트웨어는 있는 그대로(AS-IS) 제공됩니다.
            </p>
            <p className="text-slate-500">
              Copyright (c) 2026 {DEVELOPER_INFO.author} · (주)청운정보시스템
            </p>
          </div>

          <div className="p-3 bg-slate-50 border border-slate-200 rounded-xl space-y-1">
            <div className="font-bold text-slate-900">보안 안내</div>
            <p>
              웹 버전은 브라우저 내 미리보기·관리 용도로 동작하며, 실제 Windows 파일 시스템·USB 하드웨어 감지·DPAPI/AES-256-GCM 암호화 보관은 Windows 데스크톱 앱(WPF)에서 수행됩니다.
            </p>
          </div>

          <div className="space-y-1.5">
            <div className="font-bold text-slate-900">주요 오픈소스 구성</div>
            <ul className="divide-y divide-slate-100 border border-slate-200 rounded-xl overflow-hidden">
              {OPEN_SOURCE_LIST.map((lib) => (
                <li key={lib.name} className="px-3 py-2 flex items-center justify-between bg-white">
                  <span className="font-medium text-slate-800">{lib.name}</span>
                  <span className="text-[11px] text-slate-500">{lib.license}</span>
                </li>
              ))}
            </ul>
          </div>
        </div>

        <div className="px-5 py-3 bg-slate-50 border-t border-slate-200 flex justify-end">
          <button
            type="button"
            onClick={onClose}
            className="px-4 py-1.5 bg-slate-900 hover:bg-slate-800 text-white text-xs font-bold rounded-lg cursor-pointer"
          >
            닫기
          </button>
        </div>
      </div>
    </div>
  );
};
