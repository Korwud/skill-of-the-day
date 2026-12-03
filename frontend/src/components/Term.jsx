import React, { useEffect, useId, useLayoutEffect, useRef, useState } from "react";
import { terms } from "../terms";

export function TermHelp({ name }) {
  const term = terms[name];
  const [open, setOpen] = useState(false), [position, setPosition] = useState(null);
  const root = useRef(null), button = useRef(null), tooltip = useRef(null);
  const id = useId();
  useLayoutEffect(() => {
    if (!open) return;
    function place() {
      const anchor = button.current.getBoundingClientRect();
      const box = tooltip.current.getBoundingClientRect();
      setPosition({
        left: Math.max(12, Math.min(anchor.left - box.width / 2 + anchor.width / 2, innerWidth - box.width - 12)),
        top: Math.max(12, anchor.bottom + box.height + 8 < innerHeight ? anchor.bottom + 8 : anchor.top - box.height - 8),
      });
    }
    place();
    window.addEventListener("resize", place);
    window.addEventListener("scroll", place, true);
    return () => {
      window.removeEventListener("resize", place);
      window.removeEventListener("scroll", place, true);
    };
  }, [open]);
  useEffect(() => {
    if (!open) return;
    const outside = event => { if (!root.current.contains(event.target)) setOpen(false); };
    document.addEventListener("pointerdown", outside);
    return () => document.removeEventListener("pointerdown", outside);
  }, [open]);
  return (
    <span ref={root} className="term-help" onPointerEnter={event => {
      if (event.pointerType !== "touch") setOpen(true);
    }} onPointerLeave={event => {
      if (event.pointerType !== "touch" && document.activeElement !== button.current) setOpen(false);
    }}>
      <button ref={button} type="button" className="term-help-button"
        aria-label={`Что означает «${term.label}»?`} aria-expanded={open}
        aria-describedby={open ? id : undefined}
        onFocus={event => { if (event.currentTarget.matches(":focus-visible")) setOpen(true); }}
        onBlur={() => setOpen(false)}
        onClick={event => { event.stopPropagation(); setOpen(value => !value); }}
        onKeyDown={event => {
          if (event.key === "Escape" && open) {
            event.preventDefault(); event.stopPropagation(); setOpen(false);
          }
        }}>
        <svg aria-hidden="true" viewBox="0 0 20 20" width="18" height="18" fill="none">
          <circle cx="10" cy="10" r="8" stroke="currentColor" />
          <path d="M7.8 7.3a2.25 2.25 0 0 1 4.4.7c0 1.5-2.2 1.6-2.2 3.2" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />
          <circle cx="10" cy="14" r=".9" fill="currentColor" />
        </svg>
      </button>
      {open && <span ref={tooltip} id={id} role="tooltip" className="term-tooltip"
        style={position || { left: 12, top: 12, visibility: "hidden" }}>
        <strong>{term.label}</strong>{term.description}
      </span>}
    </span>
  );
}

export default function Term({ name, children }) {
  return <span className="term">{children || terms[name].label}<TermHelp name={name} /></span>;
}
