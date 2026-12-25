# Add ArcticC support for .arcticc

<!-- Working notes for the new-language section of the current upstream template.
Do not submit before the usage review, public grammar registration and upstream tests.
Replace every placeholder and retain every item in the applicable upstream section. -->

## Description

[ArcticC](https://github.com/zannx/ArcticC) is a programming language with
an interpreter, native compiler and a freestanding x86 subset. English and
Slovenian keyword modes share the `.arcticc` extension. The proposed entry
uses the TextMate scope `source.arcticc` and Ace's plain text fallback.

## New language checklist

- [ ] Verify public use in hundreds of repositories and the current file threshold.
  - [Search all .arcticc files outside forks](https://github.com/search?type=code&q=NOT+is%3Afork+path%3A*.arcticc)
  - [Review results outside the primary account](https://github.com/search?type=code&q=NOT+is%3Afork+path%3A*.arcticc+NOT+user%3Azannx)
  - [Check for characteristic syntax](https://github.com/search?type=code&q=NOT+is%3Afork+path%3A*.arcticc+%28content%3A%22%23jezik+sl%22+OR+content%3A%22izpi%C5%A1i%22+OR+content%3A%22izpisi%22%29)
  - Review date, public file count, owner and repository distribution,
    exclusions and representative independent projects go here.
- [ ] Include representative samples and their provenance.
  - `inventory.arcticc` computes order quantities from reservations and stock.
  - `poraba.arcticc` computes consumption across a meter reset in Slovenian.
  - `alerts.arcticc` reports alarm transitions with hysteresis.
  - `deliveries.arcticc` groups parcels by zone and computes billable units.
  - `pretok.arcticc` tracks sustained high flow over a series of measurements.
  - `rezervacije.arcticc` finds gaps in a booking schedule.
  - These six original fixtures were written for this contribution under MIT.
    They can be included under Linguist's MIT license. Insert permanent links
    to the files and license at the exact source revision.
- [x] [Public MIT grammar](https://github.com/zannx/ArcticC-Grammar) at
  [be953d9](https://github.com/zannx/ArcticC-Grammar/tree/be953d9183b2bf49d582792acc7c0404438a9935)
  passed its [tokenization tests](https://github.com/zannx/ArcticC-Grammar/actions/runs/51760874565).
- [ ] Confirm the exact submodule revision and repeat the upstream checks before submission.
- [ ] Include color `#14554E`. This teal is used by the
  [ArcticC counter interface](https://github.com/zannx/ArcticC/blob/9227e7d7a35fbbb01a9b3d9cb4f5d25d64cfe082/Examples/freestanding-visual-counter/layout.arcticui#L4).
- [ ] Review extension collisions and disambiguation rules. If the extension
  remains unique, mark this item inapplicable and explain why.

## Verification

The [local integration run](README.md#local-140-results) used Linguist
`ebda35ed17a8c60935e25f0a9845507b1417e479`. The grammar import, MIT
record, generated ID check, all six blob detections and all six content-only
predictions passed. The upstream test suite passed all 2,140 tests.
The default classifier reported 14 errors, within its threshold of 14.
Before submission, update this section with the latest upstream revision,
CI results and evidence of public use across independent repositories.
