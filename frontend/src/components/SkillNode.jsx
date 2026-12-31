import Term from "./Term";
import React, {
  useEffect,
  useId,
  useLayoutEffect,
  useRef,
  useState,
} from "react";
import { createPortal } from "react-dom";
import { formatNumber, percent, vacancyText } from "../data";
import { TypeTag } from "./UI";

export default function SkillNode({
  skill,
  metric,
  step,
  jobs,
  profile,
  open,
  disabled = false,
}) {
  const [visible, setVisible] = useState(false),
    [position, setPosition] = useState(null),
    [touchHintOpen, setTouchHintOpen] = useState(false);
  const button = useRef(null),
    hint = useRef(null),
    timer = useRef(null),
    touch = useRef(false);
  const id = useId();
  const info = metric;
  function hide() {
    setVisible(false);
    setTouchHintOpen(false);
  }
  function hideSoon() {
    clearTimeout(timer.current);
    timer.current = setTimeout(hide, 120);
  }
  function show() {
    if (!disabled) {
      clearTimeout(timer.current);
      setVisible(true);
    }
  }
  function details() {
    hide();
    open(skill, step);
  }
  useEffect(() => () => clearTimeout(timer.current), []);
  useEffect(() => {
    if (disabled) hide();
  }, [disabled]);
  useLayoutEffect(() => {
    if (!visible) return;
    function place() {
      if (!button.current || !hint.current) return;
      const r = button.current.getBoundingClientRect(),
        h = hint.current.getBoundingClientRect();
      const gap = 8;
      const below = Math.max(0, innerHeight - r.bottom - gap * 2);
      const above = Math.max(0, r.top - gap * 2);
      const naturalHeight =
        hint.current.scrollHeight + h.height - hint.current.clientHeight;
      const useBelow = naturalHeight <= below || below >= above;
      const maxHeight = useBelow ? below : above;
      const top = useBelow
        ? r.bottom + gap
        : r.top - Math.min(naturalHeight, maxHeight) - gap;
      setPosition({
        left: Math.max(16, Math.min(r.left, innerWidth - h.width - 16)),
        top: Math.max(8, top),
        maxHeight,
        overflowY: "auto",
      });
    }
    function outside(event) {
      if (
        !button.current?.contains(event.target) &&
        !hint.current?.contains(event.target)
      )
        hide();
    }
    function escape(event) {
      if (event.key === "Escape") {
        event.preventDefault();
        hide();
      }
    }
    place();
    window.addEventListener("resize", place);
    window.addEventListener("scroll", place, true);
    document.addEventListener("pointerdown", outside, true);
    document.addEventListener("keydown", escape);
    return () => {
      window.removeEventListener("resize", place);
      window.removeEventListener("scroll", place, true);
      document.removeEventListener("pointerdown", outside, true);
      document.removeEventListener("keydown", escape);
    };
  }, [visible, info]);
  return (
    <>
      <button
        ref={button}
        type="button"
        className="skill-node"
        title={skill}
        disabled={disabled}
        aria-describedby={visible ? id : undefined}
        onPointerDown={(event) => {
          touch.current = event.pointerType === "touch";
          if (!touch.current) setTouchHintOpen(false);
        }}
        onPointerEnter={(event) => {
          if (event.pointerType !== "touch") show();
        }}
        onPointerLeave={(event) => {
          if (event.pointerType !== "touch") hideSoon();
        }}
        onFocus={(event) => {
          if (event.currentTarget.matches(":focus-visible")) show();
        }}
        onBlur={(event) => {
          if (!hint.current?.contains(event.relatedTarget)) hide();
        }}
        onKeyDown={(event) => {
          touch.current = false;
          setTouchHintOpen(false);
          if (event.key === "Escape") {
            event.stopPropagation();
            hide();
          }
        }}
        onClick={() => {
          if (touch.current && (!visible || !touchHintOpen)) {
            setTouchHintOpen(true);
            show();
          } else details();
        }}
      >
        <span className="skill-name-text">{skill}</span>
      </button>
      {visible &&
        createPortal(
          <div
            ref={hint}
            id={id}
            role="tooltip"
            className="skill-tooltip"
            style={position || { left: 16, top: 8, visibility: "hidden" }}
            onPointerEnter={show}
            onPointerLeave={hideSoon}
            onFocusCapture={show}
            onBlurCapture={(event) => {
              if (
                !hint.current?.contains(event.relatedTarget) &&
                event.relatedTarget !== button.current
              )
                hide();
            }}
          >
            <strong className="tooltip-skill-name">{skill}</strong>
            <TypeTag type={info.category} />
            <p>
              <Term name="contribution" />:{" "}
              <strong>
                +{info.gain}{" "}
                {vacancyText(info.gain).split(" ").slice(1).join(" ")}
              </strong>
            </p>
            <p>
              <Term name="gain" />:{" "}
              <strong>+{formatNumber(info.points)} п.п.</strong>
            </p>
            <p className="small">
              <Term name="point">Процентные пункты</Term> — разница между
              процентами <Term name="coverage">охвата</Term>:{" "}
              {percent(info.before, jobs.length)} →{" "}
              {percent(info.after, jobs.length)}.
            </p>
            <p>
              <Term name="basis" />: <strong>{info.gain}</strong>
            </p>
            <p className="small muted">
              {step?.skills.length > 1 && (
                <span>
                  Учтено изучение остальных навыков шага:{" "}
                  {step.skills.filter((value) => value !== skill).join(", ")}.{" "}
                </span>
              )}
              {touchHintOpen
                ? "Нажмите навык ещё раз, чтобы открыть карточку."
                : "Нажмите навык, чтобы открыть карточку. Escape — закрыть подсказку."}
            </p>
          </div>,
          document.body,
        )}
    </>
  );
}
