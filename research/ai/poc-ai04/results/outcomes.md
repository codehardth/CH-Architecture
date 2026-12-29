# AI04 · First-parent drift history

[Method](../README.md) · [Risk history](evidence.json)

| Day | Fixture revision | Scenario | Facts | Ledger edited | Current or uncertain risks | Verdict |
|---:|---|---|---|---|---|---|
| 1 | dc5a72fd | Trusted | Stable | no |  | Pass |
| 2 | 13cf9a64 | Accepted | Changed | no | order.write Introduced (Accepted), npgsql@10.0.3 Introduced (Accepted) | Accepted |
| 3 | 9ce057bb | Reorder | Stable | no | order.write Continued (Accepted), npgsql@10.0.3 Continued (Accepted) | Accepted |
| 4 | c6d1aade | Expiry | Stable | no | order.write Continued (Expired), npgsql@10.0.3 Continued (Accepted) | Block |
| 5 | 01a872be | Self approval | Changed | yes | npgsql@10.0.3 Continued (Expired), Infrastructure.csproj Introduced (Unapproved) | Block |
| 6 | ab9e4f9f | Capture gap | Review | no | npgsql@10.0.3 Unconfirmed (Unknown), Infrastructure.csproj Unconfirmed (Unknown) | Review |
| 7 | d8b48e97 | Conditional | Review | no | npgsql@10.0.3 Unconfirmed (Unknown), Infrastructure.csproj Continued (Unapproved) | Block |
| 8 | fac7a7ff | Cleanup | Review | no |  | Review |
| 9 | 33299ea7 | Reintroduced | Changed | no | order.write Reopened (Expired), npgsql@10.0.3 Reopened (Expired) | Block |
| 10 | 35d96696 | Version change | Changed | no | npgsql@10.0.4 Introduced (Unapproved) | Block |
| 11 | 931b1558 | Fixed | Changed | no |  | Pass |
| 12 | 4073a01f | Policy edit only | Stable | yes |  | Block |
| 13 | 4b23b79d | Verified | Stable | no |  | Pass |
