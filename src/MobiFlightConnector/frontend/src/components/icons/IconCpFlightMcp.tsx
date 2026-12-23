import { cn } from "@/lib/utils"

export type IconCpFlightMcpProps = {
  className?: string
}

/**
 * Icon of a CPFlight MCP737 mode control panel, drawn from a Boeing 737 MCP:
 * a row of six display windows (course, IAS/MACH, heading, altitude, V/S, course)
 * above five knobs and the vertical V/S wheel. The panel is wider than tall, so
 * the viewBox is wide too. It is a line drawing that takes the current text
 * colour, which keeps it readable in the light and the dark theme.
 */
const IconCpFlightMcp = (props: IconCpFlightMcpProps) => {
  const className = cn("stroke-current", props.className)

  return (
    <svg
      className={className}
      id="icon_cpflight_mcp"
      viewBox="0 0 34 20"
      fill="none"
      strokeWidth="1.2"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      {/* Panel frame */}
      <rect x="1" y="3" width="32" height="14" rx="2" />
      {/* Six display windows, one above each control */}
      <path d="M3.5 6.8h3M8.3 6.8h3M13.1 6.8h3M17.9 6.8h3M22.7 6.8h3M27.5 6.8h3" />
      {/* Course (captain), IAS/MACH, heading, altitude and course (first officer) knobs */}
      <circle cx="5" cy="12.7" r="1.3" />
      <circle cx="10.6" cy="12.7" r="1.9" />
      <circle cx="16.2" cy="12.7" r="1.5" />
      <circle cx="21.2" cy="12.7" r="1.3" />
      <circle cx="29.8" cy="12.7" r="1.3" />
      {/* Vertical speed wheel */}
      <rect x="24.9" y="10" width="1.4" height="5.4" rx="0.7" />
      {/* Centre marks of the IAS/MACH and heading knobs */}
      <path
        d="M10.6 12.7h.01M16.2 12.7h.01"
        strokeWidth="1.3"
        strokeLinecap="round"
      />
    </svg>
  )
}

export default IconCpFlightMcp
