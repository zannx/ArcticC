# ArcticC community

Start with the [table planner](starter/README.md) for a small project with
tests and its own GitHub Actions workflow. The [project directory guide](SHOWCASE.md)
shows how to try it, choose a first contribution and share an original project.
The [directory data](projects.json) distinguishes examples maintained here
from projects maintained by other teams.

## Community libraries for ArcticC

[Series](series/src/lib.arcticc) maintains a numeric summary without storing
samples. [Telemetry](telemetry/src/lib.arcticc) uses it to monitor irregular
measurements and distinguish an outage from an observed interval.
[Sensor Units](registry/sensor-units/1.0.0/src/lib.arcticc) converts temperature
and speed measurements and calibrates sensors. All three are ArcticC source
packages. Each published module carries its own full MIT notice.

To share your library, follow the [submission guide](../docs/registry.md).
The command `python community/registry.py prepare --help` shows how to stage a
local copy for review. Each release has its own folder and archive digest.

## Build and verify the registry

Run the following command at the repository root with Python 3.10+ and the
.NET 10 SDK. It builds the CLI in a temporary directory, tests both bundled
libraries, restores both applications with their checked-in locks and checks
their output. It then verifies release hashes, installs each reviewed release
in a fresh consumer and checks its imports without executing it.

```sh
python community/build_registry.py
```

With a local ArcticC 1.0 installation, pass `--arcticc /path/to/arcticc`
to skip the SDK build. Add `--native` to compile and run both applications with
GCC using `arcticc compile --debug` and the same output checks. Use
`--gcc /path/to/gcc` to select a compiler.

The resulting `artifacts/community-registry/` is a static directory. Serve its
contents from a single HTTPS base URL. Preserve the exact bytes and paths of
`index.json`, `catalog.json`, all `<name>/<version>.json` archives and `LICENSE.txt`.
The command rechecks identical output and refuses to replace different files.
Use `--output PATH` for another destination. Keep the sources and locks in LF
format, as specified by [the local attributes](.gitattributes).

To install from the local registry in a fresh project, run

```sh
arcticc pkg search --registry artifacts/community-registry
arcticc pkg add telemetry@1.0.0 --project monitor --registry artifacts/community-registry
arcticc pkg list --project monitor
```

The list includes `telemetry@1.0.0` directly and `series@1.0.0` transitively.
Import `dep:telemetry` from that project. Add `series` directly when your
own code imports `dep:series`. See [package management](../docs/packages.md)
for the registry protocol, trust model and versioning rules.

## Calibrate a sensor

Install `sensor-units@1.0.0` using the [registry instructions](../docs/registry.md).
Use `toCelsius` for Fahrenheit readings and `toFahrenheit` or `toKelvin` for
Celsius readings. Convert meters per second to kilometers per hour with
`toKmh` and back with `toMps`.

~~~arcticc
import "dep:sensor-units" as units;
print(units.toCelsius(68), units.calibrate(50, 0, 20, 100, 40));
~~~

The output is `20,30`. The two calibration pairs map a raw reading of 0
to 20 and a reading of 100 to 40. The conversion extrapolates outside this
interval and returns null for equal raw reference points.

## Compare repeated timings

[Benchmark report](benchmark-report/main.arcticc) reads paired measurements
from [timings.csv](benchmark-report/timings.csv) and groups trials by case in
order of first appearance. Run from the repository root after building the registry.

```sh
arcticc pkg restore --locked --project community/benchmark-report --registry artifacts/community-registry
arcticc run community/benchmark-report/main.arcticc -- community/benchmark-report/timings.csv
```

```csv
case,trials,baseline_ms,current_ms,change_percent,current_sd_ms
"parse, small",3,10,8,-20,1
render,2,50,55,10,5.66
startup,1,40,40,0,""
```

Use the header `case,baseline_ms,current_ms`, a label starting with an ASCII
letter or digit, a positive baseline and a nonnegative current time. A negative
percentage means a shorter run time. The percentage compares arithmetic
means, with the baseline mean as denominator. The final column is the sample
standard deviation of the current times. A single trial leaves it blank.
The program rounds the displayed results to at most two decimal places.

### Series API

```arcticc
import "dep:series" as stats;
morning = stats.summarize([10, 12]);
evening = stats.empty();
stats.add(evening, 8);
day = stats.merge(morning, evening);
print(day.mean, stats.deviation(day));
```

This prints `10,2`. `add` updates a summary in place with Welford's online
algorithm. `summarize` accepts an array or list of numbers. `merge` returns
a new summary of both groups and leaves both inputs untouched. Read `count`,
`total`, `minimum`, `maximum` and `mean` directly. An empty summary has
count and total zero and null extrema and mean. `m2` holds the sum of squared
deviations from the mean. Treat all fields as read-only.

`variance(state)` and `deviation(state)` use the sample denominator and
return null for fewer than two observations. Pass `false` as the second
argument for population statistics. They require at least one observation.

## Inspect sensor logs

[Sensor report](sensor-report/main.arcticc) accepts
[readings.csv](sensor-report/readings.csv) with header `sensor,second,value`,
then the alarm trigger, reset level and maximum observed interval in seconds.
Each sensor has a separate channel, so records for different sensors can be
interleaved.

```sh
arcticc pkg restore --locked --project community/sensor-report --registry artifacts/community-registry
arcticc run community/sensor-report/main.arcticc -- community/sensor-report/readings.csv 25 21 10
```

The JSON object is keyed by sensor name. For `west`, the sample produces six
readings, two alarm starts and one gap. The arithmetic mean is 23. The
time-weighted mean is 23.75 over 20 observed seconds, including 15 seconds
in alarm. The 30-second outage contributes no duration. The duplicate timestamp
for `east, mezzanine` increments `ignored` without changing the mean.

### Telemetry API

```arcticc
import "dep:telemetry" as telemetry;
import "std:json" as json;
room = telemetry.open(trigger: 25, reset: 21, maxGap: 10);
telemetry.observe(room, 0, 20);
telemetry.observe(room, 5, 26);
telemetry.observe(room, 10, 24);
print(json.stringify(telemetry.report(room)));
```

- `open(trigger, reset, maxGap)` requires a reset level below the trigger
  and a positive maximum gap. All timestamps and durations are in seconds.
- `observe(channel, second, value)` returns `alarm` on reaching or exceeding
  the trigger, `clear` on returning to or below the reset, and `sample` for
  other accepted readings. The alarm state persists between thresholds and
  across missing intervals. A repeated or earlier timestamp returns `ignored`.
- `timeMean(channel)` holds each value until the next accepted sample.
  An interval longer than `maxGap` is excluded completely. With no covered
  time, the result is null. The final sample has no assumed duration.
- `report(channel)` returns a snapshot dictionary with `count`, `minimum`,
  `maximum`, `mean`, `timeMean`, `coveredSeconds`, `gaps`, `ignored`,
  `alarms`, `highSeconds` and the current alarm flag `high`.

Both libraries use constant storage per summary or channel. The sample
applications read the entire UTF-8 CSV into memory and stop on invalid input.
For large streams, feed individual numbers to `add` or `observe` as they arrive.
