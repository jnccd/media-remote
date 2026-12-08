import { useEffect, useRef } from "react";
import type { PointerEvent as ReactPointerEvent } from "react";
import { Box } from "@chakra-ui/react";

/*
 * A mouse scroll wheel seen from above: the ribbed band you push with a finger, sitting in the
 * slot between the buttons.
 *
 * It behaves like the real thing rather than like a scrollbar arrow - a drag turns the band, and
 * letting go keeps it turning and bleeds the speed off, so a quick flick scrolls a long way and a
 * slow push scrolls a little. One notch is sent to the host per PIXELS_PER_NOTCH of band travel,
 * which is what keeps the visual and the scroll rate tied together.
 *
 * The animation is driven imperatively (the background offset is written straight to the DOM in a
 * requestAnimationFrame loop) because it runs at frame rate: re-rendering React sixty times a
 * second to move a gradient would be wasteful.
 */

/** Band travel that counts as one scroll notch on the host. */
const PIXELS_PER_NOTCH = 26;

/** Exponential decay of the spin, per second. Higher stops sooner. */
const FRICTION_PER_SECOND = 3.4;

/** Below this speed (px/s) the wheel is considered stopped, so it does not creep forever. */
const MIN_VELOCITY = 30;

/** A single frame never sends more than this many notches, so a hard flick cannot flood the socket. */
const MAX_NOTCHES_PER_FRAME = 3;

/** The ribs: a repeating band that is shifted to look like the wheel turning. */
const RIBS = `repeating-linear-gradient(
  to bottom,
  rgba(255, 255, 255, 0.22) 0px,
  rgba(255, 255, 255, 0.06) 2px,
  rgba(0, 0, 0, 0.38) 5px,
  rgba(0, 0, 0, 0.08) 8px
)`;

/**
 * Shading that turns a flat ribbed strip into a cylinder seen from above: bright along the crest
 * down the middle, falling away to dark at both sides, and darker again at the top and bottom where
 * the wheel disappears into the mouse body.
 */
const CYLINDER_SHADING = `linear-gradient(
    180deg,
    rgba(0, 0, 0, 0.55) 0%,
    rgba(0, 0, 0, 0) 18%,
    rgba(0, 0, 0, 0) 82%,
    rgba(0, 0, 0, 0.55) 100%
  ),
  linear-gradient(
    90deg,
    rgba(0, 0, 0, 0.6) 0%,
    rgba(255, 255, 255, 0.16) 42%,
    rgba(255, 255, 255, 0.06) 58%,
    rgba(0, 0, 0, 0.6) 100%
  )`;

