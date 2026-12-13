export function Brand() {
  return <div className="brand"><span className="brand-mark" aria-hidden="true">⇄</span><strong>СплитПоездка</strong></div>;
}

export function BackLink({ href, label = 'Назад' }: { href: string; label?: string }) {
  return <a className="back-link" href={href} aria-label={label}>←</a>;
}

export function Spinner() { return <span className="spinner" aria-hidden="true" />; }
