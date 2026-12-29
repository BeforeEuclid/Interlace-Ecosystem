# Interlace Modules benchmark

From the repository root, run with the .NET 10 SDK.

```sh
dotnet run -c Release --project benchmarks
```

The benchmark packs [threshold.interlace](../examples/threshold.interlace), reads it back and checks the source and each emitted function body before timing starts. It runs on one thread with the fixture in memory.

- **Pack** creates a module, writes it to a new memory stream and copies the encoded bytes to an array.
- **Read** opens a fresh memory stream over the same bytes and reads and validates the module.
- **Emit** produces one language’s source string from the reopened module.

Each operation gets two warm-up batches and nine measured batches of 10,000 calls. The table shows median and minimum to maximum operations per second. Bytes per operation are the median of the per-batch averages from `GC.GetAllocatedBytesForCurrentThread`. This measures managed allocations on the calling thread. Disk access, compiler time and execution of the emitted code are outside the measurement.

When comparing runs, check the module digest, SDK, runtime and machine details first. Keep the machine idle and repeat the run to see how much it varies.

## A measured run with v0.2.0

Windows x64 build 26300, .NET 10.0.16, SDK 10.0.400 in Release mode. One run of the 566-byte Threshold v1 source produced a 757-byte module. Its module digest was `3118E79B0CE7CEA78CA534F7EA736872C5F27C81327CBB6F53D5643F6AAEB532`.

| Operation | Median ops/s | Min ops/s | Max ops/s | Median B/op |
| --- | ---: | ---: | ---: | ---: |
| Pack | 140647 | 35090 | 202701 | 13016.0 |
| Read | 111930 | 99822 | 157993 | 13792.1 |
| Emit CSharp | 376810 | 270653 | 1015651 | 3912.0 |
| Emit Cpp | 904053 | 713837 | 1264750 | 5448.0 |
| Emit Rust | 1218517 | 1179051 | 1351863 | 3464.0 |

The rates describe work inside the .NET library on this machine. Each emission row measures the cost of writing a source string. Language runtime performance requires a separate benchmark.
