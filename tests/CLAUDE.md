# tests

What to test and what makes a good test is in the [testing guide](../docs/contributing/testing.md); this is how it's done here.

- **xunit v3 on Microsoft.Testing.Platform:** `dotnet test --solution Naqel.slnx`, `--project <path>`, `--filter-class "*Name"`. Use `TestContext.Current.CancellationToken` in tests.
- **Prove a new test can fail:** plant the bug it guards against, run it, see it fail, restore the code. Say so in the report.
- **Deterministic fakes first:** in-memory sources and targets, fake `HttpMessageHandler`s, fake engines and account providers (`tests/App/Naqel.Manager.Tests/Fakes`, shared into other test projects as linked files rather than copied). Real servers only in the soak test and `build/test-storage-servers.sh`, which runs what every storage guarantees on OpenSSH, Samba, Apache and rclone (`StorageUnderTest`), and whole torrents on the first two (`TorrentServerTests`), and the BitTorrent plugin's tests, whose seed and tracker are the tests' own, in their process, on the loopback address, as BitTorrent can't be faked below MonoTorrent.
- **Shared tests:** `tests/App/Naqel.Application.Tests/NaqelContractTests.cs` is abstract and linked into `tests/Server/Naqel.Server.Tests`, where it runs through `NaqelClient`; write behaviour of the contracts there once.
- **Waiting:** never sleep for a fixed time; wait for a condition with a timeout (`Eventually.Async`), and bound every await on something that may never come, so a failure fails instead of hanging the run. Have the message say what state it was in. What's flushed to the disk may take seconds each time on CI's Windows machines, so a transfer gets a minute (`CompletedAsync` in `NaqelContractTests`); before raising any other limit, find out whether it was slow or stuck. Wait for what arrived, not for what was sent.
- **Ports:** let the system pick one as the test starts to listen (port 0). In CI all test projects share one machine, so a free port looked up first may be taken before it's used, which never shows in `build/dotnet.sh`'s container; where a listener can't have port 0, try another (`Swarm.StartTracker`).
- **Temporary files** go in a folder of the test's own under the system's temp folder, deleted after.
- **Races** show on Linux under load: run the tests in a loop with `NAQEL_DOCKER_ARGS="--cpus=2" build/dotnet.sh test …` before fixing.
- Test output on the Windows machine is in German ("gesamt", "fehlgeschlagen").
