# The CPFlight device family catalogue

`cpflight-families.json` sits next to the device files (`src/MobiFlightConnector/Joysticks/cpflight`, installed in the
`Joysticks` folder). It does two things the device files do not:

- It groups the models into **families**, which is how the CPFlight dialog will offer them (family, then model, then
  connection type).
- It holds the **connection defaults** of each model: the baud rate of the USB connection, and the address and port the
  dialog suggests for a TCP/IP connection.

A device file still says what a model can do and which connections it supports (`Connections`). The catalogue only says
how to start them. `cpflight-families.schema.json` checks the shape of the file; the program checks the rules between
entries. A catalogue that cannot be read is logged as a warning and the models are listed without a family, so a
damaged catalogue never takes the dialog away.

## Layout

```json
{
  "Families": [
    {
      "Id": "MCP",
      "Label": "Mode control panel (MCP)",
      "Protocol": "mcp-ascii",
      "Models": [
        { "Model": "MCP737EL", "BaudRate": 38400 },
        { "Model": "MCP737PRO", "BaudRate": 38400, "TcpDefaults": { "Host": "192.168.1.40", "Port": 4500 } }
      ]
    }
  ]
}
```

| Field | Meaning |
|---|---|
| `Id` | Short unique name of the family: letters, digits, `_` or `-`, up to 16 characters. |
| `Label` | The name shown in the picker. |
| `Protocol` | The wire protocol of every model in the family. `mcp-ascii` is the only one the program knows: the text protocol of the MCP737 panels. A new protocol needs code behind it, so the schema lists the keys that exist. |
| `Models[].Model` | The model name, equal to the `Model` of its device file. |
| `Models[].BaudRate` | Optional. The baud rate of the USB connection. Default 38400. |
| `Models[].TcpDefaults.Host` | Optional. The address the device has out of the box. Leave it out when the device uses DHCP. |
| `Models[].TcpDefaults.Port` | The TCP port. Required when `TcpDefaults` is present. |
| `Models[].Description` | Optional note for people reading the file. |

Defaults are suggestions only: the user can change the address and the port. Do not enter a value that has not been
checked against the vendor's manual or a capture; leave the field out instead.

## Rules

- Family ids are unique, and a model is listed in one family only.
- Every model of the catalogue should have a `*.cpflight.json` file. A device file that the catalogue does not list still
  works: it is offered without a family, and one Info line says so in the log.
- `TcpDefaults` belongs to models whose device file allows the `Tcp` connection. A unit test checks that the shipped files
  agree.

## Adding a model

1. Write the device file (see `adding-a-device.md`).
2. List the model under its family here, with its baud rate and, for an Ethernet model, its TCP defaults.
3. Run the CPFlight unit tests. They fail when a device file is missing from the catalogue.
