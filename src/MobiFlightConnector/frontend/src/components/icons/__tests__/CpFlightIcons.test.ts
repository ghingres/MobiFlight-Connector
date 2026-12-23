import { createElement } from "react"
import { renderToStaticMarkup } from "react-dom/server"
import { describe, expect, it } from "vitest"
import IconCpFlightCdu from "@/components/icons/IconCpFlightCdu"
import IconCpFlightMcp from "@/components/icons/IconCpFlightMcp"
import IconCpFlightOvhdFwd from "@/components/icons/IconCpFlightOvhdFwd"

describe("CPFlight icons", () => {
  it.each([
    ["MCP", IconCpFlightMcp, "0 0 34 20"],
    ["CDU", IconCpFlightCdu, "0 0 30 30"],
    ["forward overhead", IconCpFlightOvhdFwd, "-4 -4 40 38"],
  ])(
    "should draw the %s icon in its own box and in the text colour",
    (_name, Icon, viewBox) => {
      // Arrange / Act
      const markup = renderToStaticMarkup(
        createElement(Icon, { className: "test-class" }),
      )

      // Assert
      expect(markup).toContain(`viewBox="${viewBox}"`)
      expect(markup).toContain("stroke-current")
      expect(markup).toContain("test-class")
      expect(markup).toContain('aria-hidden="true"')
    },
  )
})
