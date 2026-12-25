# Table planner

Plan seating for an event when every table has the same number of seats.
The program takes the guest count and the capacity of one table. It reports
the smallest number of tables needed and the number of unoccupied seats.
It uses the standard library bundled with ArcticC.

## Run locally

With the [ArcticC 1.0.1 CLI](https://github.com/zannx/ArcticC/releases/tag/v1.0.1)
and .NET 10, run these commands from the folder containing this README.

```sh
arcticc check --strict main.arcticc
arcticc test tests
arcticc run main.arcticc -- 52 6
```

The last command prints `Tables 9, empty seats 2`. Both values must be
whole numbers up to 1,000,000. Zero guests need no tables. A table must
hold at least one guest. Try `arcticc run main.arcticc -- 52 0` to see the
capacity error.

## Make a change

Add a test in [tests/seating.test.arcticc](tests/seating.test.arcticc) for
an event that reserves a seat at each table. For 52 guests and six seats
per table, that leaves five usable seats and requires 11 tables. Decide
how to report reserved seats, document that choice, then change
[seating.arcticc](seating.arcticc) and [main.arcticc](main.arcticc).

The [GitHub Actions workflow](.github/workflows/arcticc.yml) runs a strict
check and the test suite on each push and pull request. It verifies the
downloaded CLI against a pinned SHA-256 before installation. When changing
versions, update the URL, file name, version checks and digest together.

The [MIT license](LICENSE) covers this example and workflow.