export default function ScrollWheel({ onScroll }: { onScroll: (delta: number) => void }) {
  const bandRef = useRef<HTMLDivElement | null>(null);
  /** Rib offset in px; the only thing that is painted. */
  const angle = useRef(0);
  /** Band speed in px/s, positive scrolling up. */
  const velocity = useRef(0);
  /** Band travel not yet sent as whole notches. */
  const pending = useRef(0);
  const drag = useRef({ active: false, lastY: 0, lastT: 0 });
  const frame = useRef(0);
  const lastFrameAt = useRef(0);

  // The socket object is rebuilt on every render, so the spin loop reads the callback through a
  // ref instead of closing over one.
  const onScrollRef = useRef(onScroll);
  onScrollRef.current = onScroll;

  const paint = () => {
    const band = bandRef.current;
    // Painted negated: a positive background-position-y moves the pattern DOWN, while turning the
    // wheel forward has to carry the ribs UP under the finger. Keeping the sign flip here (instead
    // of in the physics) is what leaves `angle` meaning "how far it has scrolled up".
    if (band) band.style.backgroundPositionY = `${-angle.current}px`;
  };

  /** Turns accumulated travel into whole notches, at most a few per frame. */
  const emitNotches = () => {
    const notches = Math.trunc(pending.current / PIXELS_PER_NOTCH);
    if (notches === 0) return;

    pending.current -= notches * PIXELS_PER_NOTCH;
    const direction = Math.sign(notches);
    const count = Math.min(Math.abs(notches), MAX_NOTCHES_PER_FRAME);
    for (let i = 0; i < count; i++) onScrollRef.current(direction);
  };

  /** One frame of free spin: move the band, slow it down, send what it travelled. */
  const step = (now: number) => {
    frame.current = 0;

    const previous = lastFrameAt.current || now;
    lastFrameAt.current = now;
    // Clamped, so a tab that was in the background cannot resume with one huge jump.
    const dt = Math.min((now - previous) / 1000, 0.05);

    if (Math.abs(velocity.current) < MIN_VELOCITY) {
      velocity.current = 0;
      lastFrameAt.current = 0;
      return;
    }

    const travel = velocity.current * dt;
    angle.current += travel;
    pending.current += travel;
    velocity.current *= Math.exp(-FRICTION_PER_SECOND * dt);

    emitNotches();
    paint();
    frame.current = requestAnimationFrame(step);
  };

  const stop = () => {
    if (frame.current) cancelAnimationFrame(frame.current);
    frame.current = 0;
    lastFrameAt.current = 0;
    velocity.current = 0;
  };

  useEffect(
    () => () => {
      if (frame.current) cancelAnimationFrame(frame.current);
      frame.current = 0;
    },
    [],
  );

  const onPointerDown = (e: ReactPointerEvent<HTMLDivElement>) => {
    e.currentTarget.setPointerCapture(e.pointerId);
    stop(); // a grab takes over from whatever the last flick was doing
    drag.current = { active: true, lastY: e.clientY, lastT: performance.now() };
  };

  const onPointerMove = (e: ReactPointerEvent<HTMLDivElement>) => {
    const state = drag.current;
    if (!state.active) return;

    const dy = e.clientY - state.lastY;
    if (dy === 0) return;

    const now = performance.now();
    const dt = Math.max((now - state.lastT) / 1000, 0.008);
    state.lastY = e.clientY;
    state.lastT = now;

    // Pushing up turns the wheel forward, and turning forward scrolls up (positive notches).
    const travel = -dy;
    angle.current += travel;
    pending.current += travel;
    emitNotches();
    paint();

    // Smoothed, so one jittery sample cannot define the whole flick.
    velocity.current = velocity.current * 0.6 + (travel / dt) * 0.4;
  };

  const endDrag = () => {
    const state = drag.current;
    if (!state.active) return;
    state.active = false;

    // Whatever speed the finger had becomes the spin, which then dies down on its own.
    if (Math.abs(velocity.current) >= MIN_VELOCITY && frame.current === 0) {
      lastFrameAt.current = 0;
      frame.current = requestAnimationFrame(step);
    } else {
      velocity.current = 0;
    }
  };

  return (
    <Box
      data-testid="scroll-wheel"
      title="Spin to scroll - drag up or down, flick for momentum"
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerUp={endDrag}
      onPointerCancel={endDrag}
      style={{ touchAction: "none", userSelect: "none", cursor: "ns-resize" }}
      width="26px"
      height="120px"
      padding="2px"
      position="relative"
      borderRadius="lg"
      bg="gray.900"
      border="1px solid"
      borderColor="gray.700"
      boxShadow="inset 0 3px 7px rgba(0, 0, 0, 0.9), inset 0 -3px 7px rgba(0, 0, 0, 0.9)"
    >
      {/* The wheel itself: a ribbed band, its ribs shifted as it turns. */}
      <Box
        ref={bandRef}
        height="100%"
        borderRadius="md"
        backgroundImage={RIBS}
        backgroundColor="gray.600"
        style={{ backgroundPositionY: "0px" }}
      />
      {/* Static shading on top of the ribs: the cylinder's crest and its cropped ends. */}
      <Box
        aria-hidden
        position="absolute"
        inset="2px"
        borderRadius="md"
        bg={CYLINDER_SHADING}
        pointerEvents="none"
      />
    </Box>
  );
}
