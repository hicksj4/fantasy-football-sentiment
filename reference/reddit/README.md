# Original Reddit discussion archive

These seven JSON files preserve the handpicked discussion data from [commit 4bb940d](https://github.com/hicksj4/fantasy-football-sentiment/tree/4bb940da45176e43fe6e1f48314499e259e3cddb), the last revision before the Bluesky overhaul. They are byte-for-byte copies of the original Git blobs. The application and test runner use separate directories, so a dashboard refresh or test run leaves this archive untouched.

## Discussion snapshots

| Original file | Threads | Comment entries |
| --- | ---: | ---: |
| [Week 2 sample](snapshots/2026-week2-reddit-sample.json) | 3 | 333 |
| [Combined handpicked sample, Weeks 1 to 3](snapshots/2026-combined-real-handpicked.json) | 5 | 639 |

Both snapshots matter. A comparison of exact comment text, counting repetitions, finds 243 matching entries. The Week 2 file has 90 additional entries. Its timestamps were assigned for the fixture because the original comment times were unavailable.

## Original labeled examples

These files retain the original labels, discussion scores, reply relationships and source metadata. Together their 639 comment bodies match the combined snapshot, counting repeated text. Do not add their counts to the snapshot totals.

| File | Split | Comment entries |
| --- | --- | ---: |
| [Week 1 Sunday afternoon](benchmark/week1-sunday-afternoon-holdout-audited.json) | Evaluation B | 219 |
| [Week 2 Sunday morning](benchmark/week2-sunday-morning.json) | Development | 95 |
| [Week 2 Sunday morning postgame](benchmark/week2-sunday-morning-postgame.json) | Development | 53 |
| [Week 2 Sunday afternoon](benchmark/week2-sunday-afternoon.json) | Development | 95 |
| [Week 3 Thursday night](benchmark/week3-thursday-night-validation.json) | Validation | 177 |

## Preservation

The original snapshots came from `backend/FantasySentiment.Api/SeedData/Snapshots/` and the labels from `backend/FantasySentiment.Tests/Fixtures/Benchmark/`. The synthetic Week 4 dataset falls outside this handpicked collection.

The five original text files are kept locally only. The `original-text/` directory is ignored by Git and will be absent from fresh clones. Keep personal copies out of commits and distribution packages.

[SHA256SUMS](SHA256SUMS) lists the seven JSON checksums. From this directory, verify the files in PowerShell with the following command.

```powershell
Get-Content -LiteralPath .\SHA256SUMS | ForEach-Object {
    $expected, $file = $_ -split '  ', 2
    $actual = (Get-FileHash -LiteralPath $file -Algorithm SHA256 -ErrorAction Stop).Hash
    if ($actual -ne $expected) { throw "Checksum mismatch for $file" }
    Write-Output "Verified $file"
}
```
