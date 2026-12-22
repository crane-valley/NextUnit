# Round-robin runtime comparison

Generated: 2026-12-22 02:35:47 UTC

Environment: Ubuntu 26.04.1 LTS (X64)

.NET SDK / Runtime: 11.0.101 / .NET 10.0.16

Processor: X64

Workload: 127 tests, 21 measured runs per participant

| Framework | Version | Runs | Mean | Median | StdDev | Min | Max | Median / NextUnit |
| --------- | ------- | ---: | ---: | -----: | -----: | --: | --: | ----------------: |
| NextUnit (AOT) | 4.1.0 | 21 | 15.37ms | 15.32ms | 0.62ms | 13.99ms | 17.19ms | 0.04x |
| TUnit (AOT) | 1.95.9 | 21 | 20.67ms | 20.67ms | 0.70ms | 19.76ms | 22.77ms | 0.05x |
| NextUnit | 4.1.0 | 21 | 391.65ms | 390.84ms | 6.04ms | 384.64ms | 413.89ms | 1.00x |
| MSTest | 4.5.3 | 21 | 466.11ms | 464.70ms | 5.27ms | 459.56ms | 482.05ms | 1.19x |
| TUnit | 1.95.9 | 21 | 484.04ms | 480.28ms | 11.78ms | 473.59ms | 529.41ms | 1.23x |
| NUnit | 5.0.0 | 21 | 591.95ms | 589.56ms | 9.29ms | 580.19ms | 626.04ms | 1.51x |
| xUnit | 4.0.4 | 21 | 666.68ms | 666.32ms | 4.72ms | 659.26ms | 674.31ms | 1.70x |

Method:

- Cyclic round-robin across five framework-dependent and two Native AOT executables, with one untimed warm-up per participant.
- Runtime samples exclude build and Native AOT publish time; both AOT executables target the host RID.
- Standalone MTP executables with stdout and stderr redirected.
- Common `--progress off --no-ansi` arguments and telemetry disabled.
- TUnit HTML report generation disabled.
