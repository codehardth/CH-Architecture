# IAM08 · Client configuration

[Method](../README.md) · [Evidence](evidence.json)

| Registration or variant | Profile | Verdict | Findings |
|---|---|---|---|
| signed | Machine | Pass |  |
| reader | Machine | Pass |  |
| writer | Machine | Pass |  |
| approver | Machine | Pass |  |
| south | Machine | Pass |  |
| missing | Machine | Pass |  |
| invalid | Machine | Pass |  |
| other | Machine | Pass |  |
| alias | Machine | Pass |  |
| portal | Browser | Pass |  |
| missing PKCE | Browser | Block | RequireS256 |
| plain PKCE | Browser | Block | RequireS256 |
| http://portal.example.invalid/callback | Browser | Block | UntrustedRedirect |
| https://portal.example.invalid/* | Browser | Block | UntrustedRedirect |
| https://portal.example.invalid/callback#fragment | Browser | Block | UntrustedRedirect |
| https://other.example.invalid/callback | Browser | Block | UntrustedRedirect |
| empty redirect | Browser | Block | MissingRedirect |
| unknown redirect inventory | Browser | Review |  |
| implicit | Browser | Block | ImplicitFlow |
| password | Browser | Block | PasswordGrant |
| public service | Browser | Block | PublicMachine, MixedFlows |
| disabled | Browser | Review |  |
| confidential web | Web | Pass |  |
| unknown secret type | Machine | Review |  |
| no client authentication | Machine | Block | ClientAuthentication |
| machine callback | Machine | Block | MachineRedirect |
