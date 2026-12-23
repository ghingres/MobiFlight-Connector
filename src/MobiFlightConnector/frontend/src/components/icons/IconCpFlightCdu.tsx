import { cn } from "@/lib/utils"

export type IconCpFlightCduProps = {
  className?: string
}

/**
 * Icon of a CPFlight CDU (control display unit, as in the Boeing 737 flight deck): the screen with three of the
 * line select keys on each side, and four rows of keys below. The drawing sits in a square box with some space
 * around it, so the round frame of the controller list does not clip its corners. It is a line drawing that takes the
 * current text colour, which keeps it readable in the light and the dark theme.
 */
const IconCpFlightCdu = (props: IconCpFlightCduProps) => {
  const className = cn("stroke-current", props.className)

  return (
    <svg
      className={className}
      id="icon_cpflight_cdu"
      viewBox="0 0 30 30"
      fill="none"
      strokeWidth="1.2"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      {/* Unit frame and screen */}
      <rect x="7" y="4" width="16" height="22" rx="2.5" />
      <rect x="10.5" y="6.5" width="9" height="6.5" rx="0.8" />
      {/* Line select keys, three on each side of the screen */}
      <path d="M8.2 7.6h1.2M8.2 9.8h1.2M8.2 12h1.2M20.6 7.6h1.2M20.6 9.8h1.2M20.6 12h1.2" />
      {/* Four rows of four keys */}
      <path
        d="M10.5 16.2h.01M13.5 16.2h.01M16.5 16.2h.01M19.5 16.2h.01M10.5 18.8h.01M13.5 18.8h.01M16.5 18.8h.01M19.5 18.8h.01M10.5 21.4h.01M13.5 21.4h.01M16.5 21.4h.01M19.5 21.4h.01M10.5 24h.01M13.5 24h.01M16.5 24h.01M19.5 24h.01"
        strokeWidth="1.5"
        strokeLinecap="round"
      />
    </svg>
  )
}

export default IconCpFlightCdu
