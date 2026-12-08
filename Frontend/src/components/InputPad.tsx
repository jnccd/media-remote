import {
  useRef,
  useState,
  type PointerEvent as ReactPointerEvent,
  type WheelEvent as ReactWheelEvent,
} from "react";
import { Box, Button, HStack, Input, Text, VStack } from "@chakra-ui/react";
import type { ButtonProps } from "@chakra-ui/react";
import ScrollWheel from "./ScrollWheel";
import type { InputSocket } from "../services/useInputSocket";

/**
 * General-purpose remote input: a touchpad whose pointer drags move the host mouse
 * (tap = left click, wheel = scroll), plus a short text box whose keystrokes are replayed
 * as letters/keys on the host. Shares the app's single WebSocket (see useInputSocket) so the
 * buttons and the pad cannot end up on two different connections.
 */
export default function InputPad({ socket }: { socket: InputSocket }) {
  const { ready, error, leftHeld, moveMouse, click, holdLeft, scroll, typeText, pressKey } = socket;

  const [text, setText] = useState("");
  const last = useRef({ x: 0, y: 0 });
  const dragging = useRef(false);
  const moved = useRef(false);
  const pending = useRef({ dx: 0, dy: 0, raf: 0 as number | 0 });

  // Multiplier applied to the pointer delta before it's streamed to the host.
  const SENSITIVITY = 3.0;

  const flush = () => {
    const p = pending.current;
    p.raf = 0;
    if (p.dx !== 0 || p.dy !== 0) {
      moveMouse(Math.round(p.dx * SENSITIVITY), Math.round(p.dy * SENSITIVITY));
      p.dx = 0;
      p.dy = 0;
    }
  };

  const onPointerDown = (e: ReactPointerEvent<HTMLDivElement>) => {
    dragging.current = true;
    moved.current = false;
    last.current = { x: e.clientX, y: e.clientY };
    e.currentTarget.setPointerCapture(e.pointerId);
  };

  const onPointerMove = (e: ReactPointerEvent<HTMLDivElement>) => {
    if (!dragging.current) return;
    const dx = e.clientX - last.current.x;
    const dy = e.clientY - last.current.y;
    last.current = { x: e.clientX, y: e.clientY };
    if (dx !== 0 || dy !== 0) moved.current = true;
    const p = pending.current;
    p.dx += dx;
    p.dy += dy;
    if (!p.raf) p.raf = window.requestAnimationFrame(flush);
  };

  const onPointerUp = () => {
    dragging.current = false;
    // A tap is a left click - unless the left button is being held, in which case it is
    // already down and a click would mean nothing.
    if (!moved.current && !leftHeld) click("left");
    flush();
  };

  const onWheel = (e: ReactWheelEvent<HTMLDivElement>) => {
    scroll(e.deltaY > 0 ? -1 : 1);
  };

  // The hold button is the only two-state control in this row, so it is drawn as a physical
  // toggle. Released: a light top/left edge and a drop shadow, i.e. standing proud of the panel.
  // Locked in: the edges mirror (dark above, light below) with an inset shadow thrown from the
  // top, and the whole button drops a pixel - the standard "pressed in" read. Background and
  // colours follow the dark theme's own palette so it still looks like the buttons beside it.
  const holdButtonStyle: ButtonProps = leftHeld
    ? {
        bg: "red.700",
        color: "white",
        border: "1px solid",
        borderColor: "red.900",
        borderBottomColor: "red.500",
        borderRightColor: "red.500",
        boxShadow: "inset 0 3px 6px rgba(0, 0, 0, 0.85), inset 0 -1px 0 rgba(255, 255, 255, 0.12)",
        transform: "translateY(1px)",
        _hover: { bg: "red.700" },
        _active: { bg: "red.700" },
      }
    : {
        bg: "whiteAlpha.200",
        color: "whiteAlpha.900",
        border: "1px solid",
        borderColor: "blackAlpha.500",
        borderTopColor: "whiteAlpha.400",
        borderLeftColor: "whiteAlpha.400",
        boxShadow: "0 1px 2px rgba(0, 0, 0, 0.7), inset 0 1px 0 rgba(255, 255, 255, 0.18)",
        transform: "translateY(0)",
        _hover: { bg: "whiteAlpha.300" },
        _active: { bg: "whiteAlpha.400", transform: "translateY(1px)" },
      };

  return (
    <HStack gap={3} marginTop={3}>
      {/* Mouse cluster: touchpad with R/M buttons flush beside it, filling its height. */}
      <HStack spacing={0} align="flex-start">
        <Box
          data-testid="touchpad"
          onPointerDown={onPointerDown}
          onPointerMove={onPointerMove}
          onPointerUp={onPointerUp}
          onWheel={onWheel}
          style={{
            touchAction: "none",
            userSelect: "none",
            cursor: "crosshair",
          }}
          width="180px"
          height="120px"
          bg="gray.800"
          border="1px solid"
          borderColor="gray.600"
          borderRadius="md"
          borderTopRightRadius={0}
          borderBottomRightRadius={0}
        />
        {/* Width: 32px, not 30. A Chakra button carries 16px of horizontal padding, and with
            border-box a width smaller than padding+content just grows to fit it - so the declared
            30px used to render as 32px for R and M while the padding-less toggle stayed at 30px,
            which is exactly what made the middle button look narrower than its neighbours.
            3 x 40px also adds up to the pad's 120px height, and with no gap or left margin the flat
            edges sit flush against the pad, which is the look this cluster is going for. */}
        <VStack width="32px" minWidth="32px" spacing={0}>
          <Button
            height="40px"
            width="32px"
            minWidth="32px"
            borderTopLeftRadius={0}
            borderBottomLeftRadius={0}
            borderBottomRightRadius={0}
            onClick={() => click("right")}
          >
            R
          </Button>
          {/*
            Hold (lock in) the left button - between R and M, next to the pad whose tap is the
            ordinary left click. It is a toggle rather than a press-and-hold: the host keeps the
            button down while this is engaged, so the pad can drag, and it stays down until it is
            tapped again, the page goes away, or the socket drops (the server lets go on
            disconnect).

            Because R and M fire once and forget, this one has to read as the only two-state
            control here - so it is drawn as a physical toggle: raised out of the panel with a lit
            top edge when released, pushed in with the shadow above it and a lit latch dot when
            locked in.
          */}
          <Button
            {...holdButtonStyle}
            data-testid="hold-left"
            height="40px"
            width="32px"
            minWidth="32px"
            borderRadius={0}
            padding={0}
            aria-pressed={leftHeld}
            title={
              leftHeld
                ? "Left button held - tap to release"
                : "Hold left mouse button (drag with the pad)"
            }
            onClick={() => holdLeft(!leftHeld)}
          >
            <VStack spacing={0} lineHeight="1" justify="center">
              <Text as="span" fontSize="11px" fontWeight="bold">
                L
              </Text>
              {/* The latch indicator: recessed and dark when free, lit red when engaged. */}
              <Box
                aria-hidden
                marginTop="2px"
                boxSize="4px"
                borderRadius="full"
                bg={leftHeld ? "red.200" : "blackAlpha.500"}
                boxShadow={
                  leftHeld
                    ? "0 0 5px 1px rgba(255, 120, 120, 0.9)"
                    : "inset 0 1px 1px rgba(0, 0, 0, 0.8)"
                }
              />
            </VStack>
          </Button>
          <Button
            height="40px"
            width="32px"
            minWidth="32px"
            borderTopLeftRadius={0}
            borderBottomLeftRadius={0}
            borderTopRightRadius={0}
            onClick={() => click("middle")}
          >
            M
          </Button>
        </VStack>
      </HStack>

      {/* The wheel sits between the mouse cluster and the text field: it belongs with the mouse,
          and on a phone this row is the only place with height to spare. */}
      <ScrollWheel onScroll={scroll} />

      <VStack gap={2} width="100px">
        <Input
          value={text}
          onChange={(e) => {
            const v = e.target.value;
            if (v) typeText(v);
            setText("");
          }}
          onKeyDown={(e) => {
            // Forward control keys that aren't printable text to the host.
            if (e.key === "Backspace") {
              e.preventDefault();
              pressKey("Backspace");
            }
          }}
          placeholder="type…"
          size="md"
          autoComplete="off"
        />
        <Text fontSize="sm" color={ready ? "green.400" : "red.400"}>
          {ready ? "⚡ live" : error ? error : "connecting…"}
        </Text>
      </VStack>
    </HStack>
  );
}
