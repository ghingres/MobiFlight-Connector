import { describe, expect, it } from "vitest"
import IconCpFlightMcp from "@/components/icons/IconCpFlightMcp"
import { FindControllerIcon } from "@/components/project/ControllerIcon"
import { IconDeviceGamepad2 } from "@tabler/icons-react"

describe("FindControllerIcon", () => {
  it.each(["CPFlight MCP737EL", "CPFlight MCP737NG", "CPFlight MCP737PRO"])(
    "should return the CPFlight panel icon when the joystick is %s",
    (deviceName) => {
      // Arrange / Act
      const icon = FindControllerIcon("joystick", deviceName)

      // Assert
      expect(icon).toBe(IconCpFlightMcp)
    },
  )

  it("should return the generic gamepad when the joystick is not known", () => {
    // Arrange / Act
    const icon = FindControllerIcon("joystick", "Some Other Joystick")

    // Assert
    expect(icon).toBe(IconDeviceGamepad2)
  })
})
