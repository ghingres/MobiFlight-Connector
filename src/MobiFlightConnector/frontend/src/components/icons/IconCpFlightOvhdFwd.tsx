import { cn } from "@/lib/utils"

export type IconCpFlightOvhdFwdProps = {
  className?: string
}

/**
 * Icon of the forward overhead panel of a Boeing 737 (as built by CPFlight): one panel with five columns A to E,
 * column C narrower than the others, a row of switches along the angled bottom edge, a square window at the top of
 * column B and round gauge cut-outs in the columns A, B, D and E. The columns hold dots (annunciators) and bars
 * (toggle switches). The viewBox has space around the panel, so the round frame of the controller list does not clip
 * its corners. It is a line drawing that takes the current text colour, which keeps it readable in the light and the
 * dark theme.
 */
const IconCpFlightOvhdFwd = (props: IconCpFlightOvhdFwdProps) => {
  const className = cn("stroke-current", props.className)

  return (
    <svg
      className={className}
      id="icon_cpflight_ovhd_fwd"
      viewBox="-4 -4 40 38"
      fill="none"
      strokeWidth="1.2"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      {/* Panel: rounded top corners, angled bottom corners */}
      <path d="M3 1.5H29a2 2 0 0 1 2 2V24.5L27.5 28.5H4.5L1 24.5V3.5a2 2 0 0 1 2-2Z" />
      {/* Four dividers make the five columns A to E (C is the narrow one); the last line closes the bottom strip */}
      <path d="M7 1.5V23M13 1.5V23M17.4 1.5V23M24.4 1.5V23M1 23H31" />
      {/* Round gauge cut-outs in columns A, B, D and E */}
      <circle cx="4" cy="14.6" r="1.6" />
      <circle cx="10" cy="17" r="1.4" />
      <circle cx="20.9" cy="18.2" r="2" />
      <circle cx="27.7" cy="14.6" r="1.9" />
      {/* Square window at the top of column B */}
      <rect x="8.4" y="3.2" width="3.2" height="2.6" />
      {/* Two engine start knobs in the bottom strip */}
      <circle cx="13.6" cy="25.9" r="1.1" />
      <circle cx="17.4" cy="25.9" r="1.1" />
      {/* Annunciator lights, drawn as dots */}
      <path
        d="M3 7.6h.01M5 7.6h.01M3 10h.01M5 10h.01M3 18.4h.01M5 18.4h.01M9 9.4h.01M11 9.4h.01M9 13h.01M11 13h.01M15.2 4.2h.01M15.2 7.4h.01M14.6 10.6h.01M15.8 10.6h.01M14.6 17.8h.01M15.8 17.8h.01M19.4 8h.01M22.4 8h.01M19.4 10.4h.01M22.4 10.4h.01M27.7 5h.01M26.5 9.8h.01M28.9 9.8h.01M26.5 18.6h.01M28.9 18.6h.01"
        strokeWidth="1.5"
        strokeLinecap="round"
      />
      {/* Toggle switches, drawn as short bars */}
      <path
        d="M3 3.4v2M5 3.4v2M3 19.8v2M5 19.8v2M9 19.8v2M11 19.8v2M14.6 12.8v2.2M15.8 12.8v2.2M14.6 19.8v2M15.8 19.8v2M19.2 3.4v2M20.9 3.4v2M22.6 3.4v2M19.4 12.4v2M22.4 12.4v2M26.5 19.8v2M28.9 19.8v2M5 24.8v2.2M6.8 24.8v2.2M8.6 24.8v2.2M10.4 24.8v2.2M20.8 24.8v2.2M22.6 24.8v2.2M24.4 24.8v2.2M26 24.8v2.2"
        strokeWidth="1.4"
        strokeLinecap="round"
      />
    </svg>
  )
}

export default IconCpFlightOvhdFwd
