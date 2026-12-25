# Trip report

Run `arcticc run main.arcticc` to print the distance for a three-leg trip.
Try changing the list of distances in `main.arcticc`, then run `arcticc test tests`.

The entry point prints a line. The report module formats it and the distance
module adds the legs. Change the formatting in `src/report.arcticc` and update
the expected line in `tests/trip.test.arcticc`. Keep the calculation independent
of formatting so it can also be used by other programs.

With ArcticC 1.6, run `arcticc graph .` to follow the imports. The quoted
imports work with older CLIs too, including the pinned starter workflow.
With a 1.6 toolchain you can write `import src.report;` in the entry file
and `import distance;` in the report module.
