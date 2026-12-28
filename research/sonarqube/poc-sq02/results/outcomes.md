# What survived import?

Community Build 25.12.0.117093, Sonar way for C#, .NET scanner 12.2.0, SDK 11.0.101, Linux, Java 21. All three analyses finished successfully on the server. All four source files were indexed in each run. The readback check independently compared CH findings against the [generic report](report.json).

| MSBuild scan layout | File paths | Primary issues | Secondary locations | Readback exit |
|---|---|---:|---:|---:|
| [Four projects](relative.json) | Relative to Demo | 0/29 | 0/37 | 2 |
| [Four projects](absolute.json) | Absolute in staging | 29/29 | 9/37 | 2 |
| [Single project](single.json) | Relative to Demo | 29/29 | 37/37 | 0 |

In the first run the scanner logged an unknown file for Core/Orders.cs even though the server listed the file. In the second run the nine retained secondary locations were all in Core. The 28 in other projects were missing. The results are consistent with resolution scoped to the MSBuild module in this configuration. Check other versions and layouts separately.

## Example

The CH trace for `floating` starts in [Core](../../../fcis/poc-05/Demo/Core/Orders.cs#L18) and continues through [Pricing](../../../fcis/poc-05/Demo/Pricing/Price.cs#L8) to a clock read in [Rules](../../../fcis/poc-05/Demo/Rules/Tax.cs#L6). With four projects and absolute paths the issue is visible with its entry message but neither downstream position is available. The single scan project returned both, in the original order. The API exposes separate locations. Keep the CH trace for call graph semantics.

## Reading the snapshots

Each row contains the external rule key, issue type, standard severity, clean code attribute, impacts, primary location and ordered secondary locations. Each location contains file, start line, start offset, end line, end offset and message. The collector filters by engine and retains multiplicities. Server-generated IDs, project keys and timestamps are omitted. The offline check expects both loss cases. The live check fails on any loss.
