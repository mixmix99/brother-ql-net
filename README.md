# BrotherQl.Net

[![CI](https://github.com/mixmix99/brother-ql-net/actions/workflows/ci.yml/badge.svg)](https://github.com/mixmix99/brother-ql-net/actions/workflows/ci.yml)

Prints labels on Brother QL-1100 series printers over the network from .NET, without a driver. Runs on Windows, Linux and in containers.

- Sends raster print jobs straight to the printer (TCP 9100), any number of copies in one job, every label is cut.
- Detects the loaded roll and reads errors such as an open cover or an empty roll (SNMP).
- Takes a black and white image, so you can draw the label with any image library. It brings none itself.

## Example

```csharp
using BrotherQl;

var client = new BrotherQlClient(); // one instance for the whole application
var printer = new PrinterAddress("192.168.1.50");

var status = await client.GetStatusAsync(printer); // null when the printer does not answer
var roll = LabelRoll.Find(status);                 // null when no supported roll is loaded
if (roll == null || status!.Errors.Count > 0) return;

// Draw your label: exactly roll.PrintablePins dots high and at least 301 dots long, at 300 dpi.
int width = 1000, height = roll.PrintablePins;
byte[] pixels = DrawLabel(width, height);          // 8-bit grayscale, one byte per pixel

await client.PrintAsync(printer, MonochromeImage.FromGrayscale(width, height, pixels), roll, count: 2);
```

With dependency injection: `services.AddSingleton<IBrotherQlClient, BrotherQlClient>();`

Good to know:

- The printer **does not confirm a job**. `PrintAsync` returns when everything is sent; whether it worked only shows in the state afterwards.
- Once sending has started it cannot be cancelled: half a job would leave the printer waiting for the rest.
- `PrinterUnreachableException.IsJobInterrupted` tells whether some labels may have been printed already.
- Read the state right before printing. The printer refuses a job for another roll than the loaded one.

## Printers and rolls

| Printer | |
| --- | --- |
| QL-1110NWB | tested |
| QL-1115NWB, QL-1100 behind a print server | same commands according to Brother, not tested |
| QL-500 to QL-820 | not supported, they have another print head |

| Roll | Height of the image | Blank tape at both ends |
| --- | --- | --- |
| 12 mm endless | 106 dots (9 mm) | 3 mm |
| 29 mm endless | 306 dots (25.9 mm) | 3 mm |
| 38 mm endless | 413 dots (35 mm) | 3 mm |

**Add another endless roll:** add one row to `LabelRoll.Supported` with the values of the table "Print area" in [Brother's raster command reference](https://download.brother.com/welcome/docp100366/cv_ql1100_eng_raster_100.pdf). The three pin values have to add up to 1296. Die-cut rolls need more: a fixed length and no feed margin, which the encoder does not know yet.

## Network

| | |
| --- | --- |
| TCP 9100 | print jobs |
| UDP 161 | state, SNMP v1 with the community `public`; SNMP has to be on in the printer |

Both have to be reachable from where your application runs, for example from inside its container. Over the network the printer never answers the status command of the manual (`ESC i S`); the same 32 bytes come from the SNMP object `1.3.6.1.4.1.2435.3.3.9.1.6.1.0`.

Please read [SECURITY.md](https://github.com/mixmix99/brother-ql-net/blob/main/SECURITY.md) if users of your application can enter the address of a printer.

## Install

The package `BrotherQl.Net` is on GitHub, not on nuget.org:

- **Download:** every [release](https://github.com/mixmix99/brother-ql-net/releases) has the `.nupkg` attached. Put it into a folder and use the folder as a package source. No login needed.
- **GitHub Packages:** `https://nuget.pkg.github.com/mixmix99/index.json`. GitHub asks for a login even for public packages: a classic personal access token with the scope `read:packages`.

Versions are release dates, see the [changelog](https://github.com/mixmix99/brother-ql-net/blob/main/CHANGELOG.md).

## License

[MIT](https://github.com/mixmix99/brother-ql-net/blob/main/LICENSE). This project is not affiliated with or endorsed by Brother. Brother and the product names are trademarks of their owners.
